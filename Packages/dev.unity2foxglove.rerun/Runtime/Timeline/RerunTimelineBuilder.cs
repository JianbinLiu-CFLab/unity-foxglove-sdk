// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Timeline
// Purpose: Converts provider timestamps into immutable Rerun timeline snapshots.

using System;
using Unity.RerunSDK.Core;

namespace Unity.FoxgloveSDK.Rerun
{
    public static class RerunTimelineBuilder
    {
        public static bool TryBuild(
            ulong sourceTimeNs,
            ulong sequence,
            out RerunTimelineSnapshot snapshot,
            out string reason)
        {
            snapshot = null;
            reason = string.Empty;
            if (sourceTimeNs > long.MaxValue)
            {
                reason = "Rerun source_time exceeds signed nanosecond range.";
                return false;
            }
            if (sequence > long.MaxValue)
            {
                reason = "Rerun log_tick exceeds signed sequence range.";
                return false;
            }
            snapshot = sequence == 0
                ? new RerunTimelineSnapshot(new[]
                {
                    new RerunTimelineEntry("source_time", (long)sourceTimeNs, RerunTimelineKind.TimestampNs),
                    new RerunTimelineEntry("log_tick", 0, RerunTimelineKind.Sequence)
                })
                : RerunTimelineSnapshot.Create((long)sourceTimeNs, (long)sequence);
            return true;
        }
    }
}
