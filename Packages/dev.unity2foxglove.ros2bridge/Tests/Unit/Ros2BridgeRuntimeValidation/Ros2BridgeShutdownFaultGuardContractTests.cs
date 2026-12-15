// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Behavioral contract tests for ROS2 Bridge worker shutdown ObjectDisposedException exit and top-level failure guard.

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests
{
    public sealed class Ros2BridgeShutdownFaultGuardContractTests
    {
        private static readonly FoxRunTransportId ShutdownGuardProviderId =
            new FoxRunTransportId("unity2foxglove.ros2bridge.shutdown-fault-guard-tests");

        [Fact]
        public async Task WorkerLoopTreatsObjectDisposedExceptionDuringShutdownAsCleanExitWithoutFrameFailure()
        {
            var owner = FoxRunTransportRetirementOwner.CreateForTests(1);
            var sink = new ShutdownDisposingSink();
            using var runtime = new Ros2BridgeRuntime(
                host: "127.0.0.1",
                port: 19091,
                queueCapacity: 8,
                reconnectIntervalMs: 50,
                sendTimeoutMs: 500,
                sinkFactory: () => sink,
                retirementOwner: owner,
                providerId: ShutdownGuardProviderId,
                direction: FoxRunTransportDirection.Publish,
                generation: 101,
                joinTimeoutMs: 2000);

            runtime.Start(enabled: true, autoConnect: true);
            Assert.True(sink.ConnectEnteredSignal.Wait(TimeSpan.FromSeconds(2)), "Worker did not enter Connect.");

            // Stop sets _stopRequested and calls Disconnect(); dispose _signal before releasing Connect()
            // so WorkerLoop hits _signal.WaitOne() -> ObjectDisposedException while ShouldStop(generation) is true.
            var leaseField = typeof(Ros2BridgeRuntime).GetField(
                "_run",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(leaseField);
            var lease = leaseField.GetValue(runtime);
            Assert.NotNull(lease);
            var signalField = lease.GetType().GetField(
                "_signal",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(signalField);
            var signal = Assert.IsType<AutoResetEvent>(signalField.GetValue(lease));

            var stopTask = Task.Run(() => runtime.Stop());
            Assert.True(sink.DisconnectCalledSignal.Wait(TimeSpan.FromSeconds(2)), "Stop did not wake sink via Disconnect.");

            signal.Dispose();
            sink.ReleaseConnectSignal.Set();
            var completed = await Task.WhenAny(stopTask, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.Same(stopTask, completed);
            await stopTask;

            var stats = runtime.GetStatsSnapshot();
            Assert.Equal(Ros2BridgeRuntimeLifecycleState.Stopped, runtime.LifecycleState);
            Assert.Equal(0, owner.OccupiedCount);
            Assert.Equal(0L, stats.FailedFrames);
            Assert.True(string.IsNullOrEmpty(stats.LastError), "Unexpected shutdown error: " + stats.LastError);
            Assert.Equal(1, sink.ObservedDisposeCount);
        }

        [Fact]
        public void WorkerLoopTopLevelFailureGuardRecordsConnectSendAndOuterLoopFailuresCleanly()
        {
            // 1. Connect failure path: MarkFailure(..., disconnect: true, countFrameFailure: false)
            var connectOwner = FoxRunTransportRetirementOwner.CreateForTests(1);
            var connectFaultSink = new ConnectFaultingSink("injected-bridge-connect-fault");
            using (var connectRuntime = new Ros2BridgeRuntime(
                host: "127.0.0.1",
                port: 19092,
                queueCapacity: 8,
                reconnectIntervalMs: 200,
                sendTimeoutMs: 500,
                sinkFactory: () => connectFaultSink,
                retirementOwner: connectOwner,
                providerId: ShutdownGuardProviderId,
                direction: FoxRunTransportDirection.Publish,
                generation: 102,
                joinTimeoutMs: 2000))
            {
                connectRuntime.Start(enabled: true, autoConnect: true);
                Assert.True(
                    SpinWait.SpinUntil(
                        () => (connectRuntime.GetStatsSnapshot().LastError ?? string.Empty)
                            .IndexOf("injected-bridge-connect-fault", StringComparison.Ordinal) >= 0,
                        TimeSpan.FromSeconds(3)),
                    "Expected connect failure diagnostic in LastError.");

                var stats = connectRuntime.GetStatsSnapshot();
                Assert.False(stats.Connected);
                Assert.Equal(0L, stats.FailedFrames);

                connectRuntime.Stop();
                Assert.Equal(0, connectOwner.OccupiedCount);
            }

            // 2. Outer WorkerLoop top-level failure guard: IsConnected throws outside EnsureConnected's inner try/catch.
            var outerOwner = FoxRunTransportRetirementOwner.CreateForTests(1);
            var outerFaultSink = new IsConnectedFaultingSink("injected-bridge-outer-loop-fault");
            using (var outerRuntime = new Ros2BridgeRuntime(
                host: "127.0.0.1",
                port: 19094,
                queueCapacity: 8,
                reconnectIntervalMs: 500,
                sendTimeoutMs: 500,
                sinkFactory: () => outerFaultSink,
                retirementOwner: outerOwner,
                providerId: ShutdownGuardProviderId,
                direction: FoxRunTransportDirection.Publish,
                generation: 104,
                joinTimeoutMs: 2000))
            {
                outerRuntime.Start(enabled: true, autoConnect: true);
                Assert.True(outerFaultSink.ConnectedSignal.Wait(TimeSpan.FromSeconds(2)), "Outer guard test did not connect.");

                // Enqueue a frame to wake the worker immediately so EnsureConnected checks _sink.IsConnected.
                var wakeFrame = new Ros2BridgeFrame(
                    topic: "/plan229b/outer_fault",
                    schemaName: "foxglove_msgs/msg/Log",
                    encoding: Ros2BridgeFrame.CdrEncoding,
                    logTimeNs: 1000UL,
                    sequence: 1UL,
                    payload: new byte[] { 1, 2, 3 });
                Assert.True(outerRuntime.TryEnqueue(wakeFrame, out _));

                Assert.True(
                    SpinWait.SpinUntil(
                        () => (outerRuntime.GetStatsSnapshot().LastError ?? string.Empty)
                            .IndexOf("injected-bridge-outer-loop-fault", StringComparison.Ordinal) >= 0
                            && outerFaultSink.ObservedDisconnectCount >= 1,
                        TimeSpan.FromSeconds(3)),
                    "Expected outer WorkerLoop catch guard to record failure and disconnect.");

                var stats = outerRuntime.GetStatsSnapshot();
                Assert.False(stats.Connected);
                Assert.True(stats.FailedFrames >= 1L);

                outerRuntime.Stop();
                Assert.Equal(0, outerOwner.OccupiedCount);
            }

            // 3. Send failure path: worker catches recoverable exception, disconnects, records LastError, and shuts down cleanly.
            var sendOwner = FoxRunTransportRetirementOwner.CreateForTests(1);
            var sendFaultSink = new SendFaultingSink("injected-bridge-send-fault");
            using (var sendRuntime = new Ros2BridgeRuntime(
                host: "127.0.0.1",
                port: 19093,
                queueCapacity: 8,
                reconnectIntervalMs: 500,
                sendTimeoutMs: 500,
                sinkFactory: () => sendFaultSink,
                retirementOwner: sendOwner,
                providerId: ShutdownGuardProviderId,
                direction: FoxRunTransportDirection.Publish,
                generation: 103,
                joinTimeoutMs: 2000))
            {
                sendRuntime.Start(enabled: true, autoConnect: true);
                Assert.True(sendFaultSink.ConnectedSignal.Wait(TimeSpan.FromSeconds(2)), "Worker did not connect.");

                var frame = new Ros2BridgeFrame(
                    topic: "/plan229b/send_fault",
                    schemaName: "foxglove_msgs/msg/Log",
                    encoding: Ros2BridgeFrame.CdrEncoding,
                    logTimeNs: 2000UL,
                    sequence: 1UL,
                    payload: new byte[] { 5, 6, 7, 8 });
                Assert.True(sendRuntime.TryEnqueue(frame, out _));

                Assert.True(
                    SpinWait.SpinUntil(
                        () => (sendRuntime.GetStatsSnapshot().LastError ?? string.Empty)
                            .IndexOf("injected-bridge-send-fault", StringComparison.Ordinal) >= 0
                            && sendFaultSink.ObservedDisconnectCount >= 1,
                        TimeSpan.FromSeconds(3)),
                    "Expected send failure diagnostic and disconnect.");

                var stats = sendRuntime.GetStatsSnapshot();
                Assert.False(stats.Connected);
                Assert.True(stats.FailedFrames >= 1L);

                sendRuntime.Stop();
                Assert.Equal(0, sendOwner.OccupiedCount);
            }
        }

        private sealed class ShutdownDisposingSink : IRos2BridgeSink
        {
            private int _disposeCount;

            internal ManualResetEventSlim ConnectEnteredSignal { get; } = new ManualResetEventSlim(false);
            internal ManualResetEventSlim DisconnectCalledSignal { get; } = new ManualResetEventSlim(false);
            internal ManualResetEventSlim ReleaseConnectSignal { get; } = new ManualResetEventSlim(false);
            internal int ObservedDisposeCount => Volatile.Read(ref _disposeCount);

            bool IRos2BridgeSink.IsConnected => false;

            void IRos2BridgeSink.Connect(string host, int port, int timeoutMs)
            {
                ConnectEnteredSignal.Set();
                ReleaseConnectSignal.Wait(TimeSpan.FromSeconds(5));
            }

            void IRos2BridgeSink.Send(Ros2BridgeFrame frame, int timeoutMs)
            {
            }

            void IRos2BridgeSink.Disconnect()
            {
                DisconnectCalledSignal.Set();
            }

            void IDisposable.Dispose()
            {
                ReleaseConnectSignal.Set();
                Interlocked.Increment(ref _disposeCount);
            }
        }

        private sealed class IsConnectedFaultingSink : IRos2BridgeSink
        {
            private readonly string _errorMessage;
            private int _connected;
            private int _disconnectCount;

            internal IsConnectedFaultingSink(string errorMessage)
            {
                _errorMessage = errorMessage;
            }

            internal ManualResetEventSlim ConnectedSignal { get; } = new ManualResetEventSlim(false);
            internal int ObservedDisconnectCount => Volatile.Read(ref _disconnectCount);

            bool IRos2BridgeSink.IsConnected
            {
                get
                {
                    if (Volatile.Read(ref _connected) != 0)
                        throw new InvalidOperationException(_errorMessage);
                    return false;
                }
            }

            void IRos2BridgeSink.Connect(string host, int port, int timeoutMs)
            {
                Interlocked.Exchange(ref _connected, 1);
                ConnectedSignal.Set();
            }

            void IRos2BridgeSink.Send(Ros2BridgeFrame frame, int timeoutMs)
            {
            }

            void IRos2BridgeSink.Disconnect()
            {
                Interlocked.Exchange(ref _connected, 0);
                Interlocked.Increment(ref _disconnectCount);
            }

            void IDisposable.Dispose()
            {
                Interlocked.Exchange(ref _connected, 0);
            }
        }

        private sealed class ConnectFaultingSink : IRos2BridgeSink
        {
            private readonly string _errorMessage;

            internal ConnectFaultingSink(string errorMessage)
            {
                _errorMessage = errorMessage;
            }

            bool IRos2BridgeSink.IsConnected => false;
            void IRos2BridgeSink.Connect(string host, int port, int timeoutMs) => throw new InvalidOperationException(_errorMessage);
            void IRos2BridgeSink.Send(Ros2BridgeFrame frame, int timeoutMs) => throw new InvalidOperationException("Should not send while disconnected.");
            void IRos2BridgeSink.Disconnect() { }
            void IDisposable.Dispose() { }
        }

        private sealed class SendFaultingSink : IRos2BridgeSink
        {
            private readonly string _errorMessage;
            private int _connected;
            private int _disconnectCount;

            internal SendFaultingSink(string errorMessage)
            {
                _errorMessage = errorMessage;
            }

            internal ManualResetEventSlim ConnectedSignal { get; } = new ManualResetEventSlim(false);
            internal int ObservedDisconnectCount => Volatile.Read(ref _disconnectCount);

            bool IRos2BridgeSink.IsConnected => Volatile.Read(ref _connected) != 0;

            void IRos2BridgeSink.Connect(string host, int port, int timeoutMs)
            {
                Interlocked.Exchange(ref _connected, 1);
                ConnectedSignal.Set();
            }

            void IRos2BridgeSink.Send(Ros2BridgeFrame frame, int timeoutMs)
                => throw new InvalidOperationException(_errorMessage);

            void IRos2BridgeSink.Disconnect()
            {
                Interlocked.Exchange(ref _connected, 0);
                Interlocked.Increment(ref _disconnectCount);
            }

            void IDisposable.Dispose()
            {
                Interlocked.Exchange(ref _connected, 0);
            }
        }
    }
}
