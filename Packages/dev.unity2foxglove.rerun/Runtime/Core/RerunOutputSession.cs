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
    public sealed class RerunOutputSession : IDisposable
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

        public bool WriteScalar(
            string entityPath,
            double value,
            RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null)
                return Reject("Entity path and timeline snapshot are required.");
            return Enqueue(
                () => _encoder.EncodeScalarMessage(
                    _recordingId,
                    _options.ApplicationId,
                    entityPath,
                    value,
                    snapshot.Clone().ToEntries()),
                512);
        }

        public bool WriteTextLog(
            string entityPath,
            string text,
            string level,
            RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null)
                return Reject("Entity path and timeline snapshot are required.");
            return Enqueue(
                () => _encoder.EncodeTextLogMessage(
                    _recordingId,
                    _options.ApplicationId,
                    entityPath,
                    text ?? string.Empty,
                    level ?? string.Empty,
                    snapshot.Clone().ToEntries()),
                1024);
        }

        public bool WriteTransform3D(
            string entityPath,
            float tx,
            float ty,
            float tz,
            float qx,
            float qy,
            float qz,
            float qw,
            RerunTimelineSnapshot snapshot)
            => WriteTransform3D(entityPath, tx, ty, tz, qx, qy, qz, qw, snapshot, null);

        public bool WriteTransform3D(
            string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            RerunTimelineSnapshot snapshot, string parentFrame)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null)
                return Reject("Entity path and timeline snapshot are required.");
            if (parentFrame != null && string.IsNullOrWhiteSpace(parentFrame))
                return Reject("An explicit parent frame cannot be empty.");
            return Enqueue(
                () => _encoder.EncodeTransform3DMessage(
                    _recordingId,
                    _options.ApplicationId,
                    entityPath,
                    tx,
                    ty,
                    tz,
                    qx,
                    qy,
                    qz,
                    qw,
                    snapshot.Clone().ToEntries(),
                    parentFrame),
                Math.Max(1024L, (parentFrame?.Length ?? 0) * 3L));
        }

        public bool WriteEncodedImage(
            string entityPath,
            byte[] encodedBytes,
            string mediaType,
            RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath)
                || encodedBytes == null
                || encodedBytes.Length == 0
                || snapshot == null)
                return Reject("Entity path, image bytes, and timeline snapshot are required.");
            return Enqueue(
                () =>
                {
                    var immutableBytes = (byte[])encodedBytes.Clone();
                    return _encoder.EncodeEncodedImageMessage(
                        _recordingId,
                        _options.ApplicationId,
                        entityPath,
                        immutableBytes,
                        mediaType ?? string.Empty,
                        snapshot.Clone().ToEntries());
                },
                Math.Max(1024L, encodedBytes.LongLength));
        }

        public bool WritePoints3D(
            string entityPath,
            IReadOnlyList<RerunPoint3DValue> points,
            RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath)
                || points == null
                || snapshot == null)
                return Reject("Entity path, points, and timeline snapshot are required.");
            return Enqueue(
                () =>
                {
                    var encodedPoints = new List<RerunPoint3D>(points.Count);
                    for (var index = 0; index < points.Count; index++)
                    {
                        var point = points[index];
                        encodedPoints.Add(new RerunPoint3D(
                            new RerunVec3(point.X, point.Y, point.Z),
                            point.ColorRgba,
                            point.Radius));
                    }
                    return _encoder.EncodePoints3DMessage(
                        _recordingId,
                        _options.ApplicationId,
                        entityPath,
                        encodedPoints,
                        snapshot.Clone().ToEntries());
                },
                Math.Max(1024L, (long)points.Count * 32L));
        }

        /// <summary>
        /// Writes points that are already converted and returns the outputs that took them. The list is only read during
        /// the call.
        /// </summary>
        internal RerunOutputs WritePointBatch(
            string entityPath, IReadOnlyList<RerunPoint3D> points, RerunTimelineSnapshot snapshot,
            RerunOutputs to = RerunOutputs.All)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || points == null || snapshot == null)
            {
                Reject("Entity path, points, and timeline snapshot are required.", to);
                return RerunOutputs.None;
            }
            return Enqueue(() => _encoder.EncodePoints3DMessage(
                _recordingId, _options.ApplicationId, entityPath, points, snapshot.Clone().ToEntries()),
                Math.Max(1024L, points.Count * 32L), to);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        public bool WritePinhole(string entityPath, RerunPinhole pinhole, RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null
                || pinhole.Width <= 0 || pinhole.Height <= 0
                || pinhole.Fx <= 0 || !IsFinite(pinhole.Fx)
                || pinhole.Fy <= 0 || !IsFinite(pinhole.Fy)
                || !IsFinite(pinhole.Cx) || !IsFinite(pinhole.Cy)
                || !IsFinite(pinhole.LineWidth) || !IsFinite(pinhole.ImagePlaneDistance))
                return Reject("A path, timeline and valid camera intrinsics are required.");
            return Enqueue(() => _encoder.EncodePinholeMessage(
                _recordingId, _options.ApplicationId, entityPath, pinhole, snapshot.Clone().ToEntries()), 1024);
        }

        public bool WriteBoxes3D(
            string entityPath, IReadOnlyList<RerunBox3D> boxes, RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || boxes == null || snapshot == null)
                return Reject("A path, boxes and timeline are required.");
            return Enqueue(() => _encoder.EncodeBoxes3DMessage(
                _recordingId, _options.ApplicationId, entityPath, boxes, snapshot.Clone().ToEntries()),
                Math.Max(1024L, boxes.Count * 48L));
        }

        public bool WriteLineStrips3D(
            string entityPath, IReadOnlyList<RerunLineStrip3D> strips, RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || strips == null || snapshot == null)
                return Reject("A path, line strips and timeline are required.");
            var estimate = strips.Count * 32L;
            if (!CanEnqueue(Math.Max(1024L, estimate), out _, out _))
                return false;
            for (var i = 0; i < strips.Count; i++)
            {
                var count = strips[i].Points?.Count ?? 0;
                if (count < 2)
                    return Reject("Each line strip needs at least two vertices.");
                estimate += (count - 2L) * 12L;
                if ((!HasFile || estimate > _options.MaximumQueueBytes)
                    && (!HasLive || estimate > _options.MaximumLiveMessageBytes))
                    return Reject("Line strips exceed the output queue capacity.");
            }
            return Enqueue(() => _encoder.EncodeLineStrips3DMessage(
                _recordingId, _options.ApplicationId, entityPath, strips, snapshot.Clone().ToEntries()),
                Math.Max(1024L, estimate));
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

        private bool FileFits(long bytes)
            => HasFile && !_fileFailed && !_signalDisposed && _queue.Count < _options.MaximumQueueMessages
                && bytes <= _options.MaximumQueueBytes - _queueBytes;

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

        private RerunOutputs Enqueue(Func<EncodedRerunMessage> encode, long estimate, RerunOutputs to)
        {
            if (!CanEnqueue(estimate, out var file, out var live, to)) return RerunOutputs.None;
            EncodedRerunMessage message;
            try
            {
                message = encode();
            }
            catch (Exception exception)
            {
                RecordEncodingFault(exception);
                Reject(exception?.Message ?? "Unknown Rerun encoding fault.", to);
                return RerunOutputs.None;
            }

            var bytes = message.RrdPayload?.LongLength ?? 0;
            lock (_queueGate)
            {
                if (!_accepting)
                {
                    Reject("Rerun output session is unavailable.", to);
                    return RerunOutputs.None;
                }
                var accepted = RerunOutputs.None;
                if (HasLive && (to & RerunOutputs.Live) != 0)
                {
                    if (!live) RejectLive();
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

        private void WorkerLoop()
        {
            try
            {
                while (true)
                {
                    QueuedMessage item;
                    lock (_queueGate)
                    {
                        if (_abortDrain)
                        {
                            DrainAbandonedQueueLocked();
                            break;
                        }

                        if (_queue.TryDequeue(out item))
                        {
                            _queueBytes -= item.Bytes;
                        }
                        else if (!_accepting)
                        {
                            break;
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
                        break;
                    }
                }
            }
            finally
            {
                FinalizeOwnedResources();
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
