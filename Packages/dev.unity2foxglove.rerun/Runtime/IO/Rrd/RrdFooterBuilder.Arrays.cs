// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd
// Purpose: Builds the Arrow columns of the footer.

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Types;

namespace Unity.RerunSDK.IO.Rrd
{
    internal sealed partial class RrdFooterBuilder
    {
        private static FixedSizeBinaryArray CreateChunkIdArray(IReadOnlyList<ChunkEntry> chunks)
        {
            var data = new byte[chunks.Count * 16];
            for (var i = 0; i < chunks.Count; i++)
            {
                BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(i * 16), chunks[i].ChunkId.TimeNs);
                BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(i * 16 + 8), chunks[i].ChunkId.Inc);
            }
            return new FixedSizeBinaryArray(new ArrayData(
                new FixedSizeBinaryType(16), chunks.Count, 0, 0,
                new[] { ValidityForRows(chunks.Count), new ArrowBuffer(data) }, null));
        }

        private static BooleanArray CreateBooleanArray(IReadOnlyList<ChunkEntry> chunks, Func<ChunkEntry, bool> valueOf)
        {
            var bits = BufferFor((chunks.Count + 7) / 8);
            for (var i = 0; i < chunks.Count; i++)
                if (valueOf(chunks[i])) bits[i / 8] |= (byte)(1 << (i % 8));
            return new BooleanArray(new ArrowBuffer(bits), ArrowBuffer.Empty, chunks.Count, 0, 0);
        }

        private static UInt64Array CreateUInt64Array(IReadOnlyList<ChunkEntry> chunks, Func<ChunkEntry, ulong> valueOf)
        {
            var data = BufferFor(chunks.Count * 8);
            var values = MemoryMarshal.Cast<byte, ulong>(data.AsSpan());
            for (var i = 0; i < chunks.Count; i++)
                values[i] = valueOf(chunks[i]);
            return new UInt64Array(new ArrowBuffer(data), ArrowBuffer.Empty, chunks.Count, 0, 0);
        }

        private static Int64Array CreateNullableInt64Array(IReadOnlyList<ChunkEntry> chunks, Func<ChunkEntry, long?> valueOf)
        {
            var data = BufferFor(chunks.Count * 8);
            var values = MemoryMarshal.Cast<byte, long>(data.AsSpan());
            var validity = BufferFor((chunks.Count + 7) / 8);
            var nulls = 0;
            for (var i = 0; i < chunks.Count; i++)
            {
                var value = valueOf(chunks[i]);
                values[i] = value.GetValueOrDefault();
                if (value.HasValue) validity[i / 8] |= (byte)(1 << (i % 8));
                else nulls++;
            }
            return new Int64Array(new ArrowBuffer(data), nulls > 0 ? new ArrowBuffer(validity) : ArrowBuffer.Empty,
                chunks.Count, nulls, 0);
        }

        private static StringArray CreateEntityPathArray(IReadOnlyList<ChunkEntry> chunks)
        {
            var utf8 = System.Text.Encoding.UTF8;
            var offsetData = BufferFor((chunks.Count + 1) * 4);
            var offsets = MemoryMarshal.Cast<byte, int>(offsetData.AsSpan());
            for (var i = 0; i < chunks.Count; i++)
                offsets[i + 1] = checked(offsets[i] + utf8.GetByteCount(chunks[i].EntityPath));
            var text = BufferFor(offsets[chunks.Count]);
            for (var i = 0; i < chunks.Count; i++)
                utf8.GetBytes(chunks[i].EntityPath, text.AsSpan(offsets[i]));
            return new StringArray(chunks.Count, new ArrowBuffer(offsetData), new ArrowBuffer(text), ArrowBuffer.Empty);
        }

        /// <summary>The size of a buffer is a multiple of 64 bytes, like in the buffers of the Arrow library.</summary>
        private static byte[] BufferFor(int bytes) => new byte[checked(bytes + 63) / 64 * 64];

        private static IArrowArray CreateEmptyArray(IArrowType type)
        {
            var emptyBuffer = new ArrowBuffer(new ReadOnlyMemory<byte>(System.Array.Empty<byte>()));

            if (type is StringType)
            {
                return ArrowArrayFactory.BuildArray(new ArrayData(
                    type,
                    0,
                    0,
                    0,
                    new[] { ValidityForRows(0), CreateOffsetsBuffer(0), emptyBuffer },
                    null));
            }

            if (type is ListType listType)
            {
                var child = CreateEmptyArray(listType.ValueDataType);
                return ArrowArrayFactory.BuildArray(new ArrayData(
                    type,
                    0,
                    0,
                    0,
                    new[] { ValidityForRows(0), CreateOffsetsBuffer(0) },
                    new[] { child.Data }));
            }

            if (type is FixedSizeListType fixedSizeListType)
            {
                var child = CreateEmptyArray(fixedSizeListType.ValueDataType);
                return ArrowArrayFactory.BuildArray(new ArrayData(
                    type,
                    0,
                    0,
                    0,
                    new[] { ValidityForRows(0) },
                    new[] { child.Data }));
            }

            return ArrowArrayFactory.BuildArray(new ArrayData(
                type,
                0,
                0,
                0,
                new[] { ValidityForRows(0), emptyBuffer },
                null));
        }

        private static ArrowBuffer CreateOffsetsBuffer(params int[] offsets)
        {
            var bytes = new byte[offsets.Length * 4];
            for (var i = 0; i < offsets.Length; i++)
                BitConverter.GetBytes(offsets[i]).CopyTo(bytes, i * 4);
            return new ArrowBuffer(new ReadOnlyMemory<byte>(bytes));
        }

        private static ArrowBuffer ValidityForRows(int rowCount)
        {
            var byteCount = (rowCount + 7) / 8;
            var bytes = new byte[byteCount];
            for (var i = 0; i < byteCount; i++)
                bytes[i] = 0xFF;
            if (rowCount % 8 != 0)
                bytes[byteCount - 1] &= (byte)((1 << (rowCount % 8)) - 1);
            return new ArrowBuffer(new ReadOnlyMemory<byte>(bytes));
        }
    }
}
