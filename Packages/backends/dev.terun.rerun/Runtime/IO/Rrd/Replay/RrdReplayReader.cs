// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Replay
// Purpose: Reads the poses and boxes of a recording in the order of their time.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Apache.Arrow;
using Apache.Arrow.Types;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>An entity with poses, boxes or a Clear.</summary>
    internal sealed class RrdReplayEntity
    {
        internal RrdReplayEntity(string path, int parent, bool hasPose, bool hasBoxes)
        {
            Path = path;
            Parent = parent;
            HasPose = hasPose;
            HasBoxes = hasBoxes;
        }

        internal string Path { get; }

        /// <summary>The closest entity above this one in the list, or -1. It always has a smaller index.</summary>
        internal int Parent { get; }

        internal bool HasPose { get; }
        internal bool HasBoxes { get; }
    }

    /// <summary>A new value of one column.</summary>
    internal readonly struct RrdReplayChange
    {
        internal RrdReplayChange(int entity, RrdReplayColumn column, float[] numbers, RrdRowAge age)
        {
            Entity = entity;
            Column = column;
            Numbers = numbers;
            Age = age;
        }

        internal int Entity { get; }
        internal RrdReplayColumn Column { get; }
        internal float[] Numbers { get; }
        internal RrdRowAge Age { get; }
    }

    /// <summary>
    /// Gives all values at one time, and then the changes after it. Not thread-safe.
    /// </summary>
    internal sealed class RrdReplayReader : IDisposable
    {
        private static readonly string[] ColumnNames =
        {
            "Transform3D:translation", "Transform3D:quaternion",
            "Boxes3D:half_sizes", "Boxes3D:centers", "Boxes3D:quaternions", "Boxes3D:colors",
            RrdLatestSearch.ClearColumn
        };

        private readonly RrdDataLoader _loader;
        private readonly Dictionary<string, int> _indices;
        private RrdQuery<RrdRow>? _changes;
        private long _readUntil;

        private RrdReplayReader(RrdDataLoader loader)
        {
            _loader = loader;
            var times = loader.TimesOn();
            FirstTime = times?.First ?? 0;
            LastTime = times?.Last ?? 0;

            // Sorted by path, so that an entity comes after the entities above it.
            var used = loader.Overview.Entities.Where(entity => entity.Columns.Any(column => ColumnNames.Contains(column.Name))).ToList();
            _indices = used.Select((entity, index) => (entity.Path, index)).ToDictionary(pair => pair.Path, pair => pair.index, StringComparer.Ordinal);
            Entities = used.Select(entity => new RrdReplayEntity(entity.Path, ParentIndexOf(entity.Path),
                HasColumn(entity, "Transform3D:"), HasColumn(entity, "Boxes3D:"))).ToList();
            if (!Entities.Any(entity => entity.HasPose || entity.HasBoxes))
                throw new InvalidDataException("The recording has neither poses nor boxes to replay.");
        }

        /// <summary>Sorted by path.</summary>
        internal IReadOnlyList<RrdReplayEntity> Entities { get; }

        /// <summary>The first time of the recording, also of data that is not replayed.</summary>
        internal long FirstTime { get; }

        internal long LastTime { get; }
        internal bool HasIndex => _loader.HasIndex;
        internal bool IsTruncated => _loader.IsTruncated;
        internal IReadOnlyList<string> Warnings => _loader.Warnings;

        /// <summary>Takes over the stream, which must support seeking.</summary>
        internal static RrdReplayReader Open(Stream file)
        {
            var loader = RrdDataLoader.Open(file);
            try
            {
                return new RrdReplayReader(loader);
            }
            catch
            {
                loader.Dispose();
                throw;
            }
        }

        public void Dispose() => _loader.Dispose();

        /// <summary>Returns all values at the time. ReadOn continues from there.</summary>
        internal List<RrdReplayChange> SeekTo(long time, CancellationToken token = default)
        {
            var values = new List<RrdReplayChange>();
            var query = _loader.ReadLatest(time, columns: ColumnNames, withCleared: true);
            for (var isComplete = false; !isComplete;)
            {
                var part = query.Next(token: token);
                foreach (var value in part.Results)
                    values.Add(new RrdReplayChange(_indices[value.EntityPath], ColumnOf(value.Column.Name), NumbersOf(value.Items), value.Age));
                isComplete = part.IsComplete;
            }
            _changes = _loader.ReadRange(time + 1, long.MaxValue, entities: _indices.Keys, columns: ColumnNames);
            _readUntil = time;
            return values;
        }

        /// <summary>Returns the next changes, sorted by time. All changes up to and including the time Until are read then.</summary>
        internal (List<RrdReplayChange> Changes, long Until) ReadOn(int maximumRows, CancellationToken token = default)
        {
            if (_changes == null) throw new InvalidOperationException("Call SeekTo first.");
            var part = _changes.Next(new RrdQueryLimits { MaximumResults = maximumRows }, token);
            var changes = new List<RrdReplayChange>();
            foreach (var row in part.Results)
                foreach (var column in row.Columns)
                    changes.Add(new RrdReplayChange(_indices[row.EntityPath], ColumnOf(column.Name), NumbersOf(row.ItemsOf(column)),
                        new RrdRowAge(false, row.Time, row.RowId)));
            // The next part can have more rows of the last time.
            if (part.IsComplete) _readUntil = long.MaxValue;
            else if (part.Results.Count > 0) _readUntil = part.Results[part.Results.Count - 1].Time - 1;
            return (changes, _readUntil);
        }

        private static bool HasColumn(RrdEntityOverview entity, string archetype)
            => entity.Columns.Any(column => column.Name.StartsWith(archetype, StringComparison.Ordinal) && ColumnNames.Contains(column.Name));

        private static RrdReplayColumn ColumnOf(string name) => (RrdReplayColumn)System.Array.IndexOf(ColumnNames, name);

        private int ParentIndexOf(string path)
        {
            for (var above = RrdLatestSearch.ParentOf(path); above != null; above = RrdLatestSearch.ParentOf(above))
                if (_indices.TryGetValue(above, out var index)) return index;
            return -1;
        }

        /// <summary>Returns the numbers of all instances. Instances with infinite or missing numbers cannot be shown, so there are none.</summary>
        private static float[] NumbersOf(IArrowArray items)
        {
            float[] numbers;
            switch (items)
            {
                case FixedSizeListArray vectors when vectors.Values is FloatArray values:
                    var size = ((FixedSizeListType)vectors.Data.DataType).ListSize;
                    numbers = values.Values.Slice(vectors.Data.Offset * size, vectors.Length * size).ToArray();
                    break;
                case UInt32Array colors:
                    numbers = new float[colors.Length * 4];
                    for (var i = 0; i < numbers.Length; i++) numbers[i] = (colors.Values[i / 4] >> (24 - i % 4 * 8) & 0xFF) / 255f;
                    break;
                case BooleanArray _:
                    numbers = new[] { RrdLatestSearch.IsRecursive(items) ? 1f : 0f };
                    break;
                default:
                    throw new InvalidDataException($"The poses or boxes of the recording have an unknown type: {items.Data.DataType.Name}.");
            }
            return numbers.All(number => !float.IsNaN(number) && !float.IsInfinity(number)) ? numbers : System.Array.Empty<float>();
        }
    }
}
