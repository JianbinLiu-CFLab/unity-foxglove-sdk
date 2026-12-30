// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: RED-first live-worker coverage for the publish-only U2R2 v2 session.

using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed partial class Ros2BridgeV2LiveRuntimeTests
    {
        [Fact]
        public void QueuedFrameAfterReconnectUsesNewSidecarIdentity()
        {
            using var transport = new ScriptedTransport(
                ScriptMode.ReconnectBeforePublish);
            using var runtime = Runtime(transport);
            runtime.Start(enabled: true, autoConnect: true);
            Assert.Equal(
                Ros2BridgePublisherReadiness.Pending,
                runtime.PreparePublisher(
                    Topic,
                    Schema,
                    Qos,
                    out _));

            Assert.True(
                transport.SecondConnectEntered.Wait(TimeSpan.FromSeconds(3)),
                "the first prepared connection did not enter reconnect");
            try
            {
                Assert.Equal(
                    Ros2BridgePublisherReadiness.Ready,
                    runtime.PreparePublisher(
                        Topic,
                        Schema,
                        Qos,
                        out _));
                Assert.True(
                    runtime.TryEnqueuePrepared(
                        Frame(sequence: 10),
                        out var reason),
                    reason);
            }
            finally
            {
                transport.AllowSecondConnect.Set();
            }

            Assert.True(
                transport.SecondPreparationObserved.Wait(
                    TimeSpan.FromSeconds(3)),
                "the second session did not replay publisher preparation");
            WaitFor(
                () => runtime.GetStatsSnapshot().SentFrames == 1,
                "the queued frame did not publish after reconnect");

            var publishes = transport.V2Requests
                .Where(item => item.Message.Operation == U2R2Operation.Publish)
                .ToArray();
            var publish = Assert.Single(publishes);
            Assert.Equal(2, publish.Connection);
            Assert.Equal("phase186-live-session-2", publish.Message.SessionId);
            Assert.Equal(8UL, publish.Message.ConnectionGeneration);
            Assert.DoesNotContain(
                publishes,
                item => item.Connection == 1);
        }

        [Fact]
        public void PreparationDisconnectAfterWriteLeaseReconnectsWithoutLosingFrame()
        {
            using var transport = new ScriptedTransport(
                ScriptMode.DisconnectDuringLeasedPreparation);
            using var runtime = Runtime(transport);
            runtime.Start(enabled: true, autoConnect: true);
            WaitFor(
                () => runtime.IsConnected,
                "the initial v2 session did not connect");
            WaitForPublisherReady(runtime);

            var worker = RequiredField(
                typeof(Ros2BridgeRuntime),
                "_run").GetValue(runtime);
            Assert.NotNull(worker);
            var workerGate = RequiredField(
                worker.GetType(),
                "_gate").GetValue(worker);
            Assert.NotNull(workerGate);
            var invalidate = worker.GetType().GetMethod(
                "InvalidatePreparationsLocked",
                BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException(
                    "The worker preparation invalidation seam is missing.");

            lock (workerGate)
            {
                Assert.True(
                    runtime.TryEnqueuePrepared(
                        Frame(sequence: 12),
                        out var reason),
                    reason);
                invalidate.Invoke(worker, null);
            }

            WaitFor(
                () => transport.ConnectCount == 2,
                "the leased preparation failure did not return to reconnect");
            Assert.True(
                transport.SecondPreparationObserved.Wait(
                    TimeSpan.FromSeconds(3)),
                "the replacement session did not replay publisher preparation");
            WaitFor(
                () => runtime.GetStatsSnapshot().SentFrames == 1,
                "the leased frame was lost across preparation reconnect");

            var publish = Assert.Single(
                transport.V2Requests,
                request => request.Message.Operation
                           == U2R2Operation.Publish);
            Assert.Equal(2, publish.Connection);
            var stats = runtime.GetStatsSnapshot();
            Assert.Equal(0, stats.DroppedFrames);
            Assert.Equal(0, stats.FailedFrames);
            Assert.Equal(0, stats.FaultedFrames);
        }

        [Fact]
        public void TransientContentionRetriesWithoutLosingAcceptedFrame()
        {
            using var transport = new ScriptedTransport(
                ScriptMode.ReconnectBeforePublish);
            using var runtime = Runtime(transport);
            runtime.Start(enabled: true, autoConnect: true);
            Assert.Equal(
                Ros2BridgePublisherReadiness.Pending,
                runtime.PreparePublisher(
                    Topic,
                    Schema,
                    Qos,
                    out _));
            Assert.True(
                transport.SecondConnectEntered.Wait(TimeSpan.FromSeconds(3)),
                "the first prepared connection did not enter reconnect");

            U2R2ByteLease blocker = null;
            try
            {
                Assert.Equal(
                    Ros2BridgePublisherReadiness.Ready,
                    runtime.PreparePublisher(
                        Topic,
                        Schema,
                        Qos,
                        out _));
                Assert.True(
                    runtime.TryEnqueuePrepared(
                        Frame(sequence: 11),
                        out var reason),
                    reason);
                blocker = ReserveAllRuntimeTransient(runtime);
                transport.AllowSecondConnect.Set();
                Thread.Sleep(150);
                Assert.Equal(
                    0,
                    runtime.GetStatsSnapshot().SentFrames);
            }
            finally
            {
                transport.AllowSecondConnect.Set();
                blocker?.Dispose();
            }

            Assert.True(
                transport.SecondPreparationObserved.Wait(
                    TimeSpan.FromSeconds(3)),
                "the second session did not replay publisher preparation");
            WaitFor(
                () => runtime.GetStatsSnapshot().SentFrames == 1,
                "the accepted frame was lost when transient capacity returned");
            var stats = runtime.GetStatsSnapshot();
            Assert.Equal(0, stats.DroppedFrames);
            Assert.Equal(0, stats.FailedFrames);
            Assert.Equal(0, stats.FaultedFrames);
            Assert.Equal(0, stats.TransientBytes);
            Assert.Equal(0, stats.InFlightBytes);
        }

        private static Ros2BridgeRuntime Runtime(
            ScriptedTransport transport,
            int reconnectIntervalMs = 50)
            => new Ros2BridgeRuntime(
                "127.0.0.1",
                19484,
                queueCapacity: 8,
                reconnectIntervalMs,
                sendTimeoutMs: 500,
                sinkFactory: () => transport);

        private static void WaitForPublisherReady(
            Ros2BridgeRuntime runtime)
        {
            _ = runtime.PreparePublisher(
                Topic,
                Schema,
                Qos,
                out _);
            WaitFor(
                () => runtime.PreparePublisher(
                          Topic,
                          Schema,
                          Qos,
                          out _)
                      == Ros2BridgePublisherReadiness.Ready,
                "the exact publisher contract did not become ready");
        }

        private static Ros2BridgeFrame Frame(ulong sequence)
            => Ros2BridgeFrame.CreateOwned(
                Topic,
                Schema,
                Ros2BridgeFrame.CdrEncoding,
                logTimeNs: sequence,
                sequence,
                payload: new byte[] { 0x00, 0x01, 0x00, 0x00 },
                Qos);

        private static Ros2BridgeFrame ClockFrame(string topic, ulong sequence, Ros2BridgeClockClaim claim = null)
            => Ros2BridgeFrame.CreateOwned(topic, "rosgraph_msgs/msg/Clock", Ros2BridgeFrame.CdrEncoding,
                logTimeNs: sequence, sequence, payload: new byte[] { 0x00, 0x01, 0x00, 0x00 }, Qos, claim);

        private static U2R2ByteLease ReserveAllRuntimeTransient(
            Ros2BridgeRuntime runtime)
        {
            var worker = RequiredField(
                typeof(Ros2BridgeRuntime),
                "_run").GetValue(runtime);
            Assert.NotNull(worker);
            var outbound = RequiredField(
                worker.GetType(),
                "_outbound").GetValue(worker);
            Assert.NotNull(outbound);
            var authority = RequiredField(
                outbound.GetType(),
                "_inner").GetValue(outbound)
                as U2R2BoundedOutboundScheduler;
            Assert.NotNull(authority);
            Assert.True(
                authority.TryReserveTransient(
                    U2R2ProtocolLimits.Default.MaxTransientBytes,
                    out var lease),
                "the test could not occupy the real runtime transient budget");
            return lease;
        }

        private static FieldInfo RequiredField(Type type, string name)
            => type.GetField(
                   name,
                   BindingFlags.Instance | BindingFlags.NonPublic)
               ?? throw new InvalidOperationException(
                   "Required live-runtime field is missing: "
                   + type.FullName
                   + "."
                   + name);

        private static void WaitFor(
            Func<bool> condition,
            string message,
            int timeoutMs = 3000)
            => Assert.True(
                SpinWait.SpinUntil(
                    condition,
                    TimeSpan.FromMilliseconds(timeoutMs)),
                message);
    }
}
