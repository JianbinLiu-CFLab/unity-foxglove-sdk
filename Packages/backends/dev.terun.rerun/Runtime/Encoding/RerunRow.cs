// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Encoding
// Purpose: Carries one row that is not serialized yet, so that a file can store several rows together.

#nullable enable

using System.Buffers.Binary;
using System.Collections.Generic;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Unity.RerunSDK.Core;

namespace Unity.RerunSDK.Encoding
{
    /// <summary>One row of one entity. Its columns are complete; only the file format is missing.</summary>
    internal sealed class RerunRow
    {
        /// <summary>Larger rows are written on their own. Copying them would cost more than it saves.</summary>
        internal const long MaximumBytes = 64 * 1024;

        /// <summary>About the size of the column descriptions that every chunk repeats, without long names.</summary>
        private const long DescriptionBytes = 2048;

        internal RerunRow(string recordingId, string applicationId, string entityPath, RerunTuid chunkId,
            RecordBatch columns, IReadOnlyList<RerunTimelineEntry> timelines)
        {
            RecordingId = recordingId;
            ApplicationId = applicationId;
            EntityPath = entityPath;
            ChunkId = chunkId;
            Columns = columns;
            Timelines = timelines;
            var rowId = ((FixedSizeBinaryArray)columns.Column(0)).GetBytes(0);
            RowId = new RerunTuid(
                BinaryPrimitives.ReadUInt64BigEndian(rowId), BinaryPrimitives.ReadUInt64BigEndian(rowId.Slice(8)));
            Bytes = DescriptionBytes + 2L * entityPath.Length;
            foreach (var timeline in timelines) Bytes += 2L * timeline.Name.Length;
            for (var i = 0; i < columns.ColumnCount; i++)
                Bytes += SizeOf(columns.Column(i).Data);
        }

        internal string RecordingId { get; }
        internal string ApplicationId { get; }
        internal string EntityPath { get; }
        internal RerunTuid RowId { get; }
        internal RerunTuid ChunkId { get; }
        internal RecordBatch Columns { get; }
        internal IReadOnlyList<RerunTimelineEntry> Timelines { get; }
        internal long Bytes { get; }

        private static long SizeOf(ArrayData data)
        {
            long bytes = 0;
            foreach (var buffer in data.Buffers) bytes += buffer.Length;
            if (data.Children != null)
                foreach (var child in data.Children) bytes += SizeOf(child);
            return bytes;
        }
    }
}
