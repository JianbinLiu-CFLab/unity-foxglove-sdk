// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Reads the index at the end of a recording.

#nullable enable

using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Rerun.Common.V1Alpha1;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.Util;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>Where a chunk is and what the index says about it.</summary>
    internal sealed class RrdChunkEntry
    {
        internal RrdChunkEntry(string entityPath, RerunTuid chunkId, bool isStatic, long rowCount, long offset, long size)
        {
            EntityPath = entityPath;
            ChunkId = chunkId;
            IsStatic = isStatic;
            RowCount = rowCount;
            Offset = offset;
            Size = size;
        }

        internal string EntityPath { get; }
        internal RerunTuid ChunkId { get; }
        internal bool IsStatic { get; }
        internal long RowCount { get; }
        internal long Offset { get; }
        internal long Size { get; }
    }

    internal static class RrdFileIndex
    {
        /// <summary>Offset, size and checksum of one index.</summary>
        internal const int EntrySize = 20;

        /// <summary>The official library and this package write one.</summary>
        internal const int MaximumEntries = 64;

        /// <summary>Returns the number of index entries that end at the position, or 0 if there is no end mark.</summary>
        internal static uint EntriesAt(RrdMessageReader file, long position)
        {
            var tail = new byte[RrdConstants.StreamFooterStaticPartSize];
            file.ReadAt(position, tail, tail.Length);
            return tail.Take(8).SequenceEqual(new[] { (byte)'R', (byte)'R', (byte)'F', (byte)'2', (byte)'F', (byte)'O', (byte)'O', (byte)'T' })
                ? BinaryPrimitives.ReadUInt32LittleEndian(System.MemoryExtensions.AsSpan(tail, 8))
                : 0;
        }

        /// <summary>Returns the chunks of the first recording, or null if the file ends without an index.</summary>
        internal static List<RrdChunkEntry>? Read(RrdMessageReader file, ICollection<string> otherRecordings)
        {
            var tail = file.Length - RrdConstants.StreamFooterStaticPartSize;
            var count = tail < RrdConstants.StreamHeaderSize ? 0 : EntriesAt(file, tail);
            if (count == 0) return null;
            var start = tail - (long)count * EntrySize;
            if (count > MaximumEntries || start < RrdConstants.StreamHeaderSize) throw new InvalidDataException("The index is damaged.");

            var recordings = new List<(StoreId Store, List<RrdChunkEntry> Chunks)>();
            var end = 0L;
            for (var position = start; position < tail; position += EntrySize)
            {
                var entry = new byte[EntrySize];
                file.ReadAt(position, entry, EntrySize);
                var offset = BinaryPrimitives.ReadInt64LittleEndian(entry);
                var size = BinaryPrimitives.ReadInt64LittleEndian(System.MemoryExtensions.AsSpan(entry, 8));
                if (offset < end) throw new InvalidDataException("The index is damaged.");
                var content = file.ReadContent(offset, size, file.Options.MaximumFooterBytes);
                if (XxHash32.Compute(content, RrdConstants.StreamFooterCrcSeed)
                    != BinaryPrimitives.ReadUInt32LittleEndian(System.MemoryExtensions.AsSpan(entry, 16)))
                    throw new InvalidDataException("The index has a wrong checksum.");
                end = offset + size;
                var footer = RrdMessageReader.Decode(offset, () => RrdFooter.Parser.ParseFrom(content));
                recordings.AddRange(footer.Manifests.Where(manifest => manifest.StoreId?.Kind == StoreKind.Recording)
                    .Select(manifest => (manifest.StoreId, ChunksOf(file, manifest, offset))));
            }
            // In joined files, the last index only knows the chunks of the last file.
            if (end != start) throw new InvalidDataException("The index does not describe the whole file.");

            recordings.RemoveAll(recording => recording.Chunks.Count == 0);
            if (recordings.Count == 0) return new List<RrdChunkEntry>();
            var first = recordings.OrderBy(recording => recording.Chunks[0].Offset).First();
            foreach (var other in recordings.Where(recording => !recording.Store.Equals(first.Store)))
                otherRecordings.Add(other.Store.RecordingId);
            return recordings.Where(recording => recording.Store.Equals(first.Store)).SelectMany(recording => recording.Chunks)
                .OrderBy(chunk => chunk.Offset).ToList();
        }

        private static List<RrdChunkEntry> ChunksOf(RrdMessageReader file, RrdManifest manifest, long offset)
        {
            if (manifest.Data == null) throw RrdMessageReader.Damaged(offset);
            var table = file.ReadTable(manifest.Data.Payload, manifest.Data.Compression, manifest.Data.UncompressedSize, offset, _ => { });
            return RrdMessageReader.Decode(offset, () =>
            {
                var paths = table.Column<StringArray>("chunk_entity_path");
                var ids = RrdMessageReader.TuidsOf(table.Column<FixedSizeBinaryArray>("chunk_id"));
                var isStatic = table.Column<BooleanArray>("chunk_is_static");
                var rows = table.Column<UInt64Array>("chunk_num_rows");
                var offsets = table.Column<UInt64Array>("chunk_byte_offset");
                var sizes = table.Column<UInt64Array>("chunk_byte_size");
                return Enumerable.Range(0, table.RowCount).Select(i => new RrdChunkEntry(
                    RrdMessageReader.PathWithSlash(paths.GetString(i)), ids[i],
                    isStatic.GetValue(i)!.Value, checked((long)rows.GetValue(i)!.Value),
                    checked((long)offsets.GetValue(i)!.Value), checked((long)sizes.GetValue(i)!.Value)))
                    .OrderBy(entry => entry.Offset).ToList();
            });
        }
    }
}
