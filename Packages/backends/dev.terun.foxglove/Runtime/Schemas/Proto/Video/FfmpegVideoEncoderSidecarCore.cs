// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Schemas/Proto/Video
// Purpose: Shared external FFmpeg encoder process wrapper with bounded queues.

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Components;

namespace Foxglove.Schemas.Video
{
    internal sealed partial class FfmpegVideoEncoderSidecarCore : IDisposable
    {
        private const int ShutdownTimeoutMs = 500;

        private readonly string _codecLabel;
        private readonly string _codecToken;
        private readonly Func<object> _defaultOptionsFactory;
        private readonly Func<object> _packetizerFactory;
        private readonly Func<byte[], bool> _isDecodableAccessUnit;
        private readonly ConcurrentQueue<QueuedVideoFrame> _inputFrames = new ConcurrentQueue<QueuedVideoFrame>();
        private readonly ConcurrentQueue<ulong> _encodedFrameTimestamps = new ConcurrentQueue<ulong>();
        private readonly ConcurrentQueue<EncodedVideoAccessUnit> _outputAccessUnits = new ConcurrentQueue<EncodedVideoAccessUnit>();
        private readonly object _startStopLock = new object();
        private readonly object _inputLock = new object();
        private readonly object _outputLock = new object();
        private readonly SemaphoreSlim _inputSignal = new SemaphoreSlim(0);
        private Process _process;
        private CancellationTokenSource _stop;
        private Task _stdinTask;
        private Task _stdoutTask;
        private Task _stderrTask;
        private long _sessionId;
        private object _options;
        private object _packetizer;
        private MpegTsVideoDemuxer _mpegTsDemuxer;
        private FfmpegTimestampMatcher _timestampMatcher;
        private int _maxInputQueue = 2;
        private int _maxOutputQueue = 4;
        private int _inputCount;
        private int _outputCount;
        private long _framesSubmitted;
        private long _accessUnitsProduced;
        private long _accessUnitsDropped;
        private long _timestampQueueUnderflows;
        private string _lastStderrLine;
        private string _lastError;

        internal FfmpegVideoEncoderSidecarCore(
            string codecLabel,
            string codecToken,
            Func<object> defaultOptionsFactory,
            Func<object> packetizerFactory,
            Func<byte[], bool> isDecodableAccessUnit)
        {
            _codecLabel = codecLabel ?? throw new ArgumentNullException(nameof(codecLabel));
            _codecToken = codecToken ?? throw new ArgumentNullException(nameof(codecToken));
            _defaultOptionsFactory = defaultOptionsFactory ?? throw new ArgumentNullException(nameof(defaultOptionsFactory));
            _packetizerFactory = packetizerFactory ?? throw new ArgumentNullException(nameof(packetizerFactory));
            _isDecodableAccessUnit = isDecodableAccessUnit ?? throw new ArgumentNullException(nameof(isDecodableAccessUnit));
        }

        public bool IsRunning
        {
            get
            {
                var process = Volatile.Read(ref _process);
                if (process == null)
                    return false;

                try
                {
                    return !process.HasExited;
                }
                catch
                {
                    return false;
                }
            }
        }

        public long FramesSubmitted => Interlocked.Read(ref _framesSubmitted);
        public long AccessUnitsProduced => Interlocked.Read(ref _accessUnitsProduced);
        public long AccessUnitsDropped => Interlocked.Read(ref _accessUnitsDropped);
        public long TimestampQueueUnderflows => Interlocked.Read(ref _timestampQueueUnderflows);
        public int OutputQueueDepth => Volatile.Read(ref _outputCount);
        public int MaxOutputQueue => Volatile.Read(ref _maxOutputQueue);
        public int InputQueueDepth => Volatile.Read(ref _inputCount);
        public int MaxInputQueue => Volatile.Read(ref _maxInputQueue);
        internal int PendingTimestampCountForTests => _encodedFrameTimestamps.Count + (_timestampMatcher?.PendingCount ?? 0);
        public string LastStderrLine
        {
            get => Volatile.Read(ref _lastStderrLine);
            private set => Volatile.Write(ref _lastStderrLine, value);
        }
        public string LastDiagnosticLine => LastStderrLine ?? LastError;
        public string LastError
        {
            get => Volatile.Read(ref _lastError);
            private set => Volatile.Write(ref _lastError, value);
        }

        public bool Start(object options)
        {
            lock (_startStopLock)
                return StartNoLock(options);
        }

