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
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.Util;

namespace Unity.RerunSDK.IO.Rrd
{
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

            var chunks = new List<(StoreId Store, RrdChunkEntry Chunk)>();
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
                foreach (var manifest in footer.Manifests)
                {
                    if (manifest.StoreId == null) throw RrdMessageReader.Damaged(offset);
                    chunks.AddRange(ChunksOf(file, manifest, offset).Select(chunk => (manifest.StoreId, chunk)));
                }
            }
            // In joined files, the last index only knows the chunks of the last file.
            if (end != start) throw NotWhole();
            chunks.Sort((one, other) => one.Chunk.Offset.CompareTo(other.Chunk.Offset));
            CheckGaps(file, chunks.Select(item => item.Chunk), end);

            // Rerun 0.31.4 puts the chunks that follow a blueprint into the list of that blueprint, so the chunks are asked.
            if (chunks.Any(item => !item.Store.Equals(chunks[0].Store)))
                chunks = chunks.Select(item => (file.StoreOfChunk(item.Chunk.Offset, item.Chunk.Size), item.Chunk)).ToList();

            var recordings = chunks.Where(item => item.Store.Kind == StoreKind.Recording).ToList();
            foreach (var other in recordings.Where(item => !item.Store.Equals(recordings[0].Store)))
                otherRecordings.Add(other.Store.RecordingId);
            return recordings.Where(item => item.Store.Equals(recordings[0].Store)).Select(item => item.Chunk).ToList();
        }

        /// <summary>
        /// Looks at the messages between the listed chunks, so a chunk that no list names is found without reading the
        /// whole file.
        /// </summary>
        private static void CheckGaps(RrdMessageReader file, IEnumerable<RrdChunkEntry> chunks, long end)
        {
            var position = (long)RrdConstants.StreamHeaderSize;
            foreach (var chunk in chunks)
            {
                if (chunk.Size > end - chunk.Offset) throw RrdMessageReader.Damaged(chunk.Offset);
                SkipOtherMessages(file, position, chunk.Offset - RrdConstants.MessageHeaderSize);
                position = chunk.Offset + chunk.Size;
            }
            SkipOtherMessages(file, position, end);
        }

        private static void SkipOtherMessages(RrdMessageReader file, long position, long end)
        {
            while (position < end)
            {
                var message = file.MessageAt(position);
                if (message.Kind == RrdConstants.MsgKindArrowMsg) throw NotWhole();
                if (message.Kind > RrdMessageReader.LastMessageKind || message.Size < 0 || message.Size > end - message.Offset)
                    throw RrdMessageReader.Damaged(position);
                position = message.Offset + message.Size;
            }
            if (position != end) throw RrdMessageReader.Damaged(position);
        }

        private static InvalidDataException NotWhole() => new InvalidDataException("The index does not describe the whole file.");

        private static IEnumerable<RrdChunkEntry> ChunksOf(RrdMessageReader file, RrdManifest manifest, long offset)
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
                var components = IndexedComponent.AllOf(table);
                return Enumerable.Range(0, table.RowCount).Select(i => new RrdChunkEntry(
                    RrdMessageReader.PathOf(paths.GetString(i)), ids[i],
                    isStatic.GetValue(i)!.Value, checked((long)rows.GetValue(i)!.Value),
                    checked((long)offsets.GetValue(i)!.Value), checked((long)sizes.GetValue(i)!.Value),
                    components.Select(component => component.EntryAt(i, checked((long)rows.GetValue(i)!.Value)))
                        .Where(entry => entry != null).Select(entry => entry!).ToArray())).ToList();
            });
        }

        /// <summary>The columns of the index about one component. Every row of the index is one chunk.</summary>
        private sealed class IndexedComponent
        {
            private readonly RrdArrowColumn _names;
            private readonly BooleanArray? _isStatic;
            private readonly List<(string Name, RerunTimelineKind Kind, PrimitiveArray<long> First, PrimitiveArray<long> Last, UInt64Array Rows)>
                _timelines = new List<(string, RerunTimelineKind, PrimitiveArray<long>, PrimitiveArray<long>, UInt64Array)>();

            private IndexedComponent(IEnumerable<RrdArrowColumn> columns)
            {
                foreach (var timeline in columns.GroupBy(column => column.MetadataOf("rerun:index")))
                {
                    // The names end with :start, :end, :num_rows or :has_static_data.
                    var parts = timeline.ToDictionary(column => column.Name.Substring(column.Name.LastIndexOf(':') + 1));
                    if (timeline.Key == null) throw new InvalidDataException("A column of the index has no timeline.");
                    if (timeline.Key == "rerun:static") _isStatic = (BooleanArray)parts["has_static_data"].Values!;
                    else
                        _timelines.Add((timeline.Key, RrdMessageReader.KindOf(timeline.Key, parts["start"].Values!),
                            (PrimitiveArray<long>)parts["start"].Values!, (PrimitiveArray<long>)parts["end"].Values!,
                            (UInt64Array)parts["num_rows"].Values!));
                }
                _names = columns.First();
            }

            internal static List<IndexedComponent> AllOf(RrdArrowTable table)
                => table.Columns.Where(column => column.MetadataOf("rerun:component") != null)
                    .GroupBy(column => column.MetadataOf("rerun:component")).Select(columns => new IndexedComponent(columns)).ToList();

            /// <summary>Returns null if the chunk has no value of this component.</summary>
            internal RrdColumnEntry? EntryAt(int chunk, long rowsOfChunk)
            {
                var isStatic = _isStatic?.GetValue(chunk) == true;
                var times = _timelines.Where(timeline => !isStatic && timeline.Rows.GetValue(chunk) > 0).ToList();
                if (!isStatic && times.Count == 0) return null;
                return new RrdColumnEntry(_names.MetadataOf("rerun:component")!, _names.MetadataOf("rerun:archetype"),
                    _names.MetadataOf("rerun:component_type"), isStatic,
                    isStatic ? rowsOfChunk : checked((long)times[0].Rows.GetValue(chunk)!.Value),
                    times.Select(timeline => new RrdTimeRange(timeline.Name, timeline.Kind,
                        timeline.First.GetValue(chunk)!.Value, timeline.Last.GetValue(chunk)!.Value)).ToArray());
            }
        }
    }
}
