// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Public compile-time seam implemented by generated Terun partial types.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Generated-code-facing source of statically typed native ROS2 subscriptions.
    /// Backend discovery and lifecycle implementation remain internal to the
    /// optional Native package.
    /// </summary>
    public interface ITerunRos2SubscriptionSource
    {
        int TerunRos2SubscriptionCount { get; }

        void TerunRos2RegisterSubscriptions(ITerunRos2SubscriptionRegistrar registrar);
    }
}
#endif