        private bool StartNoLock(object options)
        {
            if (IsRunning)
                return true;

            Stop(clearOutputQueue: true);

            _options = options ?? _defaultOptionsFactory();
            _packetizer = _packetizerFactory();
            _mpegTsDemuxer = new MpegTsVideoDemuxer();
            _timestampMatcher = new FfmpegTimestampMatcher();
            _timestampMatcher.Reset(OptionFrameRate(_options));
            LastError = null;

            if (!ValidateOptions(_options, out var validationError))
            {
                LastError = validationError;
                return false;
            }

            _maxInputQueue = Math.Max(1, OptionMaxInputQueue(_options));
            _maxOutputQueue = Math.Max(1, OptionMaxOutputQueue(_options));

            try
            {
                var executableCheck = FfmpegExecutableCheck.Check(OptionFfmpegPath(_options), 1000);
                var process = new Process
                {
                    StartInfo = CreateOptionsStartInfo(_options, executableCheck.VersionLine),
                    EnableRaisingEvents = true
                };
                Volatile.Write(ref _process, process);

                if (!process.Start())
                {
                    LastError = "FFmpeg process failed to start.";
                    Stop();
                    return false;
                }

                var stop = new CancellationTokenSource();
                Volatile.Write(ref _stop, stop);
                var token = stop.Token;
                var sessionId = Interlocked.Increment(ref _sessionId);
                var frameBytes = OptionFrameByteCount(_options);
                _stdinTask = Task.Run(() => RunStdinWriter(process, token, frameBytes));
                _stdoutTask = Task.Run(() => RunStdoutReaderForSession(process, token, sessionId));
                _stderrTask = Task.Run(() => RunStderrReader(process, token));
                return true;
            }
            catch (Win32Exception ex)
            {
                LastError = BuildStartFailureMessage(OptionFfmpegPath(_options), ex.Message);
                Stop();
                return false;
            }
            catch (FileNotFoundException ex)
            {
                LastError = BuildStartFailureMessage(OptionFfmpegPath(_options), ex.Message);
                Stop();
                return false;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Stop();
                return false;
            }
        }

        private static string BuildStartFailureMessage(string ffmpegPath, string detail)
        {
            var configured = string.IsNullOrWhiteSpace(ffmpegPath) ? "ffmpeg" : ffmpegPath.Trim();
            var suffix = string.IsNullOrEmpty(detail) ? "" : " Detail: " + detail;
            if (string.Equals(configured, "ffmpeg", StringComparison.OrdinalIgnoreCase))
            {
                return "FFmpeg executable was not found in the Unity process PATH. "
                    + "Leave FFmpeg Path empty only when Unity can resolve ffmpeg; otherwise use the FFmpeg Path ... button to select ffmpeg.exe. "
                    + "Restart Unity after changing PATH."
                    + suffix;
            }

            return "FFmpeg executable was not found at the configured FFmpeg Path: "
                + configured
                + ". Use the FFmpeg Path ... button to select a valid executable."
                + suffix;
        }

        public bool TrySubmitFrame(byte[] rgb24Frame, ulong timestampNs)
        {
            var process = Volatile.Read(ref _process);
            if (rgb24Frame == null || rgb24Frame.Length == 0 || !IsProcessRunning(process))
                return false;

            return TryEnqueueFrame(process, new CameraVideoArrayFrameBytesSource(rgb24Frame), timestampNs);
        }

        internal bool TrySubmitFrameSource<TFrameBytes>(TFrameBytes frame, ulong timestampNs)
            where TFrameBytes : struct, ICameraVideoFrameBytesSource
        {
            var process = Volatile.Read(ref _process);
            if (frame.Length <= 0 || !IsProcessRunning(process))
                return false;

            return TryEnqueueFrame(process, frame, timestampNs);
        }

        private bool TryEnqueueFrame<TFrameBytes>(
            Process submittingProcess,
            TFrameBytes frame,
            ulong timestampNs)
            where TFrameBytes : struct, ICameraVideoFrameBytesSource
        {
            var expectedBytes = _options != null ? OptionFrameByteCount(_options) : 0;
            if (expectedBytes <= 0)
            {
                LastError = "FFmpeg " + _codecLabel + " encoder dimensions produce an invalid RGB24 frame size.";
                return false;
            }

            if (frame.Length != expectedBytes)
            {
                LastError = "RGB24 frame byte count does not match encoder dimensions.";
                return false;
            }

            var copy = ArrayPool<byte>.Shared.Rent(expectedBytes);
            try
            {
                frame.CopyTo(copy);
            }
            catch
            {
                ArrayPool<byte>.Shared.Return(copy);
                throw;
            }

            return EnqueueCopiedFrame(submittingProcess, copy, timestampNs, expectedBytes);
        }

        private bool EnqueueCopiedFrame(
            Process submittingProcess,
            byte[] copy,
            ulong timestampNs,
            int expectedBytes)
        {
            lock (_inputLock)
            {
                if (!ReferenceEquals(submittingProcess, Volatile.Read(ref _process))
                    || !IsProcessRunning(submittingProcess))
                {
                    ReturnInputFrameBuffer(new QueuedVideoFrame(copy, timestampNs, pooled: true, length: expectedBytes));
                    return false;
                }

                while (_inputCount >= _maxInputQueue && _inputFrames.TryDequeue(out var dropped))
                {
                    _inputCount--;
                    ReturnInputFrameBuffer(dropped);
                }

                // Pending raw frames and written-but-unpaired frames share one finite budget.
                if ((long)_inputCount + PendingTimestampCountForTests >= (long)_maxInputQueue + _maxOutputQueue)
                {
                    ReturnInputFrameBuffer(new QueuedVideoFrame(copy, timestampNs, pooled: true, length: expectedBytes));
                    return false;
                }

                var signalInput = _inputCount == 0;
                _inputFrames.Enqueue(new QueuedVideoFrame(copy, timestampNs, pooled: true, length: expectedBytes));
                _inputCount++;
                if (signalInput)
                    _inputSignal.Release();
            }

            Interlocked.Increment(ref _framesSubmitted);
            return true;
        }

