// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: ManualAcceptance
// Purpose: Creates the Phase109 local ROS2 For Unity facade context for manual smoke tests.

using UnityEngine;

public static class Ros2ForUnityLocalFacadeContextFactory
{
    public static Ros2ForUnityLocalFacadeContext Create(GameObject host)
    {
        return new Ros2ForUnityLocalFacadeContext(host);
    }
}
