// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Replay
// Purpose: Holds the poses and boxes at the current time of a replay.

#nullable enable

using System;
using System.Collections.Generic;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>The columns that are replayed.</summary>
    internal enum RrdReplayColumn
    {
        Translation,
        Rotation,
        BoxHalfSizes,
        BoxCenters,
        BoxRotations,
        BoxColors,

        /// <summary>One number, which is not 0 if the entities below are cleared too.</summary>
        Clear
    }

    /// <summary>
    /// The latest value of every column. Apply changes in the order of their time.
    /// </summary>
    internal sealed class RrdReplayValues
    {
        private const int ColumnCount = 7;

        private readonly IReadOnlyList<RrdReplayEntity> _entities;
        private readonly RrdReplayChange[] _latest;

        internal RrdReplayValues(IReadOnlyList<RrdReplayEntity> entities)
        {
            _entities = entities;
            _latest = new RrdReplayChange[entities.Count * ColumnCount];
        }

        internal void Apply(in RrdReplayChange change) => _latest[change.Entity * ColumnCount + (int)change.Column] = change;

        internal void Reset() => Array.Clear(_latest, 0, _latest.Length);

        /// <summary>
        /// Returns 3 numbers for a position or size and 4 for a rotation or color, for all boxes in a row. Empty without a value.
        /// The same array is returned until the value changes.
        /// </summary>
        internal float[] NumbersOf(int entity, RrdReplayColumn column)
        {
            var latest = LatestOf(entity, column);
            if (latest.Numbers == null) return Array.Empty<float>();
            for (var other = entity; other >= 0; other = _entities[other].Parent)
            {
                var clear = LatestOf(other, RrdReplayColumn.Clear);
                if (clear.Numbers != null && (other == entity || clear.Numbers[0] != 0) && clear.Age.CompareTo(latest.Age) >= 0)
                    return Array.Empty<float>();
            }
            return latest.Numbers;
        }

        private RrdReplayChange LatestOf(int entity, RrdReplayColumn column) => _latest[entity * ColumnCount + (int)column];
    }
}
