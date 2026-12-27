// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Query
// Purpose: Lists what a recording contains.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>Timelines, entities and columns of a recording, taken from its index.</summary>
    internal sealed class RrdOverview
    {
        internal RrdOverview(IReadOnlyList<RrdChunkEntry> chunks)
        {
            Entities = chunks.GroupBy(chunk => chunk.EntityPath, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new RrdEntityOverview(group.Key, group.SelectMany(chunk => chunk.Columns))).ToList();
            Timelines = RrdTimeRange.Joined(Entities.SelectMany(entity => entity.Columns).SelectMany(column => column.Times));
        }

        /// <summary>First and last time of every timeline, sorted by name.</summary>
        internal IReadOnlyList<RrdTimeRange> Timelines { get; }

        /// <summary>Sorted by path.</summary>
        internal IReadOnlyList<RrdEntityOverview> Entities { get; }
    }

    internal sealed class RrdEntityOverview
    {
        internal RrdEntityOverview(string path, IEnumerable<RrdColumnEntry> columns)
        {
            Path = path;
            Columns = columns.GroupBy(column => (column.Name, column.IsStatic))
                .OrderBy(group => group.Key.Name, StringComparer.Ordinal).ThenBy(group => group.Key.IsStatic)
                .Select(group => new RrdColumnEntry(group.Key.Name, group.First().Archetype, group.First().ComponentType, group.Key.IsStatic,
                    group.Sum(column => column.RowCount), RrdTimeRange.Joined(group.SelectMany(column => column.Times)))).ToList();
        }

        internal string Path { get; }

        /// <summary>Sorted by name. A column with static and timed values is listed twice.</summary>
        internal IReadOnlyList<RrdColumnEntry> Columns { get; }
    }
}
