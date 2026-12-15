// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Mapping
// Purpose: Converts Unity poses to the right-handed Y-up frame exactly once.

using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun
{
    internal static class RerunFrameTransformConverter
    {
        internal static Pose FromUnity(Vector3 position, Quaternion rotation)
            => new Pose(
                new Vector3(position.x, position.y, -position.z),
                new Quaternion(-rotation.x, -rotation.y, rotation.z, rotation.w));

        internal static bool IsValid(Pose pose)
        {
            var p = pose.position;
            var q = pose.rotation;
            var norm = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return IsFinite(p.x) && IsFinite(p.y) && IsFinite(p.z)
                   && norm > 0.999f && norm < 1.001f;
        }

        private static bool IsFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
