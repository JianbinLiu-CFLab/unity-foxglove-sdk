// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Keeps the timelines that are attached to every logged row.

#nullable enable

using System;
using System.Collections.Generic;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Holds user timelines and maintains <c>log_tick</c>, <c>log_time</c> and the shared time of one frame.
    /// </summary>
    internal sealed class RerunTimelineClock
    {
        private const long ClockResolutionNs = 100_000_000;
        private static readonly long UnixEpochTicks = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

        private readonly object _gate = new object();
        private readonly Dictionary<string, (long Value, RerunTimelineKind Kind)> _user = new();
        private readonly Dictionary<string, long> _latest = new();
        private long _tick;
        private int _started;
        private int _frame;
        private double _fixedTime;
        private long _frameTimeNs;

        internal static long UtcNowNs() => (DateTime.UtcNow.Ticks - UnixEpochTicks) * 100;

        /// <summary>
        /// Returns the same time for one frame, and a later one for the next frame or physics step.
        /// </summary>
        internal long FrameTimeNs(int frame, double fixedTime)
        {
            lock (_gate)
            {
                if (_frameTimeNs != 0 && frame == _frame && fixedTime == _fixedTime)
                    return _frameTimeNs;
                var now = UtcNowNs();
                if (now <= _frameTimeNs && _frameTimeNs - now < ClockResolutionNs)
                    now = _frameTimeNs + 1;
                _frame = frame;
                _fixedTime = fixedTime;
                return _frameTimeNs = now;
            }
        }

        /// <summary>Returns false if the timeline was already further in this recording.</summary>
        internal bool Set(string name, long value, RerunTimelineKind kind)
        {
            lock (_gate)
            {
                if (!_user.ContainsKey(name)) _started++;
                _user[name] = (value, kind);
                if (_latest.TryGetValue(name, out var latest) && value < latest) return false;
                _latest[name] = value;
                return true;
            }
        }

        internal long Get(string name)
        {
            lock (_gate)
                return _user.TryGetValue(name, out var entry) ? entry.Value : 0;
        }

        internal void Reset(string name)
        {
            lock (_gate)
                _user.Remove(name);
        }

        internal void ResetAll()
        {
            lock (_gate)
                _user.Clear();
        }

        /// <summary>Begins a new recording.</summary>
        internal void Restart()
        {
            lock (_gate)
            {
                _user.Clear();
                _latest.Clear();
                _tick = 0;
            }
        }

        /// <summary>How often a script has started a timeline, also after a reset.</summary>
        internal int Started
        {
            get
            {
                lock (_gate)
                    return _started;
            }
        }

        internal static bool IsBuiltInTimeline(string name)
            => name == "log_tick" || name == "log_time" || name == "source_time";

        /// <summary>Returns active script timelines other than the always-present built-in ones.</summary>
        internal string[] ActiveUserTimelines()
        {
            lock (_gate)
            {
                if (_user.Count == 0) return Array.Empty<string>();
                List<string>? active = null;
                foreach (var name in _user.Keys)
                {
                    if (IsBuiltInTimeline(name)) continue;
                    active ??= new List<string>(_user.Count);
                    active.Add(name);
                }
                return active == null ? Array.Empty<string>() : active.ToArray();
            }
        }

        internal RerunTimelineSnapshot Capture(long? sourceTimeNs = null)
        {
            var snapshot = new RerunTimelineSnapshot();
            lock (_gate)
            {
                snapshot.CaptureOrder = ++_tick;
                snapshot.Set("log_tick", _tick, RerunTimelineKind.Sequence);
                snapshot.Set("log_time", UtcNowNs(), RerunTimelineKind.TimestampNs);
                if (sourceTimeNs.HasValue)
                    snapshot.Set("source_time", sourceTimeNs.Value, RerunTimelineKind.TimestampNs);
                foreach (var entry in _user)
                    snapshot.Set(entry.Key, entry.Value.Value, entry.Value.Kind);
            }
            return snapshot;
        }
    }
}
