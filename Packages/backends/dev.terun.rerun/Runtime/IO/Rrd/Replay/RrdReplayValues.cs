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
    /// The latest value of every column. Apply changes in the order of their time. Clears can come in any order.
    /// </summary>
    internal sealed class RrdReplayValues
    {
        private const int ColumnCount = 8;

        /// <summary>The latest Clear that also clears the entities below.</summary>
        private const RrdReplayColumn RecursiveClear = RrdReplayColumn.Clear + 1;

        private readonly IReadOnlyList<RrdReplayEntity> _entities;
        private readonly RrdReplayChange[] _latest;

        internal RrdReplayValues(IReadOnlyList<RrdReplayEntity> entities)
        {
            _entities = entities;
            _latest = new RrdReplayChange[entities.Count * ColumnCount];
        }

        internal void Apply(in RrdReplayChange change)
        {
            if (change.Column != RrdReplayColumn.Clear) LatestOf(change.Entity, change.Column) = change;
            else
            {
                KeepNewest(ref LatestOf(change.Entity, RrdReplayColumn.Clear), change);
                if (change.Numbers[0] != 0) KeepNewest(ref LatestOf(change.Entity, RecursiveClear), change);
            }
        }

        internal void Reset() => Array.Clear(_latest, 0, _latest.Length);

        /// <summary>
        /// Returns 3 numbers for a position or size and 4 for a rotation or color, for all boxes in a row. Empty without a value.
        /// The same array is returned until the value changes.
        /// </summary>
        internal float[] NumbersOf(int entity, RrdReplayColumn column) => ValueOf(entity, column).Numbers ?? Array.Empty<float>();

        /// <summary>
        /// Returns when the pose of the entity was recorded, or null without a pose. A static pose counts as the oldest.
        /// </summary>
        internal RrdRowAge? PoseAgeOf(int entity)
        {
            RrdRowAge? newest = null;
            for (var column = RrdReplayColumn.Translation; column <= RrdReplayColumn.Rotation; column++)
            {
                var value = ValueOf(entity, column);
                if (!(value.Numbers?.Length > 0)) continue;
                var age = value.Age.IsStatic ? new RrdRowAge(false, long.MinValue, value.Age.RowId) : value.Age;
                if (newest == null || age.CompareTo(newest.Value) > 0) newest = age;
            }
            return newest;
        }

        /// <summary>Has no numbers if there is no value or a Clear removed it.</summary>
        private RrdReplayChange ValueOf(int entity, RrdReplayColumn column)
        {
            var latest = LatestOf(entity, column);
            if (latest.Numbers == null) return default;
            for (var other = entity; other >= 0; other = _entities[other].Parent)
            {
                var clear = LatestOf(other, other == entity ? RrdReplayColumn.Clear : RecursiveClear);
                if (clear.Numbers != null && clear.Age.CompareTo(latest.Age) >= 0) return default;
            }
            return latest;
        }

        private static void KeepNewest(ref RrdReplayChange latest, in RrdReplayChange change)
        {
            if (latest.Numbers == null || change.Age.CompareTo(latest.Age) > 0) latest = change;
        }

        private ref RrdReplayChange LatestOf(int entity, RrdReplayColumn column) => ref _latest[entity * ColumnCount + (int)column];
    }
}
