// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components
// Purpose: Integrates managed Rerun logging with Unity runtime components.

using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// Unity-to-Rerun coordinate converter.
    /// Left-hand Y-up (Unity) -> RIGHT_HAND_Y_UP (Rerun): position (x, y, -z).
    public static class RerunCoordinateConverter
    {
        /// Convert Unity left-hand Y-up position to Rerun RIGHT_HAND_Y_UP.
        public static Vector3 ToRerunPosition(Vector3 unityPosition)
        {
            return new Vector3(unityPosition.x, unityPosition.y, -unityPosition.z);
        }

        /// Convert Unity rotation to Rerun RIGHT_HAND_Y_UP under reflection S = diag(1, 1, -1),
        /// yielding normalized (-x, -y, z, w).
        public static Quaternion ToRerunRotation(Quaternion unityRotation)
            => Quaternion.Normalize(new Quaternion(-unityRotation.x, -unityRotation.y, unityRotation.z, unityRotation.w));

        /// <summary>Reads the position with this number from a list of Rerun positions.</summary>
        internal static Vector3 ToUnityPosition(float[] positions, int index)
            => new Vector3(positions[3 * index], positions[3 * index + 1], -positions[3 * index + 2]);

        /// <summary>Reads the rotation with this number from a list of Rerun rotations.</summary>
        internal static Quaternion ToUnityRotation(float[] rotations, int index)
            => Quaternion.Normalize(new Quaternion(
                -rotations[4 * index], -rotations[4 * index + 1], rotations[4 * index + 2], rotations[4 * index + 3]));
    }
}
