// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Defines a headless point value accepted by Rerun output sessions.

namespace Unity.RerunSDK.Core
{
    public readonly struct RerunPoint3DValue
    {
        public RerunPoint3DValue(
            float x,
            float y,
            float z,
            uint colorRgba,
            float radius)
        {
            X = x;
            Y = y;
            Z = z;
            ColorRgba = colorRgba;
            Radius = radius;
        }

        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public uint ColorRgba { get; }
        public float Radius { get; }
    }
}
