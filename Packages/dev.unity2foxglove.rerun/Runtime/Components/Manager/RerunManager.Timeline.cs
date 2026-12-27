// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Exposes timeline controls used by later log calls.

using System.Threading;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    public partial class RerunManager
    {
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls. Within one recording the values of a timeline must
        /// not go back, because objects are placed by the last recorded poses.
        /// </summary>
        public void SetTimeSequence(string name, long value) => SetTimeline(name, value, RerunTimelineKind.Sequence);
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void SetTimeTimestampNs(string name, long unixNs)
            => SetTimeline(name, unixNs, RerunTimelineKind.TimestampNs);
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void SetTimeDurationNs(string name, long durationNs)
            => SetTimeline(name, durationNs, RerunTimelineKind.DurationNs);
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void SetTime(string timelineName, long value)
            => SetTimeline(new RerunTimeline(timelineName).Name, value, RerunTimelineKind.Sequence);
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void ResetTime(string name) => _timelines.Reset(name);
        /// <summary>
        /// Removes all timelines that were set by a script. <c>log_tick</c>, <c>log_time</c> and <c>source_time</c> go on.
        /// </summary>
        public void ResetAllTimes() => _timelines.ResetAll();

        private void SetTimeline(string name, long value, RerunTimelineKind kind)
        {
            if (!IsRecording || _timelines.Set(name, value, kind) || _timeProblemReported) return;
            _timeProblemReported = true;
            Debug.LogWarning($"[Rerun] The timeline {name} went back to {value}. Objects below a moving object can appear at "
                + "a wrong place at such times. Start a new recording to begin again.");
        }

        internal string[] ActiveUserTimelines() => _timelines.ActiveUserTimelines();

        /// <summary>Changes whenever poses that are already recorded may be missing, on a new timeline or after a clear.</summary>
        internal int PoseChanges => _timelines.Started + Volatile.Read(ref _clears);

        /// <summary>
        /// Captures the timelines of one row. Rows logged in the same frame share their source_time.
        /// </summary>
        private RerunTimelineSnapshot CaptureTimelines()
        {
            var usesFrameTime = _playing && Thread.CurrentThread.ManagedThreadId == _mainThreadId;
            return _timelines.Capture(usesFrameTime
                ? _timelines.FrameTimeNs(Time.frameCount, Time.fixedTimeAsDouble)
                : RerunTimelineClock.UtcNowNs());
        }
    }
}
