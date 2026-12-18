// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Timeline
// Purpose: Converts provider timestamps into immutable Rerun timeline snapshots.

using System;
using Unity.RerunSDK.Core;

namespace Unity.FoxgloveSDK.Rerun
{
    public enum RerunTimeDomain
    {
        UnixEpoch,
        RosSimulation,
        UnityMonotonic
    }

    public static class RerunTimelineBuilder
    {
        public static bool TryBuild(
            ulong sourceTimeNs,
            ulong sequence,
            out RerunTimelineSnapshot snapshot,
            out string reason)
            => TryBuild(sourceTimeNs, sequence, RerunTimeDomain.UnixEpoch, out snapshot, out reason);

        public static bool TryBuild(
            ulong sourceTimeNs, ulong sequence, RerunTimeDomain domain,
            out RerunTimelineSnapshot snapshot, out string reason)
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
            string name;
            switch (domain)
            {
                case RerunTimeDomain.UnixEpoch: name = "source_time"; break;
                case RerunTimeDomain.RosSimulation: name = "sim_time"; break;
                case RerunTimeDomain.UnityMonotonic: name = "unity_time"; break;
                default:
                    reason = "Unknown Rerun time domain.";
                    return false;
            }
            var kind = domain == RerunTimeDomain.UnixEpoch ? RerunTimelineKind.TimestampNs : RerunTimelineKind.DurationNs;
            var ingestion = (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) * 100L;
            snapshot = new RerunTimelineSnapshot(new[]
            {
                new RerunTimelineEntry(name, (long)sourceTimeNs, kind),
                new RerunTimelineEntry("log_tick", (long)sequence, RerunTimelineKind.Sequence),
                new RerunTimelineEntry("log_time", ingestion, RerunTimelineKind.TimestampNs)
            });
            return true;
        }
    }
}
