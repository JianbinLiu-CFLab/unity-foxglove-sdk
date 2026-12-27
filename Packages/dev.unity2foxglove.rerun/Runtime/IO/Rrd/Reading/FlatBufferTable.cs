// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Reads the table descriptions of Apache Arrow with bounds checks.

#nullable enable

using System;
using System.Buffers.Binary;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// One table of a FlatBuffers message. Reading outside of the message throws an ArgumentException or an
    /// OverflowException. The code generated for Apache Arrow reads without checks, and a damaged file ends the process.
    /// </summary>
    internal readonly struct FlatBufferTable
    {
        private readonly ReadOnlyMemory<byte> _message;
        private readonly int _start;

        private FlatBufferTable(ReadOnlyMemory<byte> message, int start)
        {
            _message = message;
            _start = start;
        }

        internal static FlatBufferTable RootOf(ReadOnlyMemory<byte> message)
            => new FlatBufferTable(message, BinaryPrimitives.ReadInt32LittleEndian(message.Span));

        internal byte Byte(int field) => PlaceOf(field) is var place && place == 0 ? (byte)0 : At(place)[0];
        internal bool Bool(int field) => Byte(field) != 0;
        internal short Int16(int field) => PlaceOf(field) is var place && place == 0 ? (short)0 : BinaryPrimitives.ReadInt16LittleEndian(At(place));
        internal int Int32(int field) => PlaceOf(field) is var place && place == 0 ? 0 : BinaryPrimitives.ReadInt32LittleEndian(At(place));
        internal long Int64(int field) => PlaceOf(field) is var place && place == 0 ? 0 : BinaryPrimitives.ReadInt64LittleEndian(At(place));
        internal bool Has(int field) => PlaceOf(field) != 0;

        internal FlatBufferTable Table(int field)
        {
            var place = PlaceOf(field);
            if (place == 0) throw new ArgumentException($"Table field {field} is missing.");
            return new FlatBufferTable(_message, TargetOf(place));
        }

        internal string Text(int field)
        {
            if (!Has(field)) return string.Empty;
            var start = TargetOf(PlaceOf(field));
            return System.Text.Encoding.UTF8.GetString(At(start + 4).Slice(0, BinaryPrimitives.ReadInt32LittleEndian(At(start))));
        }

        /// <summary>Length of a list. The value is not checked, so nothing may be allocated for it.</summary>
        internal int Count(int field)
            => Has(field) ? BinaryPrimitives.ReadInt32LittleEndian(At(TargetOf(PlaceOf(field)))) : 0;

        internal FlatBufferTable TableAt(int field, int index)
            => new FlatBufferTable(_message, TargetOf(ItemPlace(field, index, 4)));

        /// <summary>Reads one of the two numbers of a list item. Arrow stores its lengths and offsets in such pairs.</summary>
        internal long PairValue(int field, int index, int part)
            => BinaryPrimitives.ReadInt64LittleEndian(At(checked(ItemPlace(field, index, 16) + part * 8)));

        internal long Int64At(int field, int index) => BinaryPrimitives.ReadInt64LittleEndian(At(ItemPlace(field, index, 8)));

        private int ItemPlace(int field, int index, int size)
        {
            if (index < 0 || index >= Count(field)) throw new ArgumentOutOfRangeException(nameof(index));
            return checked(TargetOf(PlaceOf(field)) + 4 + index * size);
        }

        private ReadOnlySpan<byte> At(int place) => _message.Span.Slice(place);

        private int TargetOf(int place) => checked(place + BinaryPrimitives.ReadInt32LittleEndian(At(place)));

        /// <summary>Returns 0 for a field that has its default value.</summary>
        private int PlaceOf(int field)
        {
            var layout = checked(_start - BinaryPrimitives.ReadInt32LittleEndian(At(_start)));
            var entry = 4 + field * 2;
            if (entry + 2 > BinaryPrimitives.ReadUInt16LittleEndian(At(layout))) return 0;
            var offset = BinaryPrimitives.ReadUInt16LittleEndian(At(checked(layout + entry)));
            return offset == 0 ? 0 : checked(_start + offset);
        }
    }
}
