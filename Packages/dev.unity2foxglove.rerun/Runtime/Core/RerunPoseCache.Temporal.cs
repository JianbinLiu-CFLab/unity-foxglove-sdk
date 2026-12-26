// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Tracks sequence-ordered temporal poses, pending rollbacks, and clear tombstones for RerunPoseCache.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.RerunSDK.Core
{
    internal sealed partial class RerunPoseCache
    {
        private readonly struct PoseSequence : IComparable<PoseSequence>
        {
            internal PoseSequence(long order, int subOrder)
            {
                Order = order;
                SubOrder = subOrder;
            }

            internal long Order { get; }
            internal int SubOrder { get; }

            public int CompareTo(PoseSequence other)
            {
                var cmp = Order.CompareTo(other.Order);
                return cmp != 0 ? cmp : SubOrder.CompareTo(other.SubOrder);
            }
        }

        private sealed class PoseEntry
        {
            internal PoseEntry(RerunPose3D pose, PoseSequence sequence, bool isPending, PoseEntry previous)
            {
                Pose = pose;
                Sequence = sequence;
                IsPending = isPending;
                Previous = previous;
            }

            internal RerunPose3D Pose { get; }
            internal PoseSequence Sequence { get; }
            internal bool IsPending { get; set; }
            internal PoseEntry Previous { get; set; }
        }

        /// <summary>
        /// The latest clears, so that a row captured before a clear does not come back if it is recorded after it. Older clears
        /// are forgotten, so that a long recording does not need more and more memory. A row from before a forgotten clear
        /// counts as cleared, because it is no longer known whether it was.
        /// </summary>
        private sealed class RecentClears
        {
            private const int Limit = 1024;

            private readonly Dictionary<string, long> _exact = new Dictionary<string, long>(StringComparer.Ordinal);
            private readonly Dictionary<string, long> _recursive = new Dictionary<string, long>(StringComparer.Ordinal);
            private long _latestForgotten = long.MinValue;

            internal void Add(string path, bool recursive, long order)
            {
                var clears = recursive ? _recursive : _exact;
                if (!clears.TryGetValue(path, out var earlier) || order > earlier) clears[path] = order;
                if (clears.Count <= Limit) return;
                foreach (var old in clears.OrderBy(clear => clear.Value).Take(Limit / 2).ToList())
                {
                    clears.Remove(old.Key);
                    _latestForgotten = Math.Max(_latestForgotten, old.Value);
                }
            }

            internal bool Cover(string path, long order)
            {
                if (order <= _latestForgotten) return true;
                if (_exact.TryGetValue(path, out var exact) && exact >= order) return true;
                for (var current = path; ; current = RerunEntityPath.ParentOf(current))
                {
                    if (_recursive.TryGetValue(current, out var recursive) && recursive >= order) return true;
                    if (current.Length == 0) return false;
                }
            }
        }

        private sealed class TemporalPoseMap
        {
            private readonly Dictionary<string, PoseEntry> _entries =
                new Dictionary<string, PoseEntry>(StringComparer.Ordinal);
            private readonly RecentClears _clears = new RecentClears();

            internal bool TryGetPose(string path, out RerunPose3D pose)
            {
                if (_entries.TryGetValue(path, out var entry))
                {
                    pose = entry.Pose;
                    return true;
                }
                pose = default;
                return false;
            }

            internal void Add(string path, RerunPose3D pose, PoseSequence seq, bool isPending)
            {
                if (_clears.Cover(path, seq.Order)) return;
                if (!_entries.TryGetValue(path, out var head))
                {
                    _entries[path] = new PoseEntry(pose, seq, isPending, null);
                    return;
                }

                var cmp = seq.CompareTo(head.Sequence);
                if (cmp > 0)
                {
                    _entries[path] = new PoseEntry(pose, seq, isPending, isPending ? head : null);
                    return;
                }

                if (cmp == 0)
                {
                    _entries[path] = new PoseEntry(pose, seq, isPending, isPending ? head.Previous : null);
                    return;
                }

                if (!head.IsPending) return;

                var prev = head;
                var cur = head.Previous;
                while (cur != null)
                {
                    var curCmp = seq.CompareTo(cur.Sequence);
                    if (curCmp > 0)
                    {
                        prev.Previous = new PoseEntry(pose, seq, isPending, isPending ? cur : null);
                        return;
                    }
                    if (curCmp == 0)
                    {
                        prev.Previous = new PoseEntry(pose, seq, isPending, isPending ? cur.Previous : null);
                        return;
                    }
                    if (!cur.IsPending) return;
                    prev = cur;
                    cur = cur.Previous;
                }
                prev.Previous = new PoseEntry(pose, seq, isPending, null);
            }

            internal void CompletePending(string path, PoseSequence seq, bool accepted)
            {
                if (!_entries.TryGetValue(path, out var head)) return;
                PoseEntry prev = null;
                for (var cur = head; cur != null; prev = cur, cur = cur.Previous)
                {
                    if (!cur.IsPending || cur.Sequence.CompareTo(seq) != 0) continue;
                    if (accepted)
                    {
                        cur.IsPending = false;
                        cur.Previous = null;
                    }
                    else if (prev == null)
                    {
                        if (cur.Previous != null) _entries[path] = cur.Previous;
                        else _entries.Remove(path);
                    }
                    else
                    {
                        prev.Previous = cur.Previous;
                    }
                    return;
                }
            }

            internal void Remove(string cleared, bool recursive, long order)
            {
                _clears.Add(cleared, recursive, order);

                List<string> toRemove = null;
                foreach (var kv in _entries)
                {
                    var path = kv.Key;
                    if (path != cleared && !(recursive && IsSameOrDescendant(path, cleared)))
                        continue;

                    var head = kv.Value;
                    if (head.Sequence.Order <= order)
                    {
                        toRemove ??= new List<string>();
                        toRemove.Add(path);
                        continue;
                    }

                    var cur = head;
                    while (cur.Previous != null && cur.Previous.Sequence.Order > order)
                        cur = cur.Previous;
                    cur.Previous = null;
                }

                if (toRemove != null)
                {
                    for (var i = 0; i < toRemove.Count; i++)
                        _entries.Remove(toRemove[i]);
                }
            }
        }

        private sealed class TemporalPresenceMap
        {
            private readonly Dictionary<string, long> _latest =
                new Dictionary<string, long>(StringComparer.Ordinal);
            private readonly RecentClears _clears = new RecentClears();

            internal bool TryGetLatest(string path, out long order) => _latest.TryGetValue(path, out order);

            internal void Mark(string path, long order)
            {
                if (_clears.Cover(path, order)) return;
                if (!_latest.TryGetValue(path, out var existing) || order > existing)
                    _latest[path] = order;
            }

            internal void Remove(string cleared, bool recursive, long order)
            {
                _clears.Add(cleared, recursive, order);

                List<string> toRemove = null;
                foreach (var kv in _latest)
                {
                    var path = kv.Key;
                    if ((path == cleared || (recursive && IsSameOrDescendant(path, cleared))) && kv.Value <= order)
                    {
                        toRemove ??= new List<string>();
                        toRemove.Add(path);
                    }
                }
                if (toRemove != null)
                {
                    for (var i = 0; i < toRemove.Count; i++)
                        _latest.Remove(toRemove[i]);
                }
            }
        }
    }
}
