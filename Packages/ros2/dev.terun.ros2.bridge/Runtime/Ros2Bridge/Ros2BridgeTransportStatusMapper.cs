// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Extracted from Ros2BridgeStatsSnapshot.cs (Ros2BridgeTransportStatusMapper).

using System;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>
    /// Pure mapping from observed Bridge runtime state to the neutral Manager
    /// status contract. Configuration values never manufacture readiness.
    /// </summary>
    internal static class Ros2BridgeTransportStatusMapper
    {
        private static readonly TerunTransportId ProviderId =
            new TerunTransportId("unity2foxglove.ros2bridge");

        internal static TerunTransportStatusSnapshot Create(
            ulong generation,
            TerunTransportCapabilities selectedDirections,
            Ros2BridgeRuntimeLifecycleState lifecycle,
            Ros2BridgeStatsSnapshot stats,
            bool hasInboundPipeline,
            Ros2BridgePublisherObservationSnapshot publisher,
            Ros2BridgeSubscriptionObservationSnapshot subscription)
            => Create(
                generation,
                selectedDirections,
                lifecycle,
                stats,
                hasInboundPipeline,
                publisher,
                subscription,
                inbound: null);

        internal static TerunTransportStatusSnapshot Create(
            ulong generation,
            TerunTransportCapabilities selectedDirections,
            Ros2BridgeRuntimeLifecycleState lifecycle,
            Ros2BridgeStatsSnapshot stats,
            bool hasInboundPipeline,
            Ros2BridgePublisherObservationSnapshot publisher,
            Ros2BridgeSubscriptionObservationSnapshot subscription,
            Ros2BridgeInboundStatsSnapshot inbound)
        {
            var known = TerunTransportCapabilities.Publish
                        | TerunTransportCapabilities.Subscribe;
            if (selectedDirections == 0
                || (selectedDirections & ~known) != 0)
                throw new ArgumentOutOfRangeException(nameof(selectedDirections));

            var publishSelected =
                (selectedDirections
                 & TerunTransportCapabilities.Publish) != 0;
            var subscribeSelected =
                (selectedDirections
                 & TerunTransportCapabilities.Subscribe) != 0;
            var publish = publishSelected
                ? PublishStatus(lifecycle, stats, publisher)
                : TerunTransportDirectionStatus.Unselected(
                    TerunTransportDirection.Publish);
            var subscribe = subscribeSelected
                ? SubscribeStatus(
                    lifecycle,
                    stats,
                    hasInboundPipeline,
                    subscription,
                    inbound)
                : TerunTransportDirectionStatus.Unselected(
                    TerunTransportDirection.Subscribe);
            return new TerunTransportStatusSnapshot(
                ProviderId,
                generation,
                publish,
                subscribe);
        }

        private static TerunTransportDirectionStatus PublishStatus(
            Ros2BridgeRuntimeLifecycleState lifecycle,
            Ros2BridgeStatsSnapshot stats,
            Ros2BridgePublisherObservationSnapshot observation)
        {
            if (observation.SchedulerTerminal
                && stats.Enabled
                && lifecycle != Ros2BridgeRuntimeLifecycleState.Stopped
                && lifecycle != Ros2BridgeRuntimeLifecycleState.Stopping)
            {
                return Direction(
                    TerunTransportDirection.Publish,
                    TerunTransportObservedState.Failed,
                    observation.ObservedContracts,
                    ready: 0,
                    failed: observation.ObservedContracts,
                    "ROS2BRIDGE007",
                    Reason(
                        observation.LastReason,
                        "The ROS2 Bridge outbound scheduler is terminal."));
            }
            if (!stats.Connected)
            {
                return Disconnected(
                    TerunTransportDirection.Publish,
                    lifecycle,
                    stats,
                    observation.ObservedContracts,
                    observation.ReadyContracts,
                    observation.RejectedContracts);
            }

            if (observation.RejectedContracts != 0)
            {
                return Direction(
                    TerunTransportDirection.Publish,
                    observation.ReadyContracts == 0
                        ? TerunTransportObservedState.Failed
                        : TerunTransportObservedState.Degraded,
                    observation.ObservedContracts,
                    observation.ReadyContracts,
                    observation.RejectedContracts,
                    "ROS2BRIDGE004",
                    Reason(
                        observation.LastReason,
                        "One or more Bridge publisher contracts were rejected."));
            }
            if (observation.PendingContracts != 0)
            {
                return Direction(
                    TerunTransportDirection.Publish,
                    observation.ReadyContracts == 0
                        ? TerunTransportObservedState.Starting
                        : TerunTransportObservedState.Degraded,
                    observation.ObservedContracts,
                    observation.ReadyContracts,
                    0,
                    "ROS2BRIDGE003",
                    Reason(
                        observation.LastReason,
                        "Bridge publisher preparation is pending."));
            }
            return Direction(
                TerunTransportDirection.Publish,
                TerunTransportObservedState.Ready,
                observation.ObservedContracts,
                observation.ReadyContracts,
                0);
        }

        private static TerunTransportDirectionStatus SubscribeStatus(
            Ros2BridgeRuntimeLifecycleState lifecycle,
            Ros2BridgeStatsSnapshot stats,
            bool hasInboundPipeline,
            Ros2BridgeSubscriptionObservationSnapshot observation,
            Ros2BridgeInboundStatsSnapshot inbound)
        {
            var failed = checked(
                observation.UnavailableContracts
                + observation.RejectedContracts
                + observation.FaultedContracts);
            if (!stats.Connected)
            {
                return Disconnected(
                    TerunTransportDirection.Subscribe,
                    lifecycle,
                    stats,
                    observation.ObservedContracts,
                    observation.ActiveContracts,
                    failed);
            }
            if (!hasInboundPipeline)
            {
                return Direction(
                    TerunTransportDirection.Subscribe,
                    TerunTransportObservedState.Failed,
                    observation.ObservedContracts,
                    observation.ActiveContracts,
                    failed,
                    "ROS2BRIDGE006",
                    "The connected Bridge session has no inbound decode pipeline.");
            }
            if (failed != 0)
            {
                return Direction(
                    TerunTransportDirection.Subscribe,
                    observation.ActiveContracts == 0
                        ? TerunTransportObservedState.Failed
                        : TerunTransportObservedState.Degraded,
                    observation.ObservedContracts,
                    observation.ActiveContracts,
                    failed,
                    "ROS2BRIDGE006",
                    Reason(
                        observation.LastReason,
                        "One or more Bridge subscription contracts failed."));
            }
            if (observation.ActiveContracts != 0
                && HasInboundDeliveryFailure(inbound))
            {
                return Direction(
                    TerunTransportDirection.Subscribe,
                    TerunTransportObservedState.Degraded,
                    observation.ObservedContracts,
                    observation.ActiveContracts,
                    failed,
                    "ROS2BRIDGE008",
                    Reason(
                        inbound.LastDiagnostic,
                        "One or more inbound Bridge frames were rejected or failed decoding."));
            }
            if (observation.ObservedContracts == 0
                || observation.PendingContracts != 0)
            {
                return Direction(
                    TerunTransportDirection.Subscribe,
                    observation.ActiveContracts == 0
                        ? TerunTransportObservedState.Starting
                        : TerunTransportObservedState.Degraded,
                    observation.ObservedContracts,
                    observation.ActiveContracts,
                    0,
                    "ROS2BRIDGE005",
                    Reason(
                        observation.LastReason,
                        "Bridge subscription decode bindings are not ready."));
            }
            return Direction(
                TerunTransportDirection.Subscribe,
                TerunTransportObservedState.Ready,
                observation.ObservedContracts,
                observation.ActiveContracts,
                0);
        }

        private static bool HasInboundDeliveryFailure(
            Ros2BridgeInboundStatsSnapshot inbound)
            => inbound?.HasSessionDeliveryFailure == true;

        private static TerunTransportDirectionStatus Disconnected(
            TerunTransportDirection direction,
            Ros2BridgeRuntimeLifecycleState lifecycle,
            Ros2BridgeStatsSnapshot stats,
            int observed,
            int ready,
            int failed)
        {
            if (!stats.Enabled
                || lifecycle == Ros2BridgeRuntimeLifecycleState.Stopped
                || lifecycle == Ros2BridgeRuntimeLifecycleState.Stopping)
            {
                return Direction(
                    direction,
                    TerunTransportObservedState.Stopped,
                    observed,
                    ready,
                    failed);
            }

            var reconnecting = stats.LastConnectedUnixMs != 0
                               || !string.IsNullOrWhiteSpace(stats.LastError);
            return Direction(
                direction,
                reconnecting
                    ? TerunTransportObservedState.Reconnecting
                    : TerunTransportObservedState.Starting,
                observed,
                ready,
                failed,
                reconnecting ? "ROS2BRIDGE002" : "ROS2BRIDGE001",
                reconnecting
                    ? Reason(
                        stats.LastError,
                        "ROS2 Bridge is reconnecting.")
                    : "ROS2 Bridge is starting.");
        }

        private static TerunTransportDirectionStatus Direction(
            TerunTransportDirection direction,
            TerunTransportObservedState state,
            int observed,
            int ready,
            int failed,
            string code = null,
            string message = null)
            => new TerunTransportDirectionStatus(
                direction,
                selected: true,
                state,
                observed,
                ready,
                failed,
                string.IsNullOrEmpty(code)
                    ? (TerunTransportDiagnostic?)null
                    : new TerunTransportDiagnostic(code, message));

        private static string Reason(string observed, string fallback)
            => string.IsNullOrWhiteSpace(observed)
                ? fallback
                : observed;
    }
}
