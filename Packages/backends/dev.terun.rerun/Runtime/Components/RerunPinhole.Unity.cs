// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components
// Purpose: Integrates managed Rerun logging with Unity runtime components.

using UnityEngine;

namespace Unity.RerunSDK.Encoding
{
    /// <summary>
    /// Carries Rerun Pinhole data across Unity2Rerun runtime boundaries.
    /// </summary>
    public readonly partial struct RerunPinhole
    {
        /// <summary>
        /// Builds a first-pass pinhole model from Unity's vertical FOV.
        /// The camera space has the axes of the recorded world and pose
        /// (right, up, back). This approximation assumes fx == fy,
        /// so non-square images are suitable for visualization but not camera
        /// calibration.
        /// </summary>
        public static RerunPinhole FromUnityCamera(
            Camera camera,
            int width,
            int height,
            float imagePlaneDistance = 0.1f,
            uint colorRgba = 0x33AAFFFF,
            float lineWidth = 0.003f)
        {
            var fov = camera != null ? camera.fieldOfView : 60f;
            return FromVerticalFov(width, height, fov, imagePlaneDistance, colorRgba, lineWidth);
        }
    }
}
