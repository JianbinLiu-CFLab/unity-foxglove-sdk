// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Lets publishers capture a row now and encode it in the background.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.RerunSDK.Core;
using UnityEngine.Rendering;

namespace Unity.RerunSDK.Unity
{
    /// <summary>The recording and the time a captured row belongs to.</summary>
    internal readonly struct RerunRow
    {
        internal RerunRow(RerunOutputSession session, RerunTimelineSnapshot timelines)
        {
            Session = session;
            Timelines = timelines;
        }

        internal RerunOutputSession Session { get; }
        internal RerunTimelineSnapshot Timelines { get; }
    }

    public partial class RerunManager
    {
        // The rest of the stop time belongs to the file, which must be completed in any case.
        private const int BackgroundRowsTimeoutMilliseconds = 2000;

        private readonly HashSet<RerunBackgroundRows> _backgroundRows = new HashSet<RerunBackgroundRows>();

        /// <summary>
        /// Opens a row at the current time. Returns false without a recording, or if too many rows are unfinished.
        /// </summary>
        internal bool TryBeginRow(RerunBackgroundRows rows, out RerunRow row)
        {
            row = default;
            var session = RunningSession;
            if (session == null || !rows.TryBegin()) return false;

            _backgroundRows.Add(rows);
            row = new RerunRow(session, CaptureTimelines());
            return true;
        }

        /// <summary>Waits for the captured rows and returns the time used in milliseconds.</summary>
        private int FinishBackgroundRows()
        {
            var clock = Stopwatch.StartNew();
            var finished = true;
            foreach (var rows in _backgroundRows)
            {
                if (rows.Open == 0) continue;
                AsyncGPUReadback.WaitAllRequests();
                finished &= rows.WaitForAll(
                    (int)Math.Max(0L, BackgroundRowsTimeoutMilliseconds - clock.ElapsedMilliseconds));
            }
            _backgroundRows.Clear();
            if (!finished)
                UnityEngine.Debug.LogWarning("[Rerun] The last images, point clouds or poses of this recording are missing: "
                    + $"they were not encoded within {BackgroundRowsTimeoutMilliseconds / 1000} seconds.");
            return (int)Math.Min(BackgroundRowsTimeoutMilliseconds, clock.ElapsedMilliseconds);
        }
    }
}
