// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Schemas/Ros2Msg/Generated
// Purpose: Publish Unity game time on /clock through the ROS 2 sidecar.

#if UNITY_5_3_OR_NEWER
using System;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using UnityEngine;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>
    /// Publishes the time of the FoxgloveManager on <c>/clock</c> through the ROS2 Bridge sidecar.
    /// Add it by hand: <c>/clock</c> affects every node with <c>use_sim_time</c> in the ROS domain.
    /// </summary>
    [AddComponentMenu("Foxglove/ROS2 Bridge/Clock Publisher")]
    [DefaultExecutionOrder(-490)]
    [DisallowMultipleComponent]
    public sealed class Ros2BridgeClockPublisher : GameTimeClockPublisher
    {
        private const string PublisherId = Ros2BridgeTransportProvider.ProviderId + ".clock";
        private const int ClockCdrBytes = 12;

        private ulong _sequence;

        protected override string TransportName => "ROS2 Bridge";

        protected override int CountManagers(out FoxgloveManager manager)
        {
            var provider = Ros2BridgeTransportProvider.Current;
            manager = provider == null ? null : provider.Manager;
            return manager == null ? 0 : 1;
        }

        protected override bool CanPublish(FoxgloveManager manager)
            => TryGetSession(manager, out _)
                && manager.TryGetComponent<Ros2BridgeTransportProvider>(out var provider)
                && provider.GetStatsSnapshot().Connected;

        protected override bool TryPublish(FoxgloveManager manager, ulong unixNanoseconds)
        {
            if (!TryGetSession(manager, out var session))
                return false;

            var clock = new Ros2CdrWriter(ClockCdrBytes);
            Ros2CdrGeometryWriter.WriteTime(clock, unixNanoseconds);
            var route = new FoxRunTransportPublishRoute(
                PublisherId,
                ClockTopic,
                Ros2BridgeFrame.ClockSchemaName,
                clock.ToArray(),
                unixNanoseconds,
                ++_sequence,
                FoxRunDeliveryPolicy.ProviderDefault,
                Ros2BridgeMcapCodecs.MessageEncoding);
            var result = session.Publish(in route);
            switch (result.State)
            {
                case FoxRunTransportRouteResultState.Accepted:
                    return true;
                case FoxRunTransportRouteResultState.Unavailable:
                    // Large messages can fill the queue for a moment.
                    return false;
                default:
                    throw new InvalidOperationException(result.Reason);
            }
        }

        private static bool TryGetSession(FoxgloveManager manager, out IFoxRunTransportSession session)
        {
            session = null;
            return manager.ActiveFoxRunTransportSession?.TryGetPublishTransport(
                new FoxRunTransportId(Ros2BridgeTransportProvider.ProviderId),
                out session) == true;
        }
    }
}
#endif
