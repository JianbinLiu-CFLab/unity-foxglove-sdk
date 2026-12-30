// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: RED-first real-stream checks for the bounded duplex connection.

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    /// <remarks>Partial files: Ros2BridgeConnectionTests.ProtocolFailure.cs, Ros2BridgeConnectionTests.InboundRead.cs, Ros2BridgeConnectionTests.WireHelpers.cs, Ros2BridgeConnectionTests.Fixtures.cs</remarks>
    public sealed partial class Ros2BridgeConnectionTests
    {
        [Fact]
        public void ConnectedSocketIsNotSubscribeDecodeReadiness()
        {
            var stats = new Ros2BridgeStatsSnapshot(
                enabled: true,
                connected: true,
                connecting: false,
                queuedFrames: 0,
                sentFrames: 0,
                droppedFrames: 0,
                failedFrames: 0,
                lastError: string.Empty,
                lastConnectedUnixMs: 186,
                lastDisconnectedUnixMs: 0);

            var status = Ros2BridgeTransportStatusMapper.Create(
                generation: 186,
                TerunTransportCapabilities.Publish
                | TerunTransportCapabilities.Subscribe,
                Ros2BridgeRuntimeLifecycleState.Ready,
                stats,
                hasInboundPipeline: true,
                Ros2BridgePublisherObservationSnapshot.Empty,
                new Ros2BridgeSubscriptionObservationSnapshot(
                    observedContracts: 1,
                    activeContracts: 0,
                    pendingContracts: 1,
                    unavailableContracts: 0,
                    rejectedContracts: 0,
                    faultedContracts: 0,
                    lastReason: "awaiting decoded binding"));

            Assert.Equal(TerunTransportObservedState.Ready, status.Publish.State);
            Assert.Equal(TerunTransportObservedState.Starting, status.Subscribe.State);
            Assert.Equal(TerunTransportObservedState.Degraded, status.State);
            Assert.False(status.Subscribe.IsReady);
            Assert.Contains(
                status.Diagnostics,
                diagnostic => diagnostic.Code == "ROS2BRIDGE005");
        }

        [Fact]
        public void InboundDeliveryFailuresDegradeAnOtherwiseReadySubscription()
        {
            var stats = new Ros2BridgeStatsSnapshot(
                enabled: true,
                connected: true,
                connecting: false,
                queuedFrames: 0,
                sentFrames: 0,
                droppedFrames: 0,
                failedFrames: 0,
                lastError: string.Empty,
                lastConnectedUnixMs: 186,
                lastDisconnectedUnixMs: 0);
            var inbound = new Ros2BridgeInboundStatsSnapshot(
                received: 3,
                accepted: 3,
                replaced: 0,
                dropped: 0,
                applied: 0,
                rejectedAfterStop: 0,
                sequenceGaps: 0,
                staleSequences: 0,
                oversize: 0,
                decodeFailures: 3,
                disposalFailures: 0,
                queuedFrames: 0,
                queuedBytes: 0,
                transientBytes: 0,
                inFlightBytes: 0,
                lastDiagnostic: "CDR shape mismatch",
                resolutionRejections: 0,
                hasSessionDeliveryFailure: true);
            var subscription = new Ros2BridgeSubscriptionObservationSnapshot(
                observedContracts: 1,
                activeContracts: 1,
                pendingContracts: 0,
                unavailableContracts: 0,
                rejectedContracts: 0,
                faultedContracts: 0,
                lastReason: string.Empty);
            var status = Ros2BridgeTransportStatusMapper.Create(
                186UL,
                TerunTransportCapabilities.Subscribe,
                Ros2BridgeRuntimeLifecycleState.Ready,
                stats,
                true,
                Ros2BridgePublisherObservationSnapshot.Empty,
                subscription,
                inbound);

            Assert.Equal(
                TerunTransportObservedState.Degraded,
                status.Subscribe.State);
            var diagnostic = Assert.Single(status.Diagnostics);
            Assert.Equal("ROS2BRIDGE008", diagnostic.Code);
            Assert.Contains("CDR shape mismatch", diagnostic.Message);

            var replacementOnly = new Ros2BridgeInboundStatsSnapshot(
                received: 3,
                accepted: 3,
                replaced: 2,
                dropped: 0,
                applied: 1,
                rejectedAfterStop: 0,
                sequenceGaps: 0,
                staleSequences: 0,
                oversize: 0,
                decodeFailures: 0,
                disposalFailures: 0,
                queuedFrames: 0,
                queuedBytes: 0,
                transientBytes: 0,
                inFlightBytes: 0,
                lastDiagnostic: "latest-only coalescing",
                resolutionRejections: 0,
                hasSessionDeliveryFailure: false);
            var replacementStatus = Ros2BridgeTransportStatusMapper.Create(
                186UL,
                TerunTransportCapabilities.Subscribe,
                Ros2BridgeRuntimeLifecycleState.Ready,
                stats,
                true,
                Ros2BridgePublisherObservationSnapshot.Empty,
                subscription,
                replacementOnly);

            Assert.Equal(
                TerunTransportObservedState.Ready,
                replacementStatus.Subscribe.State);
            Assert.Empty(replacementStatus.Diagnostics);

            var recoveredSession = new Ros2BridgeInboundStatsSnapshot(
                received: 8,
                accepted: 5,
                replaced: 0,
                dropped: 1,
                applied: 4,
                rejectedAfterStop: 0,
                sequenceGaps: 2,
                staleSequences: 0,
                oversize: 0,
                decodeFailures: 1,
                disposalFailures: 0,
                queuedFrames: 0,
                queuedBytes: 0,
                transientBytes: 0,
                inFlightBytes: 0,
                lastDiagnostic: string.Empty,
                resolutionRejections: 0,
                hasSessionDeliveryFailure: false);
            var recoveredStatus = Ros2BridgeTransportStatusMapper.Create(
                186UL,
                TerunTransportCapabilities.Subscribe,
                Ros2BridgeRuntimeLifecycleState.Ready,
                stats,
                true,
                Ros2BridgePublisherObservationSnapshot.Empty,
                subscription,
                recoveredSession);

            Assert.Equal(
                TerunTransportObservedState.Ready,
                recoveredStatus.Subscribe.State);
            Assert.Empty(recoveredStatus.Diagnostics);
        }

        [Fact]
        public void ObservedDisconnectMapsToBoundedStableReconnectingStatus()
        {
            var stats = new Ros2BridgeStatsSnapshot(
                enabled: true,
                connected: false,
                connecting: false,
                queuedFrames: 0,
                sentFrames: 0,
                droppedFrames: 0,
                failedFrames: 1,
                lastError: new string('x', 700),
                lastConnectedUnixMs: 185,
                lastDisconnectedUnixMs: 186);

            var status = Ros2BridgeTransportStatusMapper.Create(
                generation: 187,
                TerunTransportCapabilities.Publish,
                Ros2BridgeRuntimeLifecycleState.Ready,
                stats,
                hasInboundPipeline: false,
                Ros2BridgePublisherObservationSnapshot.Empty,
                Ros2BridgeSubscriptionObservationSnapshot.Empty);

            Assert.Equal(
                TerunTransportObservedState.Reconnecting,
                status.Publish.State);
            Assert.Equal(
                TerunTransportObservedState.Reconnecting,
                status.State);
            var diagnostic = Assert.Single(status.Diagnostics);
            Assert.Equal("ROS2BRIDGE002", diagnostic.Code);
            Assert.Equal(
                TerunTransportDiagnostic.MaximumMessageChars,
                diagnostic.Message.Length);
        }

        [Fact]
        public void TerminalOutboundSchedulerCannotMapPublishReady()
        {
            var stats = new Ros2BridgeStatsSnapshot(
                enabled: true,
                connected: true,
                connecting: false,
                queuedFrames: 0,
                sentFrames: 0,
                droppedFrames: 1,
                failedFrames: 1,
                lastError: string.Empty,
                lastConnectedUnixMs: 187,
                lastDisconnectedUnixMs: 0);

            var status = Ros2BridgeTransportStatusMapper.Create(
                generation: 187,
                TerunTransportCapabilities.Publish,
                Ros2BridgeRuntimeLifecycleState.Ready,
                stats,
                hasInboundPipeline: false,
                new Ros2BridgePublisherObservationSnapshot(
                    observedContracts: 2,
                    readyContracts: 2,
                    pendingContracts: 0,
                    rejectedContracts: 0,
                    schedulerTerminal: true,
                    lastReason:
                        "ROS2 Bridge outbound scheduler faulted: encoder invariant"),
                Ros2BridgeSubscriptionObservationSnapshot.Empty);

            Assert.Equal(
                TerunTransportObservedState.Failed,
                status.Publish.State);
            Assert.False(status.Publish.IsReady);
            Assert.Equal(0, status.Publish.ReadyContractCount);
            Assert.Equal(2, status.Publish.FailedContractCount);
            var diagnostic = Assert.Single(status.Diagnostics);
            Assert.Equal("ROS2BRIDGE007", diagnostic.Code);
            Assert.Contains(
                "encoder invariant",
                diagnostic.Message,
                StringComparison.Ordinal);
        }

        [Fact]
        public void CleanupAttemptsEveryActionAndPreservesFirstFailure()
        {
            var order = new System.Collections.Generic.List<int>();
            var first = new InvalidOperationException("first");
            var second = new InvalidDataException("second");

            var actual = Ros2BridgeCleanup.RunAll(
                count: 3,
                index =>
                {
                    order.Add(index);
                    if (index == 2)
                        throw first;
                    if (index == 0)
                        throw second;
                },
                reverse: true);

            Assert.Same(first, actual);
            Assert.Equal(new[] { 2, 1, 0 }, order);
        }

        [Fact]
        public void DedicatedReaderAndWriterCompleteFragmentedHandshakeAndRequest()
        {
            using var releasePeer = new ManualResetEventSlim(false);
            using var peer = LoopbackPeer.Start(stream =>
            {
                var hello = Parse(ReadWireFrame(stream));
                WriteFragmented(
                    stream,
                    HelloAck(
                        hello.RequestId,
                        includeSubscribe: true),
                    fragmentBytes: 3);

                var prepare = Parse(ReadWireFrame(stream));
                Assert.Equal(
                    U2R2Operation.PreparePublisher,
                    prepare.Operation);
                WriteFragmented(
                    stream,
                    Response(
                        "publisher_ready",
                        prepare.RequestId,
                        prepare.SessionId,
                        prepare.ConnectionGeneration),
                    fragmentBytes: 5);
                Assert.True(
                    releasePeer.Wait(TimeSpan.FromSeconds(3)));
            });

            using var transport = new Ros2BridgeTcpClient();
            transport.Connect(
                "127.0.0.1",
                peer.Port,
                timeoutMs: 5000);
            using var connection = new Ros2BridgeConnection(
                (IRos2BridgeSessionTransport)transport,
                U2R2ProtocolLimits.Default,
                requiresSubscription: true,
                writerCapacity: 4,
                pendingCapacity: 4,
                timeoutMs: 1000);

            var snapshot = connection.Start();
            var response = connection.Exchange(
                (requestId, active) =>
                    Ros2BridgeV2SessionCodec.CreatePublisherPreparation(
                        active,
                        requestId,
                        "/phase186/connection",
                        "phase186_msgs/msg/Connection",
                        TerunResolvedQos.Default),
                timeoutMs: 1000);

            Assert.Equal(
                Ros2BridgeSessionLifecycleState.Ready,
                connection.LifecycleState);
            Assert.Equal("phase186-session", snapshot.SessionId);
            Assert.Equal(19UL, snapshot.ConnectionGeneration);
            Assert.True(
                snapshot.HasCapability(U2R2Capability.Subscribe));
            Assert.Equal(
                U2R2Operation.PublisherReady,
                response.Operation);
            Assert.NotEqual(0, connection.ReaderManagedThreadId);
            Assert.NotEqual(0, connection.WriterManagedThreadId);
            Assert.NotEqual(
                connection.ReaderManagedThreadId,
                connection.WriterManagedThreadId);
            releasePeer.Set();
            peer.AssertCompleted();
        }

    }
}
