// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Provides a headless, bounded file and live Rerun output facade.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using System.Threading;
using System.Threading.Tasks;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;

namespace Unity.RerunSDK.Core
{
    public sealed partial class RerunOutputSession : IDisposable
    {
        private readonly RerunOutputSessionOptions _options;
        private readonly object _queueGate = new object();
        private readonly ConcurrentQueue<QueuedMessage> _queue = new();
        private readonly ManualResetEventSlim _signal = new(false);
        private readonly ManagedRerunEncoder _encoder;
        private readonly string _recordingId;
        private Task _worker;
        private RerunRuntime _runtime;
        private IRerunBackend _backend;
        private FileStream _fileStream;
        private bool _accepting;
        private readonly object _stopGate = new object();
        private bool _stopRequested;
        private bool _abortDrain;
        private bool _signalDisposed;
        private int _resourcesFinalized;
        private long _queueBytes;
        private long _queued;
        private long _written;
        private long _dropped;
        private long _faulted;
        private long _encodingFaulted;
        private bool _stopTimedOut;
        private string _lastError = string.Empty;
        private string _lastEncodingError = string.Empty;

        public RerunOutputSession(RerunOutputSessionOptions options)
            : this(options, backendFactory: null)
        {
        }

        private readonly RerunGrpcClient _live;
        private readonly string _liveError = string.Empty;
        private long _liveUnavailable;
        private volatile string _filePath;
        private bool _fileFailed;
        private bool _fileReady;
        private volatile bool _liveStopTimedOut;

