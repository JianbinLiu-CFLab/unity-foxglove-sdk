// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Finds the messages of a recording and decodes them. Both recording readers use it.

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Types;
using Google.Protobuf;
using K4os.Compression.LZ4;
using Rerun.Common.V1Alpha1;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>Position and size of the content of one message.</summary>
    internal readonly struct RrdMessagePlace
    {
        internal RrdMessagePlace(ulong kind, long offset, long size)
        {
            Kind = kind;
            Offset = offset;
            Size = size;
        }

        internal ulong Kind { get; }
        internal long Offset { get; }
        internal long Size { get; }
    }

    /// <summary>
    /// Reads messages from a file that may be cut, damaged or joined from several files. Throws InvalidDataException,
    /// NotSupportedException or RrdLimitException, apart from errors of the stream itself.
    /// </summary>
    internal sealed class RrdMessageReader : IDisposable
    {
        private const string ColumnsVersion = "0.1.3";
        internal const ulong LastMessageKind = 3;

        private readonly Stream _file;
        private readonly RrdReadOptions _options;
        private readonly byte[] _small = new byte[RrdConstants.MessageHeaderSize];
        private long _position;

        internal RrdMessageReader(Stream file, RrdReadOptions? options)
        {
            _file = file;
            _options = options ?? new RrdReadOptions();
            try
            {
                if (!StartsWithFileMark(0, out _)) throw new InvalidDataException("The file is not a Rerun recording.");
                ReadFileHeader();
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        internal RrdReadOptions Options => _options;
        internal long Length => _file.Length;
        internal bool IsTruncated { get; private set; }

        public void Dispose() => _file.Dispose();

        /// <summary>Finds the next message without reading its content.</summary>
        internal bool TryFindNext(out RrdMessagePlace place)
        {
            place = default;
            while (!IsTruncated && _position < Length)
            {
                if (StartsWithFileMark(_position, out var isComplete))
                {
                    // Recordings can be joined by writing one file after the other.
                    if (!isComplete) return StopAtCut();
                    ReadFileHeader();
                    continue;
                }

                if (Length - _position < RrdConstants.MessageHeaderSize) return StopAtCut();
                place = MessageAt(_position);
                var (kind, size, offset) = (place.Kind, (ulong)place.Size, place.Offset);
                if (kind > LastMessageKind)
                    throw new InvalidDataException($"The recording has an unknown message of kind {kind} at byte {_position}.");
                if (kind != RrdConstants.MsgKindEnd && size > (ulong)_options.MaximumMessageBytes)
                    throw TooLarge("message", size, _position, _options.MaximumMessageBytes);

                if (size > (ulong)(Length - offset)) return StopAtCut();
                _position = offset + (long)size;
                if (kind == RrdConstants.MsgKindEnd) SkipFooter(hasIndex: size > 0);
                return true;
            }
            return false;
        }

        /// <summary>Reads the start of a message. Nothing is checked, and a size above 2^63 is negative.</summary>
        internal RrdMessagePlace MessageAt(long position)
        {
            ReadAt(position, _small, RrdConstants.MessageHeaderSize);
            return new RrdMessagePlace(BinaryPrimitives.ReadUInt64LittleEndian(_small), position + RrdConstants.MessageHeaderSize,
                BinaryPrimitives.ReadInt64LittleEndian(_small.AsSpan(8)));
        }

        internal ArrowMsg ReadArrowMessage(long offset, long size)
        {
            var message = Decode(offset, () => ArrowMsg.Parser.ParseFrom(ReadContent(offset, size, _options.MaximumMessageBytes)));
            if (message.StoreId == null || message.ChunkId == null || !message.ChunkId.HasTimeNs || !message.ChunkId.HasInc)
                throw Damaged(offset);
            return message;
        }

        /// <summary>
        /// Finds the recording of a chunk without reading its data. Protobuf joins fields that occur more than once, so a
        /// message with a second recording is read as a whole.
        /// </summary>
        internal StoreId StoreOfChunk(long offset, long size)
            => Decode(offset, () => OnlyStoreOfChunk(offset, size)) ?? ReadArrowMessage(offset, size).StoreId;

        private StoreId? OnlyStoreOfChunk(long offset, long size)
        {
            // The start of a field has its number and its size or value, at most ten bytes each.
            const int partSize = 512, longestStart = 20;
            const uint storeTag = ArrowMsg.StoreIdFieldNumber << 3 | (uint)WireFormat.WireType.LengthDelimited;
            StoreId? store = null;
            var part = System.Array.Empty<byte>();
            var (partStart, partEnd) = (0L, 0L);
            for (var position = 0L; position < size;)
            {
                if (partEnd < size && position + longestStart > partEnd)
                {
                    part = ReadContent(offset + position, Math.Min(size - position, partSize), partSize);
                    (partStart, partEnd) = (position, position + part.Length);
                }

                var start = (int)(position - partStart);
                var input = new CodedInputStream(part, start, part.Length - start);
                var before = input.Position;
                var tag = input.ReadTag();
                var kind = WireFormat.GetTagWireType(tag);
                if (kind == WireFormat.WireType.StartGroup || kind == WireFormat.WireType.EndGroup) return null;
                if (kind != WireFormat.WireType.LengthDelimited) input.SkipLastField();
                var length = kind == WireFormat.WireType.LengthDelimited ? input.ReadLength() : 0;
                position += input.Position - before;
                if (length < 0 || length > size - position) return null;
                if (tag == storeTag)
                {
                    if (store != null || position + length > partEnd) return null;
                    store = StoreId.Parser.ParseFrom(part, (int)(position - partStart), length);
                }
                position += length;
            }
            return store;
        }

        internal RrdChunk DecodeChunk(ArrowMsg message, long offset)
        {
            if (message.Encoding != Rerun.LogMsg.V1Alpha1.Encoding.ArrowIpc) throw Damaged(offset);
            var table = ReadTable(message.Payload, message.Compression, message.UncompressedSize, offset, rowCount =>
            {
                if (rowCount > _options.MaximumRowsPerChunk)
                    throw new RrdLimitException(
                        $"The chunk at byte {offset} has {rowCount} rows, more rows than the limit of {_options.MaximumRowsPerChunk}.");
            });
            if (!table.Metadata.TryGetValue("rerun:entity_path", out var path)) throw Damaged(offset);
            table.Metadata.TryGetValue("sorbet:version", out var version);
            if (version != ColumnsVersion)
                throw new NotSupportedException(
                    $"The recording uses version {version ?? "(none)"} of the Rerun columns, and this package reads version "
                    + $"{ColumnsVersion}. Run 'rerun rrd migrate' on the file. Files of newer Rerun versions may still not be readable.");
            return Decode(offset, () => ChunkOf(message, path, table));
        }

        /// <summary>Decompresses and decodes one Arrow table.</summary>
        internal RrdArrowTable ReadTable(ByteString payload, Compression compression, ulong uncompressedSize, long offset,
            Action<int> checkRowCount)
        {
            var isCompressed = compression == Compression.Lz4;
            if (!isCompressed && compression != Compression.None) throw Damaged(offset);
            var size = UncompressedSizeOf(payload, compression, uncompressedSize);
            if (size > (ulong)_options.MaximumUncompressedBytes)
                throw TooLarge("table", size, offset, _options.MaximumUncompressedBytes);
            return Decode(offset, () =>
            {
                var bytes = payload.Memory;
                if (isCompressed)
                {
                    var plain = new byte[(int)size];
                    if (LZ4Codec.Decode(bytes.Span, plain) != plain.Length) throw new InvalidDataException("Wrong size after decompression.");
                    bytes = plain;
                }
                return RrdArrowTable.Decode(bytes, checkRowCount);
            });
        }

        internal static ulong UncompressedSizeOf(ByteString payload, Compression compression, ulong uncompressedSize)
            => compression == Compression.Lz4 ? uncompressedSize : (ulong)payload.Length;

        internal byte[] ReadContent(long offset, long size, long limit)
        {
            if (size < 0 || size > limit) throw TooLarge("message", (ulong)size, offset, limit);
            if (offset < 0 || offset > Length - size) throw Damaged(offset);
            var content = new byte[size];
            ReadAt(offset, content, content.Length);
            return content;
        }

        internal static T Decode<T>(long offset, Func<T> decode)
        {
            try
            {
                return decode();
            }
            catch (Exception exception) when (!(
                exception is RrdLimitException || exception is NotSupportedException || exception is OutOfMemoryException))
            {
                throw Damaged(offset, exception);
            }
        }

        internal static InvalidDataException Damaged(long offset, Exception? cause = null)
            => new InvalidDataException($"The recording is damaged at byte {offset}.", cause);

        private static RrdLimitException TooLarge(string what, ulong size, long offset, long limit)
            => new RrdLimitException($"The {what} at byte {offset} has {size} bytes, larger than the limit of {limit}.");

        private static RrdChunk ChunkOf(ArrowMsg message, string path, RrdArrowTable table)
        {
            RerunTuid[]? rowIds = null;
            var timelines = new List<RrdTimeColumn>();
            var columns = new List<RrdDataColumn>();
            var unsupported = new List<string>();
            foreach (var column in table.Columns)
            {
                switch (column.MetadataOf("rerun:kind"))
                {
                    case "control":
                        rowIds = TuidsOf((FixedSizeBinaryArray)column.Values!);
                        break;
                    case "index":
                        timelines.Add(TimesOf(column.MetadataOf("rerun:index_name") ?? column.Name, column.Values!));
                        break;
                    case "data" when !(column.Values is ListArray):
                        unsupported.Add(column.Name);
                        break;
                    case "data":
                        columns.Add(new RrdDataColumn(column.Name, column.MetadataOf("rerun:archetype"),
                            column.MetadataOf("rerun:component_type"), column.Values));
                        break;
                }
            }
            return new RrdChunk(message.StoreId.RecordingId, message.StoreId.ApplicationId?.Id ?? string.Empty,
                PathOf(path), new RerunTuid(message.ChunkId.TimeNs, message.ChunkId.Inc), timelines.Count == 0,
                rowIds ?? throw new InvalidDataException("The chunk has no row IDs."), timelines, columns, unsupported,
                message.Compression == Compression.Lz4 ? (long)message.UncompressedSize : message.Payload.Length);
        }

        /// <summary>The spelling of the official library, because this package writes a path as it was given.</summary>
        internal static string PathOf(string path) => "/" + RerunEntityPath.Canonical(path);

        internal static RerunTuid[] TuidsOf(FixedSizeBinaryArray values)
        {
            var tuids = new RerunTuid[values.Length];
            for (var i = 0; i < tuids.Length; i++)
            {
                var bytes = values.GetBytes(i);
                tuids[i] = new RerunTuid(BinaryPrimitives.ReadUInt64BigEndian(bytes), BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(8)));
            }
            return tuids;
        }

        internal static RerunTimelineKind KindOf(string timeline, IArrowArray values) => values.Data.DataType switch
        {
            Int64Type _ => RerunTimelineKind.Sequence,
            TimestampType type when type.Unit == TimeUnit.Nanosecond => RerunTimelineKind.TimestampNs,
            DurationType type when type.Unit == TimeUnit.Nanosecond => RerunTimelineKind.DurationNs,
            var type => throw new InvalidDataException($"Timeline {timeline} has the type {type.Name}.")
        };

        private static RrdTimeColumn TimesOf(string name, IArrowArray values)
        {
            var kind = KindOf(name, values);
            if (values.NullCount != 0) throw new InvalidDataException($"Timeline {name} has rows without a time.");
            return new RrdTimeColumn(name, kind, ((PrimitiveArray<long>)values).Values.ToArray());
        }

        private bool StopAtCut()
        {
            IsTruncated = true;
            if (_options.Strict) throw new InvalidDataException($"The recording ends inside a message, after byte {_position}.");
            return false;
        }

        /// <summary>Returns whether RRF0, RRF1 or RRF2 is at the position.</summary>
        private bool StartsWithFileMark(long position, out bool isComplete)
        {
            isComplete = Length - position >= RrdConstants.StreamHeaderSize;
            if (Length - position < 4) return false;
            ReadAt(position, _small, 4);
            return _small[0] == 'R' && _small[1] == 'R' && _small[2] == 'F' && _small[3] >= '0' && _small[3] <= '2';
        }

        private void ReadFileHeader()
        {
            if (Length - _position < RrdConstants.StreamHeaderSize) throw new InvalidDataException("The file is not a Rerun recording.");
            ReadAt(_position, _small, RrdConstants.StreamHeaderSize);
            const byte protobuf = 2;
            if (_small[3] != '2' || (_small[4] == 0 && _small[5] < 23) || _small[9] != protobuf)
                throw new NotSupportedException(
                    "The recording was written by a Rerun version before 0.23. Convert it with the Rerun version that wrote it.");
            _position += RrdConstants.StreamHeaderSize;
        }

        /// <summary>Skips the entries that point to the index. They follow the end message without a message header.</summary>
        private void SkipFooter(bool hasIndex)
        {
            for (var entries = 1; entries <= RrdFileIndex.MaximumEntries; entries++)
            {
                var tail = _position + entries * RrdFileIndex.EntrySize;
                if (Length - tail < RrdConstants.StreamFooterStaticPartSize) break;
                if (RrdFileIndex.EntriesAt(this, tail) != (uint)entries) continue;
                _position = tail + RrdConstants.StreamFooterStaticPartSize;
                return;
            }
            // Old files end without an index and without entries.
            if (_position == Length ? hasIndex : !StartsWithFileMark(_position, out _)) StopAtCut();
        }

        internal void ReadAt(long offset, byte[] target, int count)
        {
            _file.Position = offset;
            var read = 0;
            while (read < count)
            {
                var step = _file.Read(target, read, count - read);
                if (step <= 0) throw new EndOfStreamException($"The recording became shorter while it was read, at byte {offset}.");
                read += step;
            }
        }
    }
}
