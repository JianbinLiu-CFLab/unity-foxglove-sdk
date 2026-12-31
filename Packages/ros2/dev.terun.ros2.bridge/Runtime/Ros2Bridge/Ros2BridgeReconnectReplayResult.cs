// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Extracted from Ros2BridgeContractLeaseRegistry.cs (Ros2BridgeReconnectReplayResult).

using System;

namespace Unity2Foxglove.Ros2Bridge
{
    internal readonly struct Ros2BridgeReconnectReplayResult
    {
        internal Ros2BridgeReconnectReplayResult(
            int attempted,
            int ready,
            int skippedReleased,
            int rejected)
        {
            Attempted = attempted;
            Ready = ready;
            SkippedReleased = skippedReleased;
            Rejected = rejected;
        }

        internal int Attempted { get; }

        internal int Ready { get; }

        internal int SkippedReleased { get; }

        internal int Rejected { get; }
    }
}
