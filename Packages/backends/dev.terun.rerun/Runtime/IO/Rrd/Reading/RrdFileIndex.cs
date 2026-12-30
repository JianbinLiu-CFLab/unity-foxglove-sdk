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

            var chunks = new List<RrdChunkEntry>();
            var bytesLeft = file.Options.MaximumUncompressedBytes;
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
                    if (manifest.Data == null) throw RrdMessageReader.Damaged(offset);
                    var bytes = RrdMessageReader.UncompressedSizeOf(
                        manifest.Data.Payload, manifest.Data.Compression, manifest.Data.UncompressedSize);
                    if (bytes > (ulong)bytesLeft)
                        throw new RrdLimitException($"The lists of the index at byte {offset} have more bytes together than the "
                            + $"limit of {file.Options.MaximumUncompressedBytes}.");
                    bytesLeft -= (long)bytes;
                    // Every chunk needs the start of a message before the index.
                    chunks.AddRange(ChunksOf(file, manifest.Data, offset, offset / RrdConstants.MessageHeaderSize - chunks.Count));
                }
            }
            // In joined files, the last index only knows the chunks of the last file.
            if (end != start) throw NotWhole();
            chunks.Sort((one, other) => one.Offset.CompareTo(other.Offset));
            return ChunksOfFirstRecording(file, chunks, end, otherRecordings);
        }

        /// <summary>
        /// Compares the lists with the start of every message, so a chunk that no list names is found without reading the
        /// whole file. The chunks are asked for their recording: Rerun 0.31.4 puts the chunks that follow a blueprint into
        /// the list of that blueprint.
        /// </summary>
        private static List<RrdChunkEntry> ChunksOfFirstRecording(
            RrdMessageReader file, List<RrdChunkEntry> chunks, long end, ICollection<string> otherRecordings)
        {
            var selected = new List<RrdChunkEntry>();
            StoreId? recording = null;
            var position = (long)RrdConstants.StreamHeaderSize;
            foreach (var chunk in chunks)
            {
                var start = chunk.Offset - RrdConstants.MessageHeaderSize;
                SkipOtherMessages(file, position, start);
                var message = file.MessageAt(start);
                if (message.Kind != RrdConstants.MsgKindArrowMsg || message.Size != chunk.Size || chunk.Size > end - chunk.Offset)
                    throw RrdMessageReader.Damaged(start);
                position = chunk.Offset + chunk.Size;

                var store = file.StoreOfChunk(chunk.Offset, chunk.Size);
                if (store.Kind != StoreKind.Recording) continue;
                recording ??= store;
                if (store.Equals(recording)) selected.Add(WithPathOfChunk(file, chunk));
                else otherRecordings.Add(store.RecordingId);
            }
            SkipOtherMessages(file, position, end);
            return selected;
        }

        /// <summary>
        /// Rerun 0.31.4 escapes characters above U+FFFF, like emojis, twice in the index: /a\u{1F600} is listed as /a\\u\{1F600\}.
        /// </summary>
        private static RrdChunkEntry WithPathOfChunk(RrdMessageReader file, RrdChunkEntry listed)
            => listed.EntityPath.Contains(@"\\u\{")
                ? new RrdChunkEntry(file.DecodeChunk(file.ReadArrowMessage(listed.Offset, listed.Size), listed.Offset).EntityPath,
                    listed.ChunkId, listed.IsStatic, listed.RowCount, listed.Offset, listed.Size, listed.Columns)
                : listed;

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

        private static IEnumerable<RrdChunkEntry> ChunksOf(RrdMessageReader file, DataframePart list, long offset, long maximumCount)
        {
            var table = file.ReadTable(list.Payload, list.Compression, list.UncompressedSize, offset, _ => { });
            if (table.RowCount > maximumCount) throw new InvalidDataException("The index lists more chunks than the file can hold.");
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
