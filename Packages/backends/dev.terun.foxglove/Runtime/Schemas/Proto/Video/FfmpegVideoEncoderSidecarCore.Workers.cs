// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Schemas/Proto/Video
// Purpose: Worker loops, MPEG-TS/packetizer draining, and diagnostics for FfmpegVideoEncoderSidecarCore.

using System;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Foxglove.Schemas.Video
{
    internal sealed partial class FfmpegVideoEncoderSidecarCore
    {
        private async Task RunStdinWriter(Process process, CancellationToken token, int frameBytes)
        {
            try
            {
                var stream = process.StandardInput.BaseStream;
                while (!token.IsCancellationRequested && IsProcessRunning(process))
                {
                    await _inputSignal.WaitAsync(token).ConfigureAwait(false);
                    while (TryDequeueInputFrame(process, token, out var frame))
                    {
                        try
                        {
                            await stream.WriteAsync(frame.Data, 0, frameBytes, token).ConfigureAwait(false);
                            await stream.FlushAsync(token).ConfigureAwait(false);
                        }
                        finally
                        {
                            ReturnInputFrameBuffer(frame);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                RetireFailedProcess(process, token, ex.Message);
            }
        }

        private Task RunStdoutReader(Process process, CancellationToken token)
            => RunStdoutReaderForSession(process, token, Volatile.Read(ref _sessionId));

        private async Task RunStdoutReaderForSession(Process process, CancellationToken token, long sessionId)
        {
            var buffer = new byte[16 * 1024];
            var outputEnded = false;
            try
            {
                var stream = process.StandardOutput.BaseStream;
                // End of stream, not process exit, ends the loop: an exited encoder can still
                // have its final MPEG-TS bytes buffered in the pipe.
                while (!token.IsCancellationRequested)
                {
                    var read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        outputEnded = true;
                        break;
                    }

                    lock (_outputLock)
                    {
                        if (!IsCurrentSessionForTests(process, sessionId))
                            return;
                        if (_mpegTsDemuxer != null)
                        {
                            _mpegTsDemuxer.Append(buffer, 0, read);
                            DrainMpegTs();
                        }
                        else
                        {
                            AppendPacketizer(_packetizer, buffer, 0, read);
                            DrainPacketizer();
                        }
                    }
                }

                lock (_outputLock)
                {
                    if (!IsCurrentSessionForTests(process, sessionId))
                        return;
                    if (_mpegTsDemuxer != null)
                    {
                        _mpegTsDemuxer.Flush();
                        DrainMpegTs();
                    }
                    else
                    {
                        FlushPacketizer(_packetizer);
                        DrainPacketizer();
                    }
                }

                // Retire only after the final access unit left the demuxer: retirement ends the
                // session asynchronously and would otherwise discard the tail.
                if (outputEnded)
                    RetireFailedProcess(process, token, "Encoder stdout ended unexpectedly.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                RetireFailedProcess(process, token, ex.Message);
            }
        }

        private async Task RunStderrReader(Process process, CancellationToken token)
        {
            try
            {
                await ReadBoundedDiagnosticStream(
                    process.StandardError.BaseStream,
                    line => LastStderrLine = line,
                    token,
                    Math.Max(1, _options != null ? OptionMaxStderrLineBytes(_options) : 8192),
                    Math.Max(1, _options != null ? OptionMaxStderrRetainedBytes(_options) : 8192)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    RetireFailedProcess(process, token, ex.Message);
            }
        }

        private static async Task ReadBoundedDiagnosticStream(
            Stream stream,
            Action<string> publishLine,
            CancellationToken token,
            int maxLineBytes,
            int maxRetainedBytes)
        {
            var buffer = new byte[Math.Min(4096, Math.Max(256, maxLineBytes))];
            var lineLimit = Math.Max(1, Math.Min(maxLineBytes, maxRetainedBytes));
            var retained = new byte[lineLimit];
            var retainedCount = 0;
            var truncated = false;

            while (!token.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                if (read <= 0)
                    break;

                for (var i = 0; i < read; i++)
                {
                    var value = buffer[i];
                    if (value == (byte)'\n')
                    {
                        PublishDiagnosticLine(retained, retainedCount, truncated, publishLine);
                        retainedCount = 0;
                        truncated = false;
                        continue;
                    }

                    if (value == (byte)'\r')
                        continue;

                    if (retainedCount < lineLimit)
                        retained[retainedCount++] = value;
                    else
                        truncated = true;
                }
            }

            if (retainedCount > 0 || truncated)
                PublishDiagnosticLine(retained, retainedCount, truncated, publishLine);
        }

        private static void PublishDiagnosticLine(byte[] retained, int retainedCount, bool truncated, Action<string> publishLine)
        {
            var text = retainedCount == 0
                ? string.Empty
                : Encoding.UTF8.GetString(retained, 0, retainedCount);
            publishLine(truncated ? text + " [truncated]" : text);
        }

        private void DrainMpegTs()
        {
            while (_mpegTsDemuxer != null && _mpegTsDemuxer.TryDequeue(out var accessUnit))
            {
                if (!_isDecodableAccessUnit(accessUnit.Data))
                {
                    _timestampMatcher?.TryResolve(accessUnit.Pts90k, out _);
                    LastStderrLine = "FFmpeg MPEG-TS emitted a non-decodable " + _codecToken + " access unit.";
                    Interlocked.Increment(ref _accessUnitsDropped);
                    continue;
                }

                EnqueueAccessUnit(accessUnit.Data, accessUnit.Pts90k);
            }
        }

        private void DrainPacketizer()
        {
            while (TryDequeuePacketizerEvent(_packetizer, out var accessUnit, out var dropped))
            {
                if (dropped)
                {
                    _encodedFrameTimestamps.TryDequeue(out _);
                    continue;
                }

                EnqueueAccessUnit(accessUnit);
            }
        }

        private void EnqueueAccessUnit(byte[] accessUnit)
        {
            if (accessUnit == null || accessUnit.Length == 0)
                return;

            lock (_outputLock)
            {
                // Test-only legacy packetizer path; production output carries PTS in MPEG-TS.
                var hasTimestamp = _encodedFrameTimestamps.TryDequeue(out var capturedNs);
                if (_outputCount >= _maxOutputQueue)
                {
                    LastStderrLine = "FFmpeg " + _codecLabel + " output queue full; encoded frame was dropped.";
                    Interlocked.Increment(ref _accessUnitsDropped);
                    return;
                }

                var timestampNs = 0UL;
                if (hasTimestamp)
                {
                    timestampNs = capturedNs;
                }
                else
                {
                    Interlocked.Increment(ref _timestampQueueUnderflows);
                    LastStderrLine = "FFmpeg " + _codecLabel + " access unit had no queued timestamp.";
                    Interlocked.Increment(ref _accessUnitsDropped);
                    return;
                }
                _outputAccessUnits.Enqueue(new EncodedVideoAccessUnit(accessUnit, timestampNs));
                _outputCount++;
                Interlocked.Increment(ref _accessUnitsProduced);
            }
        }

        private void EnqueueAccessUnit(byte[] accessUnit, long pts90k)
        {
            if (accessUnit == null || accessUnit.Length == 0)
                return;

            lock (_outputLock)
            {
                if (_outputCount >= _maxOutputQueue)
                {
                    _timestampMatcher?.TryResolve(pts90k, out _);
                    LastStderrLine = "FFmpeg " + _codecLabel + " output queue full; encoded frame was dropped.";
                    Interlocked.Increment(ref _accessUnitsDropped);
                    return;
                }

                if (_timestampMatcher == null || !_timestampMatcher.TryResolve(pts90k, out var timestampNs))
                {
                    Interlocked.Increment(ref _timestampQueueUnderflows);
                    LastStderrLine = "FFmpeg " + _codecLabel + " MPEG-TS access unit had no matching capture timestamp.";
                    Interlocked.Increment(ref _accessUnitsDropped);
                    return;
                }

                _outputAccessUnits.Enqueue(new EncodedVideoAccessUnit(accessUnit, timestampNs));
                _outputCount++;
                Interlocked.Increment(ref _accessUnitsProduced);
            }
        }

        internal void AcceptEncodedAccessUnitForTests(byte[] accessUnit)
        {
            if (accessUnit == null)
                throw new ArgumentNullException(nameof(accessUnit));

            if (accessUnit.Length == 0)
                throw new ArgumentException("FFmpeg " + _codecLabel + " access unit must not be empty.", nameof(accessUnit));

            EnqueueAccessUnit(accessUnit);
        }

        internal void EnqueueTimestampForTests(ulong timestampNs)
        {
            _encodedFrameTimestamps.Enqueue(timestampNs);
        }

        private bool IsCurrentSessionForTests(Process process, long sessionId)
            => process != null
                && ReferenceEquals(process, Volatile.Read(ref _process))
                && Volatile.Read(ref _sessionId) == sessionId;

        private bool TryDequeueInputFrame(Process process, CancellationToken token, out QueuedVideoFrame frame)
        {
            lock (_inputLock)
            {
                frame = default;
                if (token.IsCancellationRequested || !ReferenceEquals(process, Volatile.Read(ref _process)))
                    return false;
                if (!_inputFrames.TryDequeue(out frame))
                    return false;

                if (_inputCount > 0)
                    _inputCount--;
                if (_mpegTsDemuxer != null)
                    _timestampMatcher.Track(frame.TimestampNs);
                else
                    _encodedFrameTimestamps.Enqueue(frame.TimestampNs);
                return true;
            }
        }

        private static void ReturnInputFrameBuffer(QueuedVideoFrame frame)
        {
            if (frame.Pooled && frame.Data != null && frame.Data.Length > 0)
                ArrayPool<byte>.Shared.Return(frame.Data);
        }

        private static string OptionFfmpegPath(object options) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.FfmpegPath,
            FfmpegH265EncoderOptions h265 => h265.FfmpegPath,
            null => null,
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options.GetType().FullName)
        };

        private static int OptionFrameRate(object options) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.FrameRate,
            FfmpegH265EncoderOptions h265 => h265.FrameRate,
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static int OptionFrameByteCount(object options) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.FrameByteCount,
            FfmpegH265EncoderOptions h265 => h265.FrameByteCount,
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static int OptionMaxInputQueue(object options) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.MaxInputQueue,
            FfmpegH265EncoderOptions h265 => h265.MaxInputQueue,
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static int OptionMaxOutputQueue(object options) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.MaxOutputQueue,
            FfmpegH265EncoderOptions h265 => h265.MaxOutputQueue,
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static int OptionMaxStderrLineBytes(object options) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.MaxStderrLineBytes,
            FfmpegH265EncoderOptions h265 => h265.MaxStderrLineBytes,
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static int OptionMaxStderrRetainedBytes(object options) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.MaxStderrRetainedBytes,
            FfmpegH265EncoderOptions h265 => h265.MaxStderrRetainedBytes,
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static bool ValidateOptions(object options, out string error) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.Validate(out error),
            FfmpegH265EncoderOptions h265 => h265.Validate(out error),
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static ProcessStartInfo CreateOptionsStartInfo(object options, string versionLine) => options switch
        {
            FfmpegH264EncoderOptions h264 => h264.CreateStartInfo(versionLine),
            FfmpegH265EncoderOptions h265 => h265.CreateStartInfo(versionLine),
            _ => throw new InvalidOperationException("Unsupported FFmpeg options type: " + options?.GetType().FullName)
        };

        private static void AppendPacketizer(object packetizer, byte[] buffer, int offset, int count)
        {
            switch (packetizer)
            {
                case H264AnnexBAccessUnitPacketizer h264:
                    h264.Append(buffer, offset, count);
                    break;
                case H265AnnexBAccessUnitPacketizer h265:
                    h265.Append(buffer, offset, count);
                    break;
                default:
                    throw new InvalidOperationException("Unsupported FFmpeg packetizer type: " + packetizer?.GetType().FullName);
            }
        }

        private static void FlushPacketizer(object packetizer)
        {
            switch (packetizer)
            {
                case H264AnnexBAccessUnitPacketizer h264:
                    h264.FlushPendingEvents();
                    break;
                case H265AnnexBAccessUnitPacketizer h265:
                    h265.FlushPendingEvents();
                    break;
                default:
                    throw new InvalidOperationException("Unsupported FFmpeg packetizer type: " + packetizer?.GetType().FullName);
            }
        }

        private static bool TryDequeuePacketizerEvent(object packetizer, out byte[] accessUnit, out bool dropped) => packetizer switch
        {
            H264AnnexBAccessUnitPacketizer h264 => h264.TryDequeueEvent(out accessUnit, out dropped),
            H265AnnexBAccessUnitPacketizer h265 => h265.TryDequeueEvent(out accessUnit, out dropped),
            _ => throw new InvalidOperationException("Unsupported FFmpeg packetizer type: " + packetizer?.GetType().FullName)
        };
    }
}
