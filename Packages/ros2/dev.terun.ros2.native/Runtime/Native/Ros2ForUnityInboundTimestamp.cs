// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal static class Ros2ForUnityInboundTimestamp
    {
        internal static bool TryCreateUnixNanoseconds(
            int seconds,
            uint nanoseconds,
            out ulong unixNanoseconds)
        {
            unixNanoseconds = 0;
            if (seconds < 0 || nanoseconds >= 1_000_000_000U)
                return false;

            try
            {
                unixNanoseconds = checked(
                    (ulong)seconds * 1_000_000_000UL + nanoseconds);
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }
    }
}
#endif
