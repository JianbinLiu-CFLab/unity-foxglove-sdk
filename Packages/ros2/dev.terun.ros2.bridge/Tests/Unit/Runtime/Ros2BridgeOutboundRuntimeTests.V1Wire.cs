// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Runtime tests for the version 1 messages that the Bridge worker sends.

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed partial class Ros2BridgeOutboundRuntimeTests
    {
        [Fact]
        public void ProviderStatsExposeFullWireOwnershipAndPersistAfterStop()
        {
            var sink = new RawWireRecordingSink();
            using var runtime = Runtime(sink, queueCapacity: 8);
            runtime.Start(enabled: true, autoConnect: true);
            Assert.True(
                sink.ConnectEntered.Wait(TimeSpan.FromSeconds(2)),
                "worker did not enter Connect");
            var frame = Frame("/phase186/stats/raw", 1);
            var expectedWire = Ros2BridgeFrameWriter.Write(frame);

            Enqueue(runtime, frame);
            var queued = runtime.GetStatsSnapshot();
            Assert.Equal(1, queued.AcceptedFrames);
            Assert.Equal(1, queued.QueuedFrames);
            Assert.Equal(expectedWire.Length, queued.QueuedBytes);
            Assert.Equal(0, queued.TransientBytes);
            Assert.Equal(0, queued.InFlightBytes);

            sink.ReleaseConnect.Set();
            Assert.True(
                SpinWait.SpinUntil(
                    () => sink.RawSendCount == 1,
                    TimeSpan.FromSeconds(3)),
                "worker did not write the owned wire frame");
            Assert.Equal(expectedWire, sink.CaptureWire());
            Assert.Equal(0, sink.LegacySendCount);

            runtime.Stop();
            Assert.False(
                runtime.TryEnqueue(frame, out var afterStopReason));
            Assert.Contains(
                "disabled",
                afterStopReason,
                StringComparison.OrdinalIgnoreCase);
            var stopped = runtime.GetStatsSnapshot();
            Assert.Equal(1, stopped.AcceptedFrames);
            Assert.Equal(1, stopped.SentFrames);
            Assert.Equal(0, stopped.QueuedFrames);
            Assert.Equal(0, stopped.QueuedBytes);
            Assert.Equal(0, stopped.TransientBytes);
            Assert.Equal(0, stopped.InFlightBytes);
            Assert.Equal(0, stopped.ReplacedFrames);
            Assert.Equal(0, stopped.OversizeFrames);
            Assert.Equal(0, stopped.BackpressureRejectedFrames);
            Assert.Equal(1, stopped.RejectedAfterStopFrames);
            Assert.Equal(0, stopped.FaultedFrames);
            Assert.Equal(0, stopped.DisposalFailures);
        }

        [Fact]
        public void FailedVersion1SendReturnsItsBytesAndTheNextFrameFollowsTheReconnect()
        {
            var sink = new RawWireRecordingSink { FailingSends = 1 };
            using var runtime = Runtime(sink, queueCapacity: 8);
            sink.ReleaseConnect.Set();
            runtime.Start(enabled: true, autoConnect: true);

            Enqueue(runtime, Frame("/phase186/raw/retry", 1));
            Assert.True(
                SpinWait.SpinUntil(
                    () => runtime.GetStatsSnapshot().FailedFrames == 1,
                    TimeSpan.FromSeconds(5)),
                "worker did not report the failed send");
            Assert.Equal(0, runtime.GetStatsSnapshot().QueuedBytes);

            var next = Frame("/phase186/raw/retry", 2);
            Enqueue(runtime, next);
            Assert.True(
                SpinWait.SpinUntil(
                    () => runtime.GetStatsSnapshot().SentFrames == 1,
                    TimeSpan.FromSeconds(5)),
                "worker did not send after the reconnect");
            Assert.Equal(Ros2BridgeFrameWriter.Write(next), sink.CaptureWire());
            var settled = runtime.GetStatsSnapshot();
            Assert.Equal(2, settled.AcceptedFrames);
            Assert.Equal(1, settled.FailedFrames);
            Assert.Equal(0, settled.QueuedFrames);
            Assert.Equal(0, settled.QueuedBytes);
        }

        /// <summary>The budget of the queue covers all that a send holds, so the payload must not be copied for it.</summary>
        [Fact]
        public void Version1SendHoldsOnlyTheBytesThatTheBudgetCounts()
        {
            var payload = new byte[1024 * 1024];
            payload[1] = 1;
            var frame = Ros2BridgeFrame.CreateOwned(
                "/phase186/raw/large",
                "foxglove_msgs/msg/Log",
                Ros2BridgeFrame.CdrEncoding,
                logTimeNs: 1,
                sequence: 1,
                payload);
            ArraySegment<byte> sentPayload = default;
            var wireBytes = 0;
            using var sending = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            var sink = new RawWireRecordingSink
            {
                Sending = (header, body) =>
                {
                    wireBytes = header.Length + body.Length;
                    MemoryMarshal.TryGetArray(body, out sentPayload);
                    sending.Set();
                    release.Wait(TimeSpan.FromSeconds(10));
                }
            };
            using var runtime = Runtime(sink, queueCapacity: 8);
            sink.ReleaseConnect.Set();
            runtime.Start(enabled: true, autoConnect: true);
            Enqueue(runtime, frame);

            Assert.True(sending.Wait(TimeSpan.FromSeconds(5)), "worker did not send");
            var blocked = runtime.GetStatsSnapshot();
            release.Set();

            Assert.Same(payload, sentPayload.Array);
            Assert.Equal(wireBytes, blocked.QueuedBytes + blocked.InFlightBytes);
            Assert.Equal(0, blocked.TransientBytes);
            Assert.True(
                SpinWait.SpinUntil(
                    () => runtime.GetStatsSnapshot().SentFrames == 1,
                    TimeSpan.FromSeconds(5)),
                "worker did not finish the send");
            var settled = runtime.GetStatsSnapshot();
            Assert.Equal(0, settled.QueuedBytes + settled.InFlightBytes + settled.TransientBytes);
            Assert.Equal(Ros2BridgeFrameWriter.Write(frame), sink.CaptureWire());
        }

        private sealed class RawWireRecordingSink :
            IRos2BridgeSink,
            IRos2BridgeRawWireSink
        {
            private readonly object _gate = new object();
            private byte[] _wire;
            private int _connected;
            private int _legacySendCount;
            private int _rawSendCount;

            internal int FailingSends;

            internal Action<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>> Sending;

            internal ManualResetEventSlim ConnectEntered { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim ReleaseConnect { get; } =
                new ManualResetEventSlim(false);

            public bool IsConnected =>
                Volatile.Read(ref _connected) != 0;

            internal int LegacySendCount =>
                Volatile.Read(ref _legacySendCount);

            internal int RawSendCount =>
                Volatile.Read(ref _rawSendCount);

            public void Connect(
                string host,
                int port,
                int timeoutMs)
            {
                _ = host;
                _ = port;
                _ = timeoutMs;
                ConnectEntered.Set();
                if (!ReleaseConnect.Wait(TimeSpan.FromSeconds(3)))
                {
                    throw new TimeoutException(
                        "test did not release Bridge connect");
                }
                Volatile.Write(ref _connected, 1);
            }

            public void Send(
                Ros2BridgeFrame frame,
                int timeoutMs)
            {
                _ = frame;
                _ = timeoutMs;
                Interlocked.Increment(ref _legacySendCount);
            }

            public void SendWire(
                ReadOnlyMemory<byte> wireBytes,
                ReadOnlyMemory<byte> payload,
                int timeoutMs)
            {
                _ = timeoutMs;
                Sending?.Invoke(wireBytes, payload);
                if (Interlocked.Decrement(ref FailingSends) >= 0)
                    throw new IOException("The peer closed the connection.");
                lock (_gate)
                    _wire = wireBytes.ToArray().Concat(payload.ToArray()).ToArray();
                Interlocked.Increment(ref _rawSendCount);
            }

            public void Disconnect()
            {
                Volatile.Write(ref _connected, 0);
                ReleaseConnect.Set();
            }

            public void Dispose()
            {
                Disconnect();
                ConnectEntered.Dispose();
                ReleaseConnect.Dispose();
            }

            internal byte[] CaptureWire()
            {
                lock (_gate)
                    return _wire == null ? Array.Empty<byte>() : (byte[])_wire.Clone();
            }
        }
    }
}
