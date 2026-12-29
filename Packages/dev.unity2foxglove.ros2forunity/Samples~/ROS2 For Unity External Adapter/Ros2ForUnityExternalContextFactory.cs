// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Sample
// Purpose: Creates the external ROS2 For Unity facade context for imported samples.

using UnityEngine;

public static class Ros2ForUnityExternalContextFactory
{
    public static Ros2ForUnityExternalContext Create(GameObject host)
    {
        return new Ros2ForUnityExternalContext(host);
    }
}
