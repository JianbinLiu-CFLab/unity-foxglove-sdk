// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Describes a chunk without reading it.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>Where a chunk is and what the index says about it.</summary>
    internal sealed class RrdChunkEntry
    {
        internal RrdChunkEntry(string entityPath, RerunTuid chunkId, bool isStatic, long rowCount, long offset, long size,
            IReadOnlyList<RrdColumnEntry> columns)
        {
            EntityPath = entityPath;
            ChunkId = chunkId;
            IsStatic = isStatic;
            RowCount = rowCount;
            Offset = offset;
            Size = size;
            Columns = columns;
        }

        internal string EntityPath { get; }
        internal RerunTuid ChunkId { get; }
        internal bool IsStatic { get; }
        internal long RowCount { get; }
        internal long Offset { get; }
        internal long Size { get; }

        /// <summary>The columns that have at least one value.</summary>
        internal IReadOnlyList<RrdColumnEntry> Columns { get; }

        /// <summary>Describes a chunk that was read, for files without an index.</summary>
        internal static RrdChunkEntry Of(RrdChunk chunk, long offset, long size)
        {
            var columns = chunk.Columns.Select(column => Describe(chunk, column)).Where(column => column != null).Select(column => column!)
                .Concat(chunk.UnsupportedColumns.Select(name => new RrdColumnEntry(name, null, null, chunk.IsStatic, chunk.RowCount,
                    RangesOf(chunk, _ => true)))).ToList();
            return new RrdChunkEntry(chunk.EntityPath, chunk.ChunkId, chunk.IsStatic, chunk.RowCount, offset, size, columns);
        }

        private static RrdColumnEntry? Describe(RrdChunk chunk, RrdDataColumn column)
        {
            var rows = column.Values.Length - column.Values.NullCount;
            return rows == 0 ? null : new RrdColumnEntry(column.Name, column.Archetype, column.ComponentType, chunk.IsStatic,
                chunk.IsStatic ? chunk.RowCount : rows, RangesOf(chunk, row => !column.Values.IsNull(row)));
        }

        private static RrdTimeRange[] RangesOf(RrdChunk chunk, Func<int, bool> hasValue)
            => chunk.RowCount == 0 ? Array.Empty<RrdTimeRange>() : chunk.Timelines.Select(timeline =>
            {
                var times = timeline.Values.Where((_, row) => hasValue(row)).ToList();
                return new RrdTimeRange(timeline.Name, timeline.Kind, times.Min(), times.Max());
            }).ToArray();
    }

    /// <summary>What the index says about one component of a chunk or of an entity.</summary>
    internal sealed class RrdColumnEntry
    {
        internal RrdColumnEntry(string name, string? archetype, string? componentType, bool isStatic, long rowCount,
            IReadOnlyList<RrdTimeRange> times)
        {
            Name = name;
            Archetype = archetype;
            ComponentType = componentType;
            IsStatic = isStatic;
            RowCount = rowCount;
            Times = times;
        }

        /// <summary>For example Points3D:positions.</summary>
        internal string Name { get; }
        internal string? Archetype { get; }
        internal string? ComponentType { get; }
        internal bool IsStatic { get; }

        /// <summary>Rows with a value. For static columns, all rows of their chunks.</summary>
        internal long RowCount { get; }

        /// <summary>The first and last time of a value on every timeline. Empty for static columns.</summary>
        internal IReadOnlyList<RrdTimeRange> Times { get; }

        internal RrdTimeRange? TimesOn(string timeline)
        {
            foreach (var range in Times)
                if (range.Timeline == timeline) return range;
            return null;
        }
    }

    /// <summary>First and last time on one timeline. Both belong to the range.</summary>
    internal readonly struct RrdTimeRange
    {
        internal RrdTimeRange(string timeline, RerunTimelineKind kind, long first, long last)
        {
            Timeline = timeline;
            Kind = kind;
            First = first;
            Last = last;
        }

        internal string Timeline { get; }
        internal RerunTimelineKind Kind { get; }
        internal long First { get; }
        internal long Last { get; }

        /// <summary>One range per timeline that contains all given ranges, sorted by name.</summary>
        internal static List<RrdTimeRange> Joined(IEnumerable<RrdTimeRange> ranges)
            => ranges.GroupBy(range => range.Timeline, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new RrdTimeRange(group.Key, group.First().Kind, group.Min(range => range.First), group.Max(range => range.Last)))
                .ToList();
    }
}
