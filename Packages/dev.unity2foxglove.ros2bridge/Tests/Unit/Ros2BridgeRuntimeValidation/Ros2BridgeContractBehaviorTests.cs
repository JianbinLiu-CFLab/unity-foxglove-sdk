// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Behavioral tests for U2R2 health probe header validation, command runner guards, and worker loop contracts.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests
{
    public sealed class Ros2BridgeContractBehaviorTests
    {
        private static readonly FoxRunTransportId ContractProviderId =
            new FoxRunTransportId("unity2foxglove.ros2bridge.contract-behavior-tests");

        [Theory]
        [InlineData("BAD!", (ushort)1, (ushort)0, 16u, 0u, "magic is invalid")]
        [InlineData("U2R2", (ushort)2, (ushort)0, 16u, 0u, "version is unsupported")]
        [InlineData("U2R2", (ushort)1, (ushort)1, 16u, 0u, "flags must be zero")]
        [InlineData("U2R2", (ushort)1, (ushort)0, uint.MaxValue, 0u, "header length is invalid")]
        [InlineData("U2R2", (ushort)1, (ushort)0, 0u, 0u, "header length is invalid")]
        [InlineData("U2R2", (ushort)1, (ushort)0, 16u, uint.MaxValue, "payload length exceeds maximum")]
        public void HealthProbeRejectsMalformedFixedHeaderBeforeAllocatingVariableBody(
            string magic,
            ushort version,
            ushort flags,
            uint headerLength,
            uint payloadLength,
            string expectedErrorFragment)
        {
            var fixedHeader = BuildU2R2FixedHeader(magic, version, flags, headerLength, payloadLength);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Exception serverError = null;
                using var serverReady = new ManualResetEventSlim(false);
                var serverThread = new Thread(() =>
                {
                    try
                    {
                        serverReady.Set();
                        using var serverClient = listener.AcceptTcpClient();
                        using var stream = serverClient.GetStream();
                        stream.ReadTimeout = 5000;
                        var requestHeader = new byte[16];
                        ReadExactProbeBytes(stream, requestHeader);
                        var reqHeaderLen = ReadLittleEndianUInt32(requestHeader, 8);
                        if (reqHeaderLen > 0 && reqHeaderLen <= Ros2BridgeFrameWriter.MaxHeaderBytes)
                        {
                            var discard = new byte[reqHeaderLen];
                            ReadExactProbeBytes(stream, discard);
                        }

                        stream.Write(fixedHeader, 0, fixedHeader.Length);
                        stream.Flush();
                    }
                    catch (Exception ex)
                    {
                        serverError = ex;
                    }
                }) { IsBackground = true };
                serverThread.Start();
                Assert.True(serverReady.Wait(TimeSpan.FromSeconds(5)), "Loopback probe stub thread did not start.");

                var probe = new Ros2BridgeU2R2HealthProbe();
                var result = probe.Ping("127.0.0.1", port, timeoutMs: 5000);

                Assert.True(serverThread.Join(TimeSpan.FromSeconds(5)), "Loopback probe stub thread did not finish.");
                Assert.Null(serverError);
                Assert.False(result.Succeeded);
                Assert.Contains(expectedErrorFragment, result.Message, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public void CommandRunnerRejectsEmptyExecutableAndPreCancelledTokenWithoutSpawningProcess()
        {
            var runner = new ProcessRos2BridgeCommandRunner();

            var emptyResult = runner.Run("   ", "--version", timeoutMs: 500);
            Assert.False(emptyResult.Succeeded);
            Assert.False(emptyResult.TimedOut);
            Assert.Contains("empty", emptyResult.FailureMessage, StringComparison.OrdinalIgnoreCase);

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var cancelledResult = runner.Run("ros2", "--version", timeoutMs: 500, cancelled.Token);
            Assert.False(cancelledResult.Succeeded);
            Assert.False(cancelledResult.TimedOut);
            Assert.Contains("cancelled", cancelledResult.FailureMessage, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void WorkerLoopTreatsConnectFailureWithoutInflatingFrameFailuresAndExitsCleanlyOnShutdownObjectDisposed()
        {
            var owner = FoxRunTransportRetirementOwner.CreateForTests(1);
            var sink = new FaultInjectingBridgeSink(failConnect: true, throwObjectDisposedOnSecondConnect: true);
            using var runtime = BuildContractBridgeRuntime(owner, () => sink, generation: 101);

            runtime.Start(enabled: true, autoConnect: true);
            Assert.True(sink.FirstConnectEntered.Wait(TimeSpan.FromSeconds(2)), "Worker did not attempt initial connect.");
            Assert.True(
                SpinWait.SpinUntil(
                    () => !string.IsNullOrEmpty(runtime.GetStatsSnapshot().LastError),
                    TimeSpan.FromSeconds(2)),
                "Connect failure was not published to runtime stats.");

            var midStats = runtime.GetStatsSnapshot();
            Assert.False(midStats.Connected);
            Assert.Equal(0, midStats.FailedFrames);
            Assert.Contains("injected connect failure", midStats.LastError, StringComparison.OrdinalIgnoreCase);

            runtime.Stop();
            var finalStats = runtime.GetStatsSnapshot();
            Assert.Equal(Ros2BridgeRuntimeLifecycleState.Stopped, runtime.LifecycleState);
            Assert.Equal(0, finalStats.FailedFrames);
            Assert.Equal(0, owner.OccupiedCount);
            Assert.Equal(1, sink.DisposeCalls);
        }

        [Fact]
        public void WorkerLoopSnapshotsRawWireSinkAndStandardSinkIndependentlyAcrossGenerations()
        {
            var owner = FoxRunTransportRetirementOwner.CreateForTests(1);
            var rawSink = new RecordingRawWireBridgeSink();
            using (var rawRuntime = BuildContractBridgeRuntime(owner, () => rawSink, generation: 201))
            {
                rawRuntime.Start(enabled: true, autoConnect: true);
                Assert.True(rawSink.ConnectedSignal.Wait(TimeSpan.FromSeconds(2)), "Raw-wire sink did not connect.");
                var frame = BuildContractBridgeFrame("/plan228/raw_wire", 1);
                Assert.True(rawRuntime.TryEnqueue(frame, out var reason), reason);
                Assert.True(
                    SpinWait.SpinUntil(() => rawRuntime.GetStatsSnapshot().SentFrames == 1, TimeSpan.FromSeconds(2)),
                    "Raw-wire frame was not sent.");
                rawRuntime.Stop();

                Assert.Equal(1, rawSink.RawWireSendCount);
                Assert.Equal(0, rawSink.StandardSendCount);
                Assert.True(rawSink.LastRawWireByteLength > 16);
                Assert.Equal(0, owner.OccupiedCount);
            }

            var standardSink = new RecordingStandardBridgeSink();
            using (var standardRuntime = BuildContractBridgeRuntime(owner, () => standardSink, generation: 202))
            {
                standardRuntime.Start(enabled: true, autoConnect: true);
                Assert.True(standardSink.ConnectedSignal.Wait(TimeSpan.FromSeconds(2)), "Standard sink did not connect.");
                var frame = BuildContractBridgeFrame("/plan228/standard_sink", 2);
                Assert.True(standardRuntime.TryEnqueue(frame, out var reason), reason);
                Assert.True(
                    SpinWait.SpinUntil(() => standardRuntime.GetStatsSnapshot().SentFrames == 1, TimeSpan.FromSeconds(2)),
                    "Standard-sink frame was not sent.");
                standardRuntime.Stop();

                Assert.Equal("/plan228/standard_sink", Assert.Single(standardSink.ReceivedTopics));
                Assert.Equal(0, owner.OccupiedCount);
            }
        }

        private static Ros2BridgeRuntime BuildContractBridgeRuntime(
            FoxRunTransportRetirementOwner owner,
            Func<IRos2BridgeSink> sinkFactory,
            ulong generation)
        {
            return new Ros2BridgeRuntime(
                "127.0.0.1",
                19401,
                queueCapacity: 16,
                reconnectIntervalMs: 25,
                sendTimeoutMs: 500,
                sinkFactory: sinkFactory,
                retirementOwner: owner,
                providerId: ContractProviderId,
                direction: FoxRunTransportDirection.Publish,
                generation: generation,
                joinTimeoutMs: 1000);
        }

        private static Ros2BridgeFrame BuildContractBridgeFrame(string topic, ulong sequence)
        {
            return Ros2BridgeFrame.CreateOwned(
                topic,
                "foxglove_msgs/msg/Log",
                Ros2BridgeFrame.CdrEncoding,
                logTimeNs: 1000UL + sequence,
                sequence: sequence,
                new byte[] { 0, 1, 0, 0, 5, 6, 7, 8 });
        }

        private static byte[] BuildU2R2FixedHeader(
            string magic,
            ushort version,
            ushort flags,
            uint headerLength,
            uint payloadLength)
        {
            var bytes = new byte[16];
            var magicBytes = Encoding.ASCII.GetBytes(magic);
            Buffer.BlockCopy(magicBytes, 0, bytes, 0, Math.Min(4, magicBytes.Length));
            bytes[4] = (byte)(version & 0xFF);
            bytes[5] = (byte)((version >> 8) & 0xFF);
            bytes[6] = (byte)(flags & 0xFF);
            bytes[7] = (byte)((flags >> 8) & 0xFF);
            WriteLittleEndianUInt32(bytes, 8, headerLength);
            WriteLittleEndianUInt32(bytes, 12, payloadLength);
            return bytes;
        }

        private static void WriteLittleEndianUInt32(byte[] target, int offset, uint value)
        {
            target[offset] = (byte)(value & 0xFF);
            target[offset + 1] = (byte)((value >> 8) & 0xFF);
            target[offset + 2] = (byte)((value >> 16) & 0xFF);
            target[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        private static uint ReadLittleEndianUInt32(byte[] source, int offset)
        {
            return (uint)(source[offset]
                | (source[offset + 1] << 8)
                | (source[offset + 2] << 16)
                | (source[offset + 3] << 24));
        }

        private static void ReadExactProbeBytes(NetworkStream stream, byte[] buffer)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = stream.Read(buffer, offset, buffer.Length - offset);
                if (read <= 0)
                    return;
                offset += read;
            }
        }

        private sealed class FaultInjectingBridgeSink : IRos2BridgeSink
        {
            private readonly bool _failConnect;
            private readonly bool _throwObjectDisposedOnSecondConnect;
            private int _connectAttempts;
            private int _disposeCalls;
            private int _connected;

            public FaultInjectingBridgeSink(bool failConnect, bool throwObjectDisposedOnSecondConnect)
            {
                _failConnect = failConnect;
                _throwObjectDisposedOnSecondConnect = throwObjectDisposedOnSecondConnect;
            }

            public ManualResetEventSlim FirstConnectEntered { get; } = new ManualResetEventSlim(false);
            public int DisposeCalls => Volatile.Read(ref _disposeCalls);
            public bool IsConnected => Volatile.Read(ref _connected) != 0;

            public void Connect(string host, int port, int timeoutMs)
            {
                var attempt = Interlocked.Increment(ref _connectAttempts);
                if (attempt == 1)
                    FirstConnectEntered.Set();
                if (attempt >= 2 && _throwObjectDisposedOnSecondConnect)
                    throw new ObjectDisposedException(nameof(FaultInjectingBridgeSink));
                if (_failConnect)
                    throw new InvalidOperationException("injected connect failure");
                Volatile.Write(ref _connected, 1);
            }

            public void Send(Ros2BridgeFrame frame, int timeoutMs)
            {
            }

            public void Disconnect()
            {
                Volatile.Write(ref _connected, 0);
            }

            public void Dispose()
            {
                Interlocked.Increment(ref _disposeCalls);
                Volatile.Write(ref _connected, 0);
            }
        }

        private sealed class RecordingRawWireBridgeSink : IRos2BridgeSink, IRos2BridgeRawWireSink
        {
            private int _connected;
            private int _rawWireSendCount;
            private int _standardSendCount;
            private int _lastRawWireByteLength;

            public ManualResetEventSlim ConnectedSignal { get; } = new ManualResetEventSlim(false);
            public bool IsConnected => Volatile.Read(ref _connected) != 0;
            public int RawWireSendCount => Volatile.Read(ref _rawWireSendCount);
            public int StandardSendCount => Volatile.Read(ref _standardSendCount);
            public int LastRawWireByteLength => Volatile.Read(ref _lastRawWireByteLength);

            public void Connect(string host, int port, int timeoutMs)
            {
                Volatile.Write(ref _connected, 1);
                ConnectedSignal.Set();
            }

            public void SendWire(ReadOnlyMemory<byte> wireBytes, int timeoutMs)
            {
                Volatile.Write(ref _lastRawWireByteLength, wireBytes.Length);
                Interlocked.Increment(ref _rawWireSendCount);
            }

            public void Send(Ros2BridgeFrame frame, int timeoutMs)
            {
                Interlocked.Increment(ref _standardSendCount);
            }

            public void Disconnect()
            {
                Volatile.Write(ref _connected, 0);
            }

            public void Dispose()
            {
                Volatile.Write(ref _connected, 0);
            }
        }

        private sealed class RecordingStandardBridgeSink : IRos2BridgeSink
        {
            private readonly object _listGate = new object();
            private readonly List<string> _receivedTopics = new List<string>();
            private int _connected;

            public ManualResetEventSlim ConnectedSignal { get; } = new ManualResetEventSlim(false);
            public bool IsConnected => Volatile.Read(ref _connected) != 0;

            public IReadOnlyList<string> ReceivedTopics
            {
                get
                {
                    lock (_listGate)
                        return _receivedTopics.ToArray();
                }
            }

            public void Connect(string host, int port, int timeoutMs)
            {
                Volatile.Write(ref _connected, 1);
                ConnectedSignal.Set();
            }

            public void Send(Ros2BridgeFrame frame, int timeoutMs)
            {
                lock (_listGate)
                    _receivedTopics.Add(frame.Topic);
            }

            public void Disconnect()
            {
                Volatile.Write(ref _connected, 0);
            }

            public void Dispose()
            {
                Volatile.Write(ref _connected, 0);
            }
        }
    }
}
