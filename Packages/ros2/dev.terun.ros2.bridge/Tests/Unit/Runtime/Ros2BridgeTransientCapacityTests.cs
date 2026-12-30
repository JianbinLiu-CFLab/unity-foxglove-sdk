// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Real-stream checks for heartbeat progress while publish capacity waits.

using System;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class Ros2BridgeTransientCapacitySerialCollection
    {
        public const string Name = "ROS 2 Bridge transient capacity serial";
    }

    [Collection(Ros2BridgeTransientCapacitySerialCollection.Name)]
    public sealed class Ros2BridgeTransientCapacityTests
    {
        [Fact]
        public void TransientCapacityWaitDoesNotStarveHeartbeat()
        {
            using var initialHeartbeatSeen = new ManualResetEventSlim(false);
            using var capacityWait = new ManualResetEventSlim(false);
            using var heartbeatSentDuringWait = new ManualResetEventSlim(false);
            Exception exchangeFailure = null;
            using var peer = Ros2BridgeConnectionTests.LoopbackPeer.Start(stream =>
            {
                var hello = Ros2BridgeConnectionTests.Parse(
                    Ros2BridgeConnectionTests.ReadWireFrame(stream));
                Ros2BridgeConnectionTests.WriteFrame(
                    stream,
                    Ros2BridgeConnectionTests.HelloAck(
                        hello.RequestId,
                        includeSubscribe: true));

                var heartbeatsDuringWait = 0;
                while (true)
                {
                    var request = Ros2BridgeConnectionTests.Parse(
                        Ros2BridgeConnectionTests.ReadWireFrame(stream));
                    if (request.Operation == U2R2Operation.HealthPing)
                    {
                        var waiting = capacityWait.IsSet;
                        Ros2BridgeConnectionTests.WriteFrame(
                            stream,
                            Ros2BridgeConnectionTests.Response(
                                "health_pong",
                                request.RequestId,
                                request.SessionId,
                                request.ConnectionGeneration));
                        initialHeartbeatSeen.Set();
                        // The first heartbeat can be older than the wait. The bridge sends the next one only
                        // after this answer, so the second one was sent during the wait.
                        if (waiting && ++heartbeatsDuringWait == 2)
                            heartbeatSentDuringWait.Set();
                        continue;
                    }

                    Assert.Equal(U2R2Operation.PreparePublisher, request.Operation);
                    Ros2BridgeConnectionTests.WriteFrame(
                        stream,
                        Ros2BridgeConnectionTests.Response(
                            "publisher_ready",
                            request.RequestId,
                            request.SessionId,
                            request.ConnectionGeneration));
                    break;
                }
            });

            var limits = U2R2ProtocolLimits.Default.With(
                ("readTimeoutMs", 1000UL));
            var outbound = new U2R2BoundedOutboundScheduler(limits);
            Assert.True(
                outbound.TryReserveTransient(
                    limits.MaxTransientBytes,
                    out var capacityBlocker));
            U2R2ByteLease acceptedTransient = null;
            var heartbeatContinued = false;
            using var transport = new Ros2BridgeTcpClient();
            transport.Connect("127.0.0.1", peer.Port, 5000);
            using var connection = new Ros2BridgeConnection(
                (IRos2BridgeSessionTransport)transport,
                limits,
                requiresSubscription: true,
                writerCapacity: 4,
                pendingCapacity: 4,
                timeoutMs: 5000);
            connection.Start();
            Assert.True(initialHeartbeatSeen.Wait(TimeSpan.FromSeconds(5)));

            var exchange = new Thread(() =>
            {
                try
                {
                    connection.Exchange(
                        (requestId, active) =>
                        {
                            if (!outbound.TryReserveTransient(
                                    1,
                                    out acceptedTransient))
                            {
                                return null;
                            }
                            return Ros2BridgeV2SessionCodec
                                .CreatePublisherPreparation(
                                    active,
                                    requestId,
                                    "/phase187/transient_capacity",
                                    "phase187_msgs/msg/TransientCapacity",
                                    TerunResolvedQos.Default);
                        },
                        timeoutMs: 5000,
                        waitForRequestCapacity: () =>
                        {
                            capacityWait.Set();
                            try
                            {
                                heartbeatContinued = heartbeatSentDuringWait.Wait(TimeSpan.FromSeconds(5));
                            }
                            finally
                            {
                                capacityBlocker.Dispose();
                            }
                        });
                }
                catch (Exception exception)
                {
                    exchangeFailure = exception;
                }
            });
            exchange.Start();

            Assert.True(exchange.Join(TimeSpan.FromSeconds(15)));
            Assert.True(capacityWait.IsSet, "the transient budget should be occupied");
            Assert.True(
                heartbeatContinued,
                "A request that waits for transient capacity must not stop the heartbeat.");
            peer.AssertCompleted();
            Assert.Null(exchangeFailure);
            acceptedTransient?.Dispose();
        }
    }
}
