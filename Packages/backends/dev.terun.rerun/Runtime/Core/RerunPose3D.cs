// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Represents a Unity-space rigid pose without depending on UnityEngine types.

#nullable enable

using System;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Unity-space rigid pose stored inside <see cref="RerunPoseCache"/> without depending on UnityEngine types.
    /// </summary>
    internal readonly struct RerunPose3D : IEquatable<RerunPose3D>
    {
        internal static readonly RerunPose3D Identity = new RerunPose3D(0f, 0f, 0f, 0f, 0f, 0f, 1f);

        internal RerunPose3D(float px, float py, float pz, float rx, float ry, float rz, float rw)
        {
            Px = px;
            Py = py;
            Pz = pz;
            Rx = rx;
            Ry = ry;
            Rz = rz;
            Rw = rw;
        }

        internal float Px { get; }
        internal float Py { get; }
        internal float Pz { get; }
        internal float Rx { get; }
        internal float Ry { get; }
        internal float Rz { get; }
        internal float Rw { get; }

        /// <summary>Applies <paramref name="parent"/> to this pose, matching Unity's Pose.GetTransformedBy.</summary>
        internal RerunPose3D TransformedBy(RerunPose3D parent)
        {
            var x2 = parent.Rx * 2f;
            var y2 = parent.Ry * 2f;
            var z2 = parent.Rz * 2f;
            var xx = parent.Rx * x2;
            var yy = parent.Ry * y2;
            var zz = parent.Rz * z2;
            var xy = parent.Rx * y2;
            var xz = parent.Rx * z2;
            var yz = parent.Ry * z2;
            var wx = parent.Rw * x2;
            var wy = parent.Rw * y2;
            var wz = parent.Rw * z2;

            var tx = (1f - (yy + zz)) * Px + (xy - wz) * Py + (xz + wy) * Pz;
            var ty = (xy + wz) * Px + (1f - (xx + zz)) * Py + (yz - wx) * Pz;
            var tz = (xz - wy) * Px + (yz + wx) * Py + (1f - (xx + yy)) * Pz;

            var qx = parent.Rw * Rx + parent.Rx * Rw + parent.Ry * Rz - parent.Rz * Ry;
            var qy = parent.Rw * Ry - parent.Rx * Rz + parent.Ry * Rw + parent.Rz * Rx;
            var qz = parent.Rw * Rz + parent.Rx * Ry - parent.Ry * Rx + parent.Rz * Rw;
            var qw = parent.Rw * Rw - parent.Rx * Rx - parent.Ry * Ry - parent.Rz * Rz;

            return new RerunPose3D(parent.Px + tx, parent.Py + ty, parent.Pz + tz, qx, qy, qz, qw);
        }

        /// <summary>Compares two poses with Unity-equivalent position and quaternion tolerances (q == -q).</summary>
        internal bool AlmostEquals(RerunPose3D other)
        {
            if (Equals(other)) return true;
            var dx = Px - other.Px;
            var dy = Py - other.Py;
            var dz = Pz - other.Pz;
            if (dx * dx + dy * dy + dz * dz >= 1e-10f) return false;

            var dot = Rx * other.Rx + Ry * other.Ry + Rz * other.Rz + Rw * other.Rw;
            return Math.Abs(dot) > 1f - 1e-6f;
        }

        public bool Equals(RerunPose3D other)
            => Px == other.Px && Py == other.Py && Pz == other.Pz
                && Rx == other.Rx && Ry == other.Ry && Rz == other.Rz && Rw == other.Rw;

        public override bool Equals(object? obj) => obj is RerunPose3D other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                hash = hash * 31 + Px.GetHashCode();
                hash = hash * 31 + Py.GetHashCode();
                hash = hash * 31 + Pz.GetHashCode();
                hash = hash * 31 + Rx.GetHashCode();
                hash = hash * 31 + Ry.GetHashCode();
                hash = hash * 31 + Rz.GetHashCode();
                hash = hash * 31 + Rw.GetHashCode();
                return hash;
            }
        }
    }
}
