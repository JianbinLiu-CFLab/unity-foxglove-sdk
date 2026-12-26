// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Tracks recorded poses and pinholes per output session, timeline, and capture order.

using System;
using System.Collections.Generic;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Stores the poses and pinholes accepted by one <see cref="RerunOutputSession"/>, separated by output and timeline
    /// and ordered by capture sequence so background writes and clears never pollute later sessions or overwrite newer data.
    /// </summary>
    internal sealed partial class RerunPoseCache
    {
        private readonly object _gate = new object();
        private readonly OutputState _file = new OutputState();
        private readonly OutputState _live = new OutputState();
        private readonly HashSet<string> _reportedTimelineConflicts = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Records a confirmed pose written to <paramref name="takenBy"/>.</summary>
        internal void Add(
            string entityPath,
            RerunPose3D pose,
            RerunOutputs takenBy,
            RerunTimelineSnapshot timelines,
            bool isStatic,
            long order)
        {
            if (takenBy == RerunOutputs.None) return;
            var path = RerunEntityPath.Canonical(entityPath);
            var userTimelines = isStatic ? null : ExtractUserTimelines(timelines);
            var seq = new PoseSequence(order, 0);
            lock (_gate)
            {
                if ((takenBy & RerunOutputs.File) != 0) _file.AddPose(path, pose, userTimelines, isStatic, seq, isPending: false);
                if ((takenBy & RerunOutputs.Live) != 0) _live.AddPose(path, pose, userTimelines, isStatic, seq, isPending: false);
            }
        }

        /// <summary>
        /// Records a reserved non-static pose before background encoding finishes so data placed in the same frame sees it.
        /// Call <see cref="CompletePending"/> once encoding finishes to confirm or roll back each output.
        /// </summary>
        internal void AddPending(
            string entityPath,
            RerunPose3D pose,
            RerunOutputs reservedBy,
            RerunTimelineSnapshot timelines,
            long order,
            int subOrder)
        {
            if (reservedBy == RerunOutputs.None) return;
            var path = RerunEntityPath.Canonical(entityPath);
            var userTimelines = ExtractUserTimelines(timelines);
            var seq = new PoseSequence(order, subOrder);
            lock (_gate)
            {
                if ((reservedBy & RerunOutputs.File) != 0) _file.AddPose(path, pose, userTimelines, false, seq, isPending: true);
                if ((reservedBy & RerunOutputs.Live) != 0) _live.AddPose(path, pose, userTimelines, false, seq, isPending: true);
            }
        }

        /// <summary>Confirms outputs that accepted a reserved pose and rolls back outputs that refused or failed it.</summary>
        internal void CompletePending(
            string entityPath,
            RerunTimelineSnapshot timelines,
            long order,
            int subOrder,
            RerunOutputs written,
            RerunOutputs expected)
        {
            if (expected == RerunOutputs.None) return;
            var path = RerunEntityPath.Canonical(entityPath);
            var userTimelines = ExtractUserTimelines(timelines);
            var seq = new PoseSequence(order, subOrder);
            lock (_gate)
            {
                if ((expected & RerunOutputs.File) != 0)
                    _file.CompletePendingPose(path, userTimelines, seq, accepted: (written & RerunOutputs.File) != 0);
                if ((expected & RerunOutputs.Live) != 0)
                    _live.CompletePendingPose(path, userTimelines, seq, accepted: (written & RerunOutputs.Live) != 0);
            }
        }

        /// <summary>Applies a clear row at its capture sequence so older in-flight poses cannot reappear.</summary>
        internal void Remove(
            string entityPath,
            bool recursive,
            RerunOutputs takenBy,
            RerunTimelineSnapshot timelines,
            long order)
        {
            if (takenBy == RerunOutputs.None) return;
            var cleared = RerunEntityPath.Canonical(entityPath);
            var userTimelines = ExtractUserTimelines(timelines);
            lock (_gate)
            {
                if ((takenBy & RerunOutputs.File) != 0) _file.Clear(cleared, recursive, userTimelines, order);
                if ((takenBy & RerunOutputs.Live) != 0) _live.Clear(cleared, recursive, userTimelines, order);
            }
        }

        /// <summary>Records that a pinhole lens was written to <paramref name="takenBy"/>.</summary>
        internal void RecordPinhole(
            string entityPath,
            RerunOutputs takenBy,
            RerunTimelineSnapshot timelines,
            bool isStatic,
            long order)
        {
            if (takenBy == RerunOutputs.None) return;
            var path = RerunEntityPath.Canonical(entityPath);
            var userTimelines = isStatic ? null : ExtractUserTimelines(timelines);
            lock (_gate)
            {
                if ((takenBy & RerunOutputs.File) != 0) _file.AddPinhole(path, userTimelines, isStatic, order);
                if ((takenBy & RerunOutputs.Live) != 0) _live.AddPinhole(path, userTimelines, isStatic, order);
            }
        }

        /// <summary>Returns the outputs that have a pose on <paramref name="canonicalPath"/> consistent across active timelines.</summary>
        internal RerunOutputs OutputsWithConsistentPose(string canonicalPath, IReadOnlyList<string> activeUserTimelines)
        {
            lock (_gate)
            {
                return (_file.HasConsistentPose(canonicalPath, activeUserTimelines) ? RerunOutputs.File : RerunOutputs.None)
                    | (_live.HasConsistentPose(canonicalPath, activeUserTimelines) ? RerunOutputs.Live : RerunOutputs.None);
            }
        }

        /// <summary>Returns whether every running output has a pinhole on <paramref name="canonicalPath"/> for all active timelines.</summary>
        internal bool HasConsistentPinhole(
            string canonicalPath, RerunOutputs runningOutputs, IReadOnlyList<string> activeUserTimelines)
        {
            if (runningOutputs == RerunOutputs.None) return true;
            lock (_gate)
            {
                if ((runningOutputs & RerunOutputs.File) != 0
                    && !_file.HasConsistentPinhole(canonicalPath, activeUserTimelines))
                    return false;
                if ((runningOutputs & RerunOutputs.Live) != 0
                    && !_live.HasConsistentPinhole(canonicalPath, activeUserTimelines))
                    return false;
                return true;
            }
        }

        /// <summary>
        /// Computes the world pose of <paramref name="canonicalPath"/> for each running output and reports any active user
        /// timelines whose ancestor poses diverge from the built-in timelines (reported at most once per timeline per session).
        /// </summary>
        internal (RerunOutputs To, RerunPose3D Place)[] ResolvePlaces(
            string canonicalPath,
            RerunOutputs runningOutputs,
            IReadOnlyList<string> activeUserTimelines,
            out List<string> newConflictingTimelines)
        {
            newConflictingTimelines = null;
            RerunPose3D inFile, inViewer;
            lock (_gate)
            {
                inFile = _file.PlaceOf(canonicalPath, null);
                inViewer = _live.PlaceOf(canonicalPath, null);
                if (activeUserTimelines != null && activeUserTimelines.Count > 0)
                {
                    for (var i = 0; i < activeUserTimelines.Count; i++)
                    {
                        var timeline = activeUserTimelines[i];
                        var fileMismatch = (runningOutputs & RerunOutputs.File) != 0
                            && !_file.PlaceOf(canonicalPath, timeline).AlmostEquals(inFile);
                        var liveMismatch = (runningOutputs & RerunOutputs.Live) != 0
                            && !_live.PlaceOf(canonicalPath, timeline).AlmostEquals(inViewer);
                        if ((fileMismatch || liveMismatch) && _reportedTimelineConflicts.Add(timeline))
                        {
                            newConflictingTimelines ??= new List<string>();
                            newConflictingTimelines.Add(timeline);
                        }
                    }
                }
            }

            if (runningOutputs == RerunOutputs.All && !inFile.AlmostEquals(inViewer))
                return new[] { (RerunOutputs.File, inFile), (RerunOutputs.Live, inViewer) };
            return new[] { (RerunOutputs.All, runningOutputs == RerunOutputs.Live ? inViewer : inFile) };
        }

        /// <summary>Returns the cached combined pose on a specific timeline (or built-in timelines when null) for diagnostics and tests.</summary>
        internal RerunPose3D PlaceOn(RerunOutputs output, string entityPath, string timelineName = null)
        {
            var path = RerunEntityPath.Canonical(entityPath);
            lock (_gate)
                return (output == RerunOutputs.Live ? _live : _file).PlaceOf(path, timelineName);
        }

        private static List<string> ExtractUserTimelines(RerunTimelineSnapshot timelines)
        {
            if (timelines == null) return null;
            List<string> result = null;
            foreach (var entry in timelines.All())
            {
                if (RerunTimelineClock.IsBuiltInTimeline(entry.Name)) continue;
                result ??= new List<string>();
                result.Add(entry.Name);
            }
            return result;
        }

        private static bool IsClearedAt(
            Dictionary<string, long> clearedExact,
            Dictionary<string, long> clearedRecursive,
            string path,
            long order)
        {
            if (clearedExact.TryGetValue(path, out var exact) && exact >= order)
                return true;
            for (var current = path; ; current = RerunEntityPath.ParentOf(current))
            {
                if (clearedRecursive.TryGetValue(current, out var rec) && rec >= order)
                    return true;
                if (current.Length == 0) return false;
            }
        }

        private static bool IsSameOrDescendant(string path, string cleared)
            => cleared.Length == 0
                || path == cleared
                || path.StartsWith(cleared + "/", StringComparison.Ordinal);

        private sealed class OutputState
        {
            private readonly Dictionary<string, (RerunPose3D Pose, long Order)> _staticPoses =
                new Dictionary<string, (RerunPose3D, long)>(StringComparer.Ordinal);
            private readonly TemporalPoseMap _builtInPoses = new TemporalPoseMap();
            private readonly Dictionary<string, TemporalPoseMap> _timelinePoses =
                new Dictionary<string, TemporalPoseMap>(StringComparer.Ordinal);

            private readonly HashSet<string> _staticPinholes = new HashSet<string>(StringComparer.Ordinal);
            private readonly TemporalPresenceMap _builtInPinholes = new TemporalPresenceMap();
            private readonly Dictionary<string, TemporalPresenceMap> _timelinePinholes =
                new Dictionary<string, TemporalPresenceMap>(StringComparer.Ordinal);

            internal void AddPose(
                string path,
                RerunPose3D pose,
                List<string> userTimelines,
                bool isStatic,
                PoseSequence seq,
                bool isPending)
            {
                if (isStatic)
                {
                    if (!_staticPoses.TryGetValue(path, out var existing) || seq.Order >= existing.Order)
                        _staticPoses[path] = (pose, seq.Order);
                    return;
                }

                _builtInPoses.Add(path, pose, seq, isPending);
                if (userTimelines == null) return;
                for (var i = 0; i < userTimelines.Count; i++)
                    GetOrCreatePoseMap(userTimelines[i]).Add(path, pose, seq, isPending);
            }

            internal void CompletePendingPose(string path, List<string> userTimelines, PoseSequence seq, bool accepted)
            {
                _builtInPoses.CompletePending(path, seq, accepted);
                if (userTimelines == null) return;
                for (var i = 0; i < userTimelines.Count; i++)
                {
                    if (_timelinePoses.TryGetValue(userTimelines[i], out var map))
                        map.CompletePending(path, seq, accepted);
                }
            }

            internal void Clear(string cleared, bool recursive, List<string> userTimelines, long order)
            {
                _builtInPoses.Remove(cleared, recursive, order);
                _builtInPinholes.Remove(cleared, recursive, order);
                if (userTimelines == null) return;
                for (var i = 0; i < userTimelines.Count; i++)
                {
                    GetOrCreatePoseMap(userTimelines[i]).Remove(cleared, recursive, order);
                    GetOrCreatePinholeMap(userTimelines[i]).Remove(cleared, recursive, order);
                }
            }

            internal void AddPinhole(string path, List<string> userTimelines, bool isStatic, long order)
            {
                if (isStatic)
                {
                    _staticPinholes.Add(path);
                    return;
                }

                _builtInPinholes.Mark(path, order);
                if (userTimelines == null) return;
                for (var i = 0; i < userTimelines.Count; i++)
                    GetOrCreatePinholeMap(userTimelines[i]).Mark(path, order);
            }

            internal bool HasConsistentPose(string path, IReadOnlyList<string> activeUserTimelines)
            {
                if (_staticPoses.ContainsKey(path)) return true;
                if (!_builtInPoses.TryGetPose(path, out var builtIn)) return false;
                if (activeUserTimelines == null) return true;
                for (var i = 0; i < activeUserTimelines.Count; i++)
                {
                    if (!_timelinePoses.TryGetValue(activeUserTimelines[i], out var map)
                        || !map.TryGetPose(path, out var onTimeline)
                        || !onTimeline.AlmostEquals(builtIn))
                        return false;
                }
                return true;
            }

            internal bool HasConsistentPinhole(string path, IReadOnlyList<string> activeUserTimelines)
            {
                if (_staticPinholes.Contains(path)) return true;
                if (!_builtInPinholes.Has(path)) return false;
                if (activeUserTimelines == null) return true;
                for (var i = 0; i < activeUserTimelines.Count; i++)
                {
                    if (!_timelinePinholes.TryGetValue(activeUserTimelines[i], out var map) || !map.Has(path))
                        return false;
                }
                return true;
            }

            internal RerunPose3D PlaceOf(string path, string timelineName)
            {
                TemporalPoseMap temporal = null;
                if (timelineName == null)
                    temporal = _builtInPoses;
                else
                    _timelinePoses.TryGetValue(timelineName, out temporal);

                var place = RerunPose3D.Identity;
                for (var current = path; current.Length > 0; current = RerunEntityPath.ParentOf(current))
                {
                    if (_staticPoses.TryGetValue(current, out var fixedPose))
                        place = place.TransformedBy(fixedPose.Pose);
                    else if (temporal != null && temporal.TryGetPose(current, out var pose))
                        place = place.TransformedBy(pose);
                }
                return place;
            }

            private TemporalPoseMap GetOrCreatePoseMap(string timeline)
            {
                if (!_timelinePoses.TryGetValue(timeline, out var map))
                {
                    map = new TemporalPoseMap();
                    _timelinePoses[timeline] = map;
                }
                return map;
            }

            private TemporalPresenceMap GetOrCreatePinholeMap(string timeline)
            {
                if (!_timelinePinholes.TryGetValue(timeline, out var map))
                {
                    map = new TemporalPresenceMap();
                    _timelinePinholes[timeline] = map;
                }
                return map;
            }
        }
    }
}