        public bool TryDequeueAccessUnit(out byte[] accessUnit)
        {
            if (TryDequeueEncodedAccessUnit(out EncodedVideoAccessUnit timestamped))
            {
                accessUnit = timestamped.Data;
                return true;
            }

            accessUnit = null;
            return false;
        }

        public bool TryDequeueEncodedAccessUnit(out EncodedVideoAccessUnit accessUnit)
        {
            lock (_outputLock)
            {
                if (!_outputAccessUnits.TryDequeue(out accessUnit))
                    return false;

                _outputCount--;
                return true;
            }
        }

        public void Stop()
        {
            Stop(clearOutputQueue: true);
        }

        private void Stop(bool clearOutputQueue)
        {
            lock (_startStopLock)
                StopNoLock(clearOutputQueue);
        }

        private void StopNoLock(bool clearOutputQueue)
        {
            Interlocked.Increment(ref _sessionId);
            var stop = Interlocked.Exchange(ref _stop, null);
            if (stop != null && !stop.IsCancellationRequested)
                stop.Cancel();

            Process process;
            lock (_inputLock)
                process = Interlocked.Exchange(ref _process, null);
            var stdinTask = Interlocked.Exchange(ref _stdinTask, null);
            var stdoutTask = Interlocked.Exchange(ref _stdoutTask, null);
            var stderrTask = Interlocked.Exchange(ref _stderrTask, null);
            if (process != null)
            {
                var deadlineUtc = DateTime.UtcNow.AddMilliseconds(ShutdownTimeoutMs);
                try
                {
                    if (!process.HasExited)
                        process.StandardInput.BaseStream.Close();
                }
                catch
                {
                    // Best-effort shutdown.
                }

                try
                {
                    if (!process.HasExited)
                        process.Kill();
                }
                catch
                {
                    // Process may already have exited.
                }

                try
                {
                    process.WaitForExit(RemainingMilliseconds(deadlineUtc));
                }
                catch
                {
                    // Ignore wait failures during best-effort shutdown.
                }

                WaitForTask(stdinTask, "stdin", deadlineUtc);
                WaitForTask(stdoutTask, "stdout", deadlineUtc);
                WaitForTask(stderrTask, "stderr", deadlineUtc);
                process.Dispose();
            }

            stop?.Dispose();
            DrainInputQueue();
            if (clearOutputQueue)
                DrainOutputQueue();
        }

        public void Dispose()
        {
            Stop(clearOutputQueue: false);
        }

        private void DrainInputQueue()
        {
            lock (_inputLock)
            {
                while (_inputFrames.TryDequeue(out var frame))
                {
                    ReturnInputFrameBuffer(frame);
                }

                _inputCount = 0;
                while (_inputSignal.Wait(0))
                {
                }
            }

            while (_encodedFrameTimestamps.TryDequeue(out _))
            {
            }
            _timestampMatcher?.Clear();
        }

        private void DrainOutputQueue()
        {
            lock (_outputLock)
            {
                while (_outputAccessUnits.TryDequeue(out _))
                {
                }

                _outputCount = 0;
            }
        }

        private static bool IsProcessRunning(Process process)
        {
            if (process == null)
                return false;

            try
            {
                return !process.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private void RetireFailedProcess(Process process, CancellationToken token, string error)
        {
            if (token.IsCancellationRequested || !ReferenceEquals(process, Volatile.Read(ref _process)))
                return;

            LastError = error;
            // Kill only the failed session's process; never wait on the calling worker itself.
            TryKillProcess(process);
            Task.Run(() =>
            {
                lock (_startStopLock)
                {
                    if (ReferenceEquals(process, Volatile.Read(ref _process)))
                        StopNoLock(clearOutputQueue: false);
                }
            });
        }

        private static void TryKillProcess(Process process)
        {
            try
            {
                if (process != null && !process.HasExited)
                    process.Kill();
            }
            catch
            {
                // Another lifecycle path may already have retired this process.
            }
        }

        private void WaitForTask(Task task, string taskName, DateTime deadlineUtc)
        {
            if (task == null || task.IsCompleted)
                return;

            try
            {
                task.Wait(RemainingMilliseconds(deadlineUtc));
            }
            catch
            {
                // Best-effort task shutdown.
            }

            if (!task.IsCompleted)
                LastError = "FFmpeg " + _codecLabel + " shutdown timed out waiting for the " + taskName + " task.";
        }

        private static int RemainingMilliseconds(DateTime deadlineUtc)
            => Math.Max(0, (int)(deadlineUtc - DateTime.UtcNow).TotalMilliseconds);
    }
}
