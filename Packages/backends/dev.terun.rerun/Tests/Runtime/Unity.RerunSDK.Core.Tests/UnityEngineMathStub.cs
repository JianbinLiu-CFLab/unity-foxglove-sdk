// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System;

namespace UnityEngine
{
    /// <summary>Minimal Vector3 stub for running RerunCoordinateConverter tests outside Unity.</summary>
    public struct Vector3
    {
        public float x;
        public float y;
        public float z;

        public Vector3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }
    }

    /// <summary>Minimal Quaternion stub without matrix math; zero-length behavior is verified in Unity EditMode.</summary>
    public struct Quaternion
    {
        public float x;
        public float y;
        public float z;
        public float w;

        public Quaternion(float x, float y, float z, float w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        public static Quaternion Normalize(Quaternion value)
        {
            var magnitude = MathF.Sqrt(value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w);
            if (magnitude == 0f)
                throw new InvalidOperationException("Zero-quaternion normalization must be verified by Unity EditMode tests, not the xUnit stub.");
            return new Quaternion(value.x / magnitude, value.y / magnitude, value.z / magnitude, value.w / magnitude);
        }
    }
}
