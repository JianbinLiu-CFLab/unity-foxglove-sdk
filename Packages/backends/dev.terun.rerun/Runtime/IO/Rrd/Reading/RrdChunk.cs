// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Holds one chunk that was read from a recording.

#nullable enable

using System.Collections.Generic;
using Apache.Arrow;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>Rows of one entity with the same columns.</summary>
    internal sealed class RrdChunk
    {
        internal RrdChunk(string recordingId, string applicationId, string entityPath, RerunTuid chunkId, bool isStatic,
            IReadOnlyList<RerunTuid> rowIds, IReadOnlyList<RrdTimeColumn> timelines, IReadOnlyList<RrdDataColumn> columns,
            IReadOnlyList<string> unsupportedColumns, long bytes)
        {
            RecordingId = recordingId;
            ApplicationId = applicationId;
            EntityPath = entityPath;
            ChunkId = chunkId;
            IsStatic = isStatic;
            RowIds = rowIds;
            Timelines = timelines;
            Columns = columns;
            UnsupportedColumns = unsupportedColumns;
            Bytes = bytes;
        }

        internal string RecordingId { get; }
        internal string ApplicationId { get; }

        /// <summary>Always starts with a slash.</summary>
        internal string EntityPath { get; }

        internal RerunTuid ChunkId { get; }
        internal bool IsStatic { get; }
        internal int RowCount => RowIds.Count;
        internal IReadOnlyList<RerunTuid> RowIds { get; }
        internal IReadOnlyList<RrdTimeColumn> Timelines { get; }
        internal IReadOnlyList<RrdDataColumn> Columns { get; }

        /// <summary>Names of the columns whose Arrow type this package does not read.</summary>
        internal IReadOnlyList<string> UnsupportedColumns { get; }

        /// <summary>Size after decompression. The columns keep all of it in memory.</summary>
        internal long Bytes { get; }
    }

    /// <summary>The time of every row on one timeline.</summary>
    internal sealed class RrdTimeColumn
    {
        internal RrdTimeColumn(string name, RerunTimelineKind kind, long[] values)
        {
            Name = name;
            Kind = kind;
            Values = values;
        }

        internal string Name { get; }
        internal RerunTimelineKind Kind { get; }
        internal long[] Values { get; }
    }

    /// <summary>One component of every row.</summary>
    internal sealed class RrdDataColumn
    {
        internal RrdDataColumn(string name, string? archetype, string? componentType, IArrowArray values)
        {
            Name = name;
            Archetype = archetype;
            ComponentType = componentType;
            Values = values;
        }

        /// <summary>For example Points3D:positions.</summary>
        internal string Name { get; }
        internal string? Archetype { get; }
        internal string? ComponentType { get; }

        /// <summary>One list per row. A null list means that the row does not change this component.</summary>
        internal IArrowArray Values { get; }
    }
}
