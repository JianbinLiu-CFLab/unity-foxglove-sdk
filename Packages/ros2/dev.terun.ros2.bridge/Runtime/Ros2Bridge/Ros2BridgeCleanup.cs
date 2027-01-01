// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Best-effort aggregate cleanup helper for Bridge teardown paths.

using System;

namespace Unity2Foxglove.Ros2Bridge
{
    internal static class Ros2BridgeCleanup
    {
        internal static Exception RunAll(
            int count,
            Action<int> cleanup,
            bool reverse = false)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (cleanup == null)
                throw new ArgumentNullException(nameof(cleanup));

            Exception first = null;
            for (var offset = 0; offset < count; offset++)
            {
                var index = reverse
                    ? count - offset - 1
                    : offset;
                try
                {
                    cleanup(index);
                }
                catch (Exception exception)
                {
                    first ??= exception;
                }
            }
            return first;
        }
    }
}
