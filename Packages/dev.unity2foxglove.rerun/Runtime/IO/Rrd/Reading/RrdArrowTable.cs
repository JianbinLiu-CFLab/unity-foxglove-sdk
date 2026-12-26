// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Decodes one table in the Apache Arrow stream format.

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Apache.Arrow;
using Apache.Arrow.Types;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>One column. Values is null if this package does not read its type.</summary>
    internal sealed class RrdArrowColumn
    {
        internal RrdArrowColumn(string name, IReadOnlyDictionary<string, string> metadata, IArrowArray? values)
        {
            Name = name;
            Metadata = metadata;
            Values = values;
        }

        internal string Name { get; }
        internal IReadOnlyDictionary<string, string> Metadata { get; }
        internal IArrowArray? Values { get; }

        internal string? MetadataOf(string key) => Metadata.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>
    /// A table that was checked completely: reading any value of its columns cannot leave their buffers. The columns
    /// point into the given bytes. Damaged input leads to an exception of any type.
    /// </summary>
    internal sealed class RrdArrowTable
    {
        // Numbers of the types and messages in Schema.fbs and Message.fbs of Apache Arrow.
        private const int SchemaMessage = 1, DictionaryMessage = 2, TableMessage = 3;
        private const int NullKind = 1, IntKind = 2, FloatKind = 3, BinaryKind = 4, TextKind = 5, BoolKind = 6, DecimalKind = 7,
            DateKind = 8, TimeKind = 9, TimestampKind = 10, IntervalKind = 11, ListKind = 12, StructKind = 13,
            UnionKind = 14, FixedBinaryKind = 15, FixedListKind = 16, MapKind = 17, DurationKind = 18, LargeBinaryKind = 19,
            LargeTextKind = 20, LargeListKind = 21, RunsKind = 22, BinaryViewKind = 23, TextViewKind = 24, ListViewKind = 25,
            LargeListViewKind = 26;

        private const int MaximumDepth = 32;
        private const int MaximumFields = 1_000_000;
        private const int BytesPerText = 8;
        private const int MinimumTextLimit = 64 * 1024 * 1024;

        private readonly Dictionary<string, RrdArrowColumn> _byName;

        private RrdArrowTable(int rowCount, IReadOnlyDictionary<string, string> metadata, IReadOnlyList<RrdArrowColumn> columns)
        {
            RowCount = rowCount;
            Metadata = metadata;
            Columns = columns;
            _byName = new Dictionary<string, RrdArrowColumn>(StringComparer.Ordinal);
            foreach (var column in columns) _byName[column.Name] = column;
        }

        internal int RowCount { get; }
        internal IReadOnlyDictionary<string, string> Metadata { get; }
        internal IReadOnlyList<RrdArrowColumn> Columns { get; }

        internal T Column<T>(string name) where T : class, IArrowArray
            => _byName.TryGetValue(name, out var column) && column.Values is T values
                ? values : throw new InvalidDataException($"The table has no column {name} of the expected type.");

        internal static RrdArrowTable Decode(ReadOnlyMemory<byte> bytes, Action<int> checkRowCount)
        {
            FlatBufferTable? schema = null;
            RrdArrowTable? table = null;
            var position = 0;
            while (TryReadMessage(bytes, ref position, out var kind, out var header, out var body))
            {
                if (kind == SchemaMessage && schema == null) schema = header;
                else if (kind == TableMessage && table == null && schema != null)
                    table = new Decoder(header, body, Math.Max(bytes.Length, MinimumTextLimit)).ReadTable(schema.Value, checkRowCount);
                else if (kind != DictionaryMessage || schema == null)
                    throw new InvalidDataException($"Unexpected Arrow message of kind {kind}.");
            }
            return table ?? throw new InvalidDataException("There is no table.");
        }

        private static bool TryReadMessage(ReadOnlyMemory<byte> bytes, ref int position,
            out int kind, out FlatBufferTable header, out ReadOnlyMemory<byte> body)
        {
            const int newMessageMark = -1;
            kind = 0;
            header = default;
            body = default;
            if (position == bytes.Length) return false;
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.Span.Slice(position));
            position += 4;
            if (size == newMessageMark)
            {
                size = BinaryPrimitives.ReadInt32LittleEndian(bytes.Span.Slice(position));
                position += 4;
            }
            if (size == 0) return false;

            var message = FlatBufferTable.RootOf(bytes.Slice(position, size));
            position += size;
            kind = message.Byte(1);
            header = message.Table(2);
            body = bytes.Slice(position, checked((int)message.Int64(3)));
            position += body.Length;
            return true;
        }

        /// <summary>Takes the row counts and buffers of a table message in the order of the columns and their children.</summary>
        private sealed class Decoder
        {
            private readonly FlatBufferTable _table;
            private readonly ReadOnlyMemory<byte> _body;
            private readonly long _textLimit;
            private int _nextNode;
            private int _nextBuffer;
            private int _nextBufferList;
            private long _bufferBytes;
            private long _textBytes;

            internal Decoder(FlatBufferTable table, ReadOnlyMemory<byte> body, long textLimit)
            {
                _table = table;
                _body = body;
                _textLimit = textLimit;
            }

            /// <summary>Many columns can point to the same bytes, so a small file can describe more text than fits into memory.</summary>
            private string TextOf(FlatBufferTable owner, int field)
            {
                _textBytes += BytesPerText + (long)owner.Count(field);
                if (_textBytes > _textLimit)
                    throw new RrdLimitException($"The names in a table have more text than the limit of {_textLimit} bytes.");
                return owner.Text(field);
            }

            private Dictionary<string, string> TextPairs(FlatBufferTable owner, int field)
            {
                var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var i = 0; i < owner.Count(field); i++) pairs[TextOf(owner.TableAt(field, i), 0)] = TextOf(owner.TableAt(field, i), 1);
                return pairs;
            }

            internal RrdArrowTable ReadTable(FlatBufferTable schema, Action<int> checkRowCount)
            {
                const int compression = 3;
                if (schema.Int16(0) != 0 || _table.Has(compression))
                    throw new InvalidDataException("Big-endian and compressed Arrow buffers are not supported.");
                var rowCount = checked((int)_table.Int64(0));
                Require(rowCount >= 0);
                checkRowCount(rowCount);
                var columns = new List<RrdArrowColumn>();
                for (var i = 0; i < schema.Count(1); i++)
                {
                    var field = schema.TableAt(1, i);
                    var values = ReadColumn(field, 0, out _);
                    Require(values == null || values.Length == rowCount);
                    columns.Add(new RrdArrowColumn(TextOf(field, 0), TextPairs(field, 6), values == null ? null : ArrowArrayFactory.BuildArray(values)));
                }
                return new RrdArrowTable(rowCount, TextPairs(schema, 2), columns);
            }

            /// <summary>Returns null for a type that is not supported. Its buffers are skipped.</summary>
            private ArrayData? ReadColumn(FlatBufferTable field, int depth, out Field? description)
            {
                Require(depth < MaximumDepth && _nextNode < MaximumFields);
                var kind = field.Byte(2);
                var type = field.Table(3);
                var length = checked((int)_table.PairValue(1, _nextNode, 0));
                var nullCount = checked((int)_table.PairValue(1, _nextNode, 1));
                _nextNode++;
                Require(length >= 0);

                description = null;
                const int dictionary = 4;
                if (field.Has(dictionary))
                {
                    // The table only has the numbers of the values. The values are in another message.
                    _nextBuffer += 2;
                    return null;
                }

                var count = BufferCount(kind, type);
                Require(count >= 0);
                var isKnown = kind <= LargeListKind;
                if (!isKnown) _nextBuffer = checked(_nextBuffer + count);
                var buffers = new ArrowBuffer[isKnown ? count : 0];
                for (var i = 0; i < buffers.Length; i++, _nextBuffer++) buffers[i] = NextBuffer();

                var children = new List<ArrayData?>();
                var childFields = new List<Field?>();
                for (var i = 0; i < field.Count(5); i++)
                {
                    children.Add(ReadColumn(field.TableAt(5, i), depth + 1, out var child));
                    childFields.Add(child);
                }

                if (children.Contains(null)) return null;
                var arrowType = TypeOf(kind, type, childFields!);
                if (arrowType == null) return null;
                description = new Field(TextOf(field, 0), arrowType, field.Bool(1));
                var data = new ArrayData(arrowType, length, nullCount, 0, buffers, children.Select(child => child!).ToArray());
                CheckBuffers(data);
                return data;
            }

            /// <summary>Every buffer has its own bytes, so the columns together cannot need more memory than the table.</summary>
            private ArrowBuffer NextBuffer()
            {
                var bytes = _body.Slice(
                    checked((int)_table.PairValue(2, _nextBuffer, 0)), checked((int)_table.PairValue(2, _nextBuffer, 1)));
                _bufferBytes += bytes.Length;
                Require(_bufferBytes <= _body.Length);
                return new ArrowBuffer(bytes);
            }

            private int BufferCount(int kind, FlatBufferTable type) => kind switch
            {
                NullKind or RunsKind => 0,
                BinaryKind or TextKind or LargeBinaryKind or LargeTextKind => 3,
                IntKind or FloatKind or BoolKind or DecimalKind or DateKind or TimeKind or TimestampKind or IntervalKind
                    or FixedBinaryKind or DurationKind or ListKind or LargeListKind or MapKind => 2,
                StructKind or FixedListKind => 1,
                // Sparse unions have a list of types, dense unions also have offsets.
                UnionKind => type.Int16(0) == 0 ? 1 : 2,
                ListViewKind or LargeListViewKind => 3,
                // The table has a list that tells how many buffers with values follow.
                BinaryViewKind or TextViewKind => checked(2 + (int)_table.Int64At(4, _nextBufferList++)),
                _ => throw new NotSupportedException($"The recording has a column of Arrow type {kind}, which this package cannot read.")
            };

            private IArrowType? TypeOf(int kind, FlatBufferTable type, List<Field> children) => kind switch
            {
                IntKind => (type.Int32(0), type.Bool(1)) switch
                {
                    (8, true) => Int8Type.Default,
                    (8, false) => UInt8Type.Default,
                    (16, true) => Int16Type.Default,
                    (16, false) => UInt16Type.Default,
                    (32, true) => Int32Type.Default,
                    (32, false) => UInt32Type.Default,
                    (64, true) => Int64Type.Default,
                    (64, false) => UInt64Type.Default,
                    _ => null
                },
                FloatKind => type.Int16(0) switch { 1 => FloatType.Default, 2 => DoubleType.Default, _ => null },
                BinaryKind => BinaryType.Default,
                TextKind => StringType.Default,
                BoolKind => BooleanType.Default,
                TimestampKind => new TimestampType(UnitOf(type), type.Has(1) ? TextOf(type, 1) : null),
                DurationKind => DurationType.FromTimeUnit(UnitOf(type)),
                FixedBinaryKind => new FixedSizeBinaryType(type.Int32(0)),
                ListKind when children.Count == 1 => new ListType(children[0]),
                FixedListKind when children.Count == 1 => new FixedSizeListType(children[0], type.Int32(0)),
                StructKind => new StructType(children),
                _ => null
            };

            private static TimeUnit UnitOf(FlatBufferTable type)
            {
                var unit = type.Int16(0);
                Require(unit >= 0 && unit <= 3);
                return (TimeUnit)unit;
            }

            private static void CheckBuffers(ArrayData data)
            {
                var hasNullFlags = data.Buffers[0].Length > 0;
                Require(hasNullFlags ? data.Buffers[0].Length >= (data.Length + 7L) / 8
                    && data.NullCount == data.Length - BitUtility.CountBits(data.Buffers[0].Span, 0, data.Length) : data.NullCount == 0);
                switch (data.DataType)
                {
                    case ListType _:
                        CheckOffsets(data, data.Children[0].Length);
                        break;
                    case StringType _:
                    case BinaryType _:
                        CheckOffsets(data, data.Buffers[2].Length);
                        break;
                    case FixedSizeListType list:
                        Require(list.ListSize > 0 && data.Children[0].Length >= (long)data.Length * list.ListSize);
                        break;
                    case StructType _:
                        foreach (var child in data.Children) Require(child.Length >= data.Length);
                        break;
                    case BooleanType _:
                        Require(data.Buffers[1].Length >= (data.Length + 7L) / 8);
                        break;
                    case FixedSizeBinaryType binary:
                        // The number of bits is larger than an int for wide values.
                        Require(binary.ByteWidth > 0 && data.Buffers[1].Length >= (long)data.Length * binary.ByteWidth);
                        break;
                    case FixedWidthType type:
                        Require(type.BitWidth > 0 && data.Buffers[1].Length >= data.Length * (type.BitWidth / 8L));
                        break;
                }
            }

            private static void CheckOffsets(ArrayData data, int available)
            {
                // An empty column may leave the offsets out.
                if (data.Length == 0 && data.Buffers[1].Length == 0) return;
                var previous = 0;
                foreach (var offset in MemoryMarshal.Cast<byte, int>(data.Buffers[1].Span).Slice(0, checked(data.Length + 1)))
                {
                    Require(offset >= previous);
                    previous = offset;
                }
                Require(previous <= available);
            }

            private static void Require(bool isValid)
            {
                if (!isValid) throw new InvalidDataException("The parts of the table do not fit together.");
            }
        }
    }
}
