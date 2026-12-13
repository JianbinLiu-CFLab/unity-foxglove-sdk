// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Shared cumulative payload-byte budget enforcement for MCAP Snapshot and History queries.

using System;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Enforces a shared cumulative payload-byte budget across MCAP Snapshot and History paths.
    /// </summary>
    internal static class McapPayloadBudget
    {
        internal static void Reserve(
            ref long retainedBytes,
            long additionalBytes,
            long maxPayloadBytes,
            string operationName)
        {
            if (additionalBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(additionalBytes));

            var next = checked(retainedBytes + additionalBytes);
            if (maxPayloadBytes > 0 && next > maxPayloadBytes)
            {
                throw new InvalidOperationException(
                    $"{operationName} read exceeded MaxPayloadBytes={maxPayloadBytes}.");
            }
            retainedBytes = next;
        }
    }
}