        internal RerunOutputSession(
            RerunOutputSessionOptions options,
            Func<FileStream, IRerunBackend> backendFactory,
            RerunGrpcClient liveClient = null)
        {
            _options = options?.Snapshot() ?? throw new ArgumentNullException(nameof(options));
            _options.Validate();
            _filePath = _options.RrdPath;
            _recordingId = Guid.NewGuid().ToString();
            var targets = HasFile ? RerunPayloadTargets.Rrd : RerunPayloadTargets.Grpc;
            if (HasLive) targets |= RerunPayloadTargets.Grpc;
            _encoder = new ManagedRerunEncoder(_options.RecordingCompression, targets);
            var opening = new List<EncodedRerunMessage>
            {
                _encoder.EncodeSetStoreInfoMessage(_recordingId, _options.ApplicationId)
            };
            if (_options.WriteViewCoordinates)
                opening.Add(_encoder.EncodeViewCoordinatesMessage(
                    _recordingId, _options.ApplicationId, "world", 3, 1, 6));

            if (HasLive)
            {
                try
                {
                    var client = liveClient ?? new RerunGrpcClient(
                        RerunGrpcEndpoint.Parse(_options.GrpcEndpoint),
                        connectTimeoutMs: _options.ConnectTimeoutMilliseconds,
                        reconnectDelayMs: _options.ReconnectDelayMilliseconds,
                        writeTimeoutMs: _options.WriteTimeoutMilliseconds,
                        authToken: _options.AuthToken,
                        expectedServerCertSha256: _options.ExpectedServerCertSha256,
                        allowInsecureRemote: _options.AllowInsecureRemoteEndpoint,
                        prepareEndpoint: _options.PrepareLiveEndpoint,
                        maxQueueMessages: _options.MaximumLiveQueueMessages,
                        maxQueueBytes: _options.MaximumLiveQueueBytes,
                        maxSingleMessageBytes: _options.MaximumLiveMessageBytes,
                        reconnect: _options.Reconnect);
                    client.Write(opening[0]);
                    if (opening.Count > 1) client.SetOpeningMessage(opening[1]);
                    client.Start();
                    _live = client;
                }
                catch (Exception error)
                {
                    _liveError = error.Message;
                }
            }

            _accepting = HasFile || _live != null;
            if (!HasFile) return;

            _worker = Task.Factory.StartNew(() =>
            {
                if (OpenFile(backendFactory, opening))
                    WorkerLoop();
                else
                    FinalizeOwnedResources();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>The outputs that can still take rows.</summary>
        internal RerunOutputs RunningOutputs
        {
            get
            {
                lock (_queueGate)
                    return !_accepting ? RerunOutputs.None
                        : (HasFile && !_fileFailed ? RerunOutputs.File : RerunOutputs.None)
                        | (LiveRunning ? RerunOutputs.Live : RerunOutputs.None);
            }
        }

        private bool HasFile => _options.OutputMode != RerunOutputMode.LiveOnly;
        private bool HasLive => _options.OutputMode != RerunOutputMode.FileOnly;
        private bool LiveRunning => _live != null && _live.GetStatsSnapshot().IsRunning;

        private bool OpenFile(
            Func<FileStream, IRerunBackend> backendFactory, IEnumerable<EncodedRerunMessage> opening)
        {
            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(_options.RrdPath));
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                _fileStream = OpenRecordingStream();
                _backend = backendFactory != null
                    ? backendFactory(_fileStream)
                    : new RrdRerunBackend(new RrdWriter(_fileStream));
                if (_backend == null)
                    throw new InvalidOperationException("Rerun output backend factory returned null.");
                _runtime = new RerunRuntime(_options.ApplicationId, _backend, _recordingId);
                _runtime.Start();
                foreach (var message in opening)
                    _backend.Write(message);
                lock (_queueGate)
                    _fileReady = true;
                return true;
            }
            catch (Exception exception)
            {
                FailFile(exception);
                return false;
            }
        }

        private FileStream OpenRecordingStream()
        {
            if (!_options.KeepExistingFiles)
                return new FileStream(_filePath, FileMode.Create, FileAccess.Write, FileShare.Read);

            for (var number = 2; ; number++)
            {
                try
                {
                    return new FileStream(_filePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                }
                catch (IOException) when (File.Exists(_filePath))
                {
                    _filePath = Path.ChangeExtension(_options.RrdPath, null) + "_" + number
                        + Path.GetExtension(_options.RrdPath);
                }
            }
        }

        private void FailFile(Exception exception)
        {
            lock (_queueGate)
            {
                _fileFailed = true;
                RecordFaultLocked(exception);
                DrainAbandonedQueueLocked();
            }
        }

        public bool IsRunning
        {
            get
            {
                lock (_queueGate)
                    return _accepting && ((HasFile && !_fileFailed) || LiveRunning);
            }
        }

        /// <summary>The path of the recording. A number can be added until the file is open.</summary>
        internal string FilePath => _filePath;

        public RerunOutputMode OutputMode => _options.OutputMode;
        public long LiveUnsent => _live?.UnsentCount ?? 0;
        public long LiveAccepted => _live?.AcceptedCount ?? 0;
        public bool LiveStopTimedOut => _liveStopTimedOut;
        public RerunTransportStatsSnapshot LiveDiagnostics => _live?.GetStatsSnapshot()
            ?? new RerunTransportStatsSnapshot(HasLive, false,
                HasLive ? RerunLiveState.Failed : RerunLiveState.Disabled,
                0, Interlocked.Read(ref _liveUnavailable), 0, 0, 0, _liveError);

        internal Task WorkerTask => _worker ?? Task.CompletedTask;

        public RerunOutputDiagnostics Diagnostics
        {
            get
            {
                lock (_queueGate)
                {
                    return new RerunOutputDiagnostics(
                        Interlocked.Read(ref _queued),
                        Interlocked.Read(ref _written),
                        Interlocked.Read(ref _dropped),
                        Interlocked.Read(ref _faulted),
                        _queue.Count,
                        _queueBytes,
                        _accepting && _fileReady && !_fileFailed,
                        _stopTimedOut,
                        _lastError,
                        Interlocked.Read(ref _encodingFaulted),
                        _lastEncodingError);
                }
            }
        }

        public void Flush()
        {
            lock (_queueGate)
            {
                if (!_accepting || !HasFile || _signalDisposed)
                    return;
                _signal.Set();
            }

            var deadline = DateTime.UtcNow.AddMilliseconds(
                _options.ShutdownTimeoutMilliseconds);
            while (true)
            {
                lock (_queueGate)
                {
                    if (_queue.IsEmpty || !_accepting)
                        return;
                }
                if (DateTime.UtcNow >= deadline)
                    return;
                Thread.Sleep(1);
            }
        }

        public void Stop() => Stop(_options.ShutdownTimeoutMilliseconds);

        internal void Stop(int timeoutMilliseconds)
        {
            lock (_stopGate)
                StopOnce(timeoutMilliseconds);
        }

        private void StopOnce(int timeoutMilliseconds)
        {
            var wait = Stopwatch.StartNew();
            lock (_queueGate)
            {
                if (_stopRequested) return;
                _stopRequested = true;
                _accepting = false;
                if (!_signalDisposed) _signal.Set();
                _live?.RequestStop();
            }

            if (_worker != null && !_worker.Wait(timeoutMilliseconds))
            {
                lock (_queueGate)
                {
                    _stopTimedOut = true;
                    _abortDrain = true;
                    RecordFaultLocked(new TimeoutException(
                        "Rerun output worker did not stop within the configured timeout."));
                    if (!_signalDisposed) _signal.Set();
                }
            }
            else
            {
                FinalizeOwnedResources();
            }

            if (_live != null)
            {
                var left = Math.Max(0L, timeoutMilliseconds - wait.ElapsedMilliseconds);
                _liveStopTimedOut = !_live.Stop((int)left);
            }
        }

        public void Dispose() => Stop();

        private bool FileTakesRows => HasFile && !_fileFailed && !_signalDisposed;

        private bool FileFits(long rowBytes, int rows = 1)
            => FileTakesRows && rows <= _options.MaximumQueueMessages - _queue.Count - _reservedRows
                && rowBytes <= (_options.MaximumQueueBytes - _queueBytes - _reservedBytes) / rows;

        private bool CanEnqueue(long estimate, out bool file, out bool live, RerunOutputs to = RerunOutputs.All)
        {
            lock (_queueGate)
            {
                file = _accepting && (to & RerunOutputs.File) != 0 && FileFits(estimate);
                live = _accepting && (to & RerunOutputs.Live) != 0 && _live?.CanAcceptPayloadSize(estimate) == true;
                return file || live || Reject(_accepting
                    ? "Rerun output queue capacity was exceeded."
                    : "Rerun output session is unavailable.", to);
            }
        }

        private bool Enqueue(Func<EncodedRerunMessage> encode, long estimate)
            => Enqueue(encode, estimate, RerunOutputs.All) != RerunOutputs.None;

        /// <param name="room">Room that was kept for this row. The limits apply all the same.</param>
        private RerunOutputs Enqueue(
            Func<EncodedRerunMessage> encode, long estimate, RerunOutputs to, ReservedRows room = null)
        {
            var file = true;
            var live = true;
            if (room == null && !CanEnqueue(estimate, out file, out live, to)) return RerunOutputs.None;
            EncodedRerunMessage message;
            try
            {
                message = encode();
            }
            catch (Exception exception)
            {
                RecordEncodingFault(exception);
                return Refuse(exception?.Message ?? "Unknown Rerun encoding fault.", to);
            }

            var bytes = message.RrdPayload?.LongLength ?? 0;
            lock (_queueGate)
            {
                if (!_accepting) return Refuse("Rerun output session is unavailable.", to);
                room?.ReleaseRowLocked(to);
                var accepted = RerunOutputs.None;
                if (HasLive && (to & RerunOutputs.Live) != 0)
                {
                    if (!live || _live == null) RejectLive();
                    else if (_live.TryWrite(message)) accepted = RerunOutputs.Live;
                }
                if (!HasFile || (to & RerunOutputs.File) == 0) return accepted;
                if (!file || !FileFits(bytes))
                {
                    Interlocked.Increment(ref _dropped);
                    if (!_fileFailed) _lastError = "Rerun output queue capacity was exceeded.";
                    return accepted;
                }

                var disk = new EncodedRerunMessage(message.RrdKind, message.RrdPayload, Array.Empty<byte>(),
                    message.IsStoreInfo, message.IsStatic, message.ManifestChunkInfo);
                _queue.Enqueue(new QueuedMessage(disk, bytes));
                _queueBytes += bytes;
                Interlocked.Increment(ref _queued);
                _signal.Set();
                return accepted | RerunOutputs.File;
            }
        }

        private void RejectLive()
        {
            if (_live != null) _live.RejectData();
            else Interlocked.Increment(ref _liveUnavailable);
        }

        /// <summary>
        /// Writes the queue to the file until the session stops.
        /// </summary>
        /// <remarks>
        /// The loop stays in its own method: when a loop is the first statement of a try block, IL2CPP runs the
        /// finally block on every pass, and the file would be closed after one row.
        /// </remarks>
        private void WorkerLoop()
        {
            try
            {
                WriteQueuedMessages();
            }
            finally
            {
                FinalizeOwnedResources();
            }
        }

        private void WriteQueuedMessages()
        {
            while (true)
            {
                QueuedMessage item;
                lock (_queueGate)
                {
                    if (_abortDrain)
                    {
                        DrainAbandonedQueueLocked();
                        return;
                    }

                    if (_queue.TryDequeue(out item))
                    {
                        _queueBytes -= item.Bytes;
                    }
                    else if (!_accepting)
                    {
                        return;
                    }
                    else
                    {
                        _signal.Reset();
                        item = default;
                    }
                }

                if (item.Message.RrdPayload == null)
                {
                    _signal.Wait(50);
                    continue;
                }

                try
                {
                    _backend.Write(item.Message);
                    Interlocked.Increment(ref _written);
                }
                catch (Exception exception)
                {
                    FailFile(exception);
                    return;
                }
            }
        }

        private void DrainAbandonedQueueLocked()
        {
            while (_queue.TryDequeue(out var dropped))
            {
                _queueBytes -= dropped.Bytes;
                Interlocked.Increment(ref _dropped);
            }
        }

        private RerunOutputs Refuse(string reason, RerunOutputs to)
        {
            Reject(reason, to);
            return RerunOutputs.None;
        }

        private bool Reject(string reason, RerunOutputs to = RerunOutputs.All)
        {
            if (HasLive && (to & RerunOutputs.Live) != 0) RejectLive();
            if (HasFile && (to & RerunOutputs.File) != 0) Interlocked.Increment(ref _dropped);
            lock (_queueGate)
                if (!_fileFailed && !_stopTimedOut) _lastError = reason;
            return false;
        }

        private void RecordFault(Exception exception)
        {
            lock (_queueGate)
                RecordFaultLocked(exception);
        }

        private void RecordFaultLocked(Exception exception)
        {
            Interlocked.Increment(ref _faulted);
            _lastError = exception?.Message ?? "Unknown Rerun output fault.";
        }

        private void RecordEncodingFault(Exception exception)
        {
            lock (_queueGate)
            {
                Interlocked.Increment(ref _encodingFaulted);
                _lastEncodingError = exception?.Message ?? "Unknown Rerun encoding fault.";
            }
        }

        private void FinalizeOwnedResources()
        {
            if (Interlocked.Exchange(ref _resourcesFinalized, 1) != 0)
                return;

            RerunRuntime runtime;
            IRerunBackend backend;
            FileStream fileStream;
            lock (_queueGate)
            {
                if (!HasLive) _accepting = false;
                runtime = _runtime;
                backend = _backend;
                fileStream = _fileStream;
                _runtime = null;
                _backend = null;
                _fileStream = null;
            }

            try
            {
                runtime?.Stop();
            }
            catch (Exception exception)
            {
                RecordFault(exception);
            }
            finally
            {
                try
                {
                    (backend as IDisposable)?.Dispose();
                }
                catch (Exception exception)
                {
                    RecordFault(exception);
                }

                try
                {
                    fileStream?.Dispose();
                }
                catch (Exception exception)
                {
                    RecordFault(exception);
                }

                lock (_queueGate)
                {
                    _signalDisposed = true;
                }

                _signal.Dispose();
            }
        }

        private readonly struct QueuedMessage
        {
            public QueuedMessage(EncodedRerunMessage message, long bytes)
            {
                Message = message;
                Bytes = bytes;
            }

            public EncodedRerunMessage Message { get; }
            public long Bytes { get; }
        }
    }
}
