// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Defines core Rerun runtime concepts shared by encoding, transport, and Unity layers.

using System.Collections.Generic;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Carries Rerun Timeline data across Unity2Rerun runtime boundaries.
    /// </summary>
    public readonly struct RerunTimeline
    {
        public string Name { get; }

        public static readonly RerunTimeline LogTick = new("log_tick");
        public static readonly RerunTimeline LogTime = new("log_time");

        public RerunTimeline(string name)
        {
            Name = string.IsNullOrEmpty(name) ? "log_tick" : name;
        }

        public static implicit operator RerunTimeline(string name) => new(name);
        /// <summary>
        /// Handles the ToString workflow for this component.
        /// </summary>
        public override string ToString() => Name;
    }
    /// <summary>
    /// Enumerates supported Rerun Timeline Kind values.
    /// </summary>
    public enum RerunTimelineKind
    {
        Sequence,
        TimestampNs,
        DurationNs
    }

    /// Snapshot of active timelines at a log call moment.
    public class RerunTimelineSnapshot
    {
        private readonly Dictionary<string, (long Value, RerunTimelineKind Kind)> _timelines
            = new();

        private long _logTick;

        /// <summary>Counts the rows of a recording. Unlike <c>log_tick</c>, scripts cannot set it.</summary>
        internal long CaptureOrder { get; set; }

        public RerunTimelineSnapshot()
        {
        }

        public RerunTimelineSnapshot(IEnumerable<RerunTimelineEntry> entries)
        {
            if (entries == null)
                throw new System.ArgumentNullException(nameof(entries));
            foreach (var entry in entries)
                Set(entry.Name, entry.Value, entry.Kind);
        }
        /// <summary>
        /// Sets runtime input used by subsequent publishing.
        /// </summary>
        internal void Set(string name, long value, RerunTimelineKind kind)
        {
            _timelines[name] = (value, kind);
            if (name == "log_tick")
                _logTick = kind == RerunTimelineKind.Sequence ? value : 0;
        }
        /// <summary>
        /// Sets runtime input used by subsequent publishing.
        /// </summary>
        internal void SetLogTick(long tick)
        {
            _logTick = tick;
        }
        /// <summary>
        /// Returns the current runtime value or snapshot.
        /// </summary>
        public long GetLogTick() => _logTick;

        public RerunTimelineSnapshot Clone()
        {
            var clone = new RerunTimelineSnapshot();
            clone._logTick = _logTick;
            clone.CaptureOrder = CaptureOrder;
            foreach (var (name, value, kind) in All())
                clone.Set(name, value, kind);
            return clone;
        }

        public static RerunTimelineSnapshot Create(
            long sourceTimeNs,
            long logTick = 0,
            string sourceTimeline = "source_time")
        {
            if (string.IsNullOrWhiteSpace(sourceTimeline))
                throw new System.ArgumentException(
                    "Source timeline cannot be empty.",
                    nameof(sourceTimeline));
            var snapshot = new RerunTimelineSnapshot();
            snapshot.Set(sourceTimeline, sourceTimeNs, RerunTimelineKind.TimestampNs);
            if (logTick != 0)
            {
                snapshot.SetLogTick(logTick);
                snapshot.Set("log_tick", logTick, RerunTimelineKind.Sequence);
            }
            return snapshot;
        }

        public IEnumerable<(string Name, long Value, RerunTimelineKind Kind)> All()
        {
            foreach (var kv in _timelines)
                yield return (kv.Key, kv.Value.Value, kv.Value.Kind);
        }
    }
}
