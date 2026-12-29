// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd
// Purpose: Builds the Arrow columns of the footer.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Types;

namespace Unity.RerunSDK.IO.Rrd
{
    internal sealed partial class RrdFooterBuilder
    {
        private static FixedSizeBinaryArray CreateFixedSizeBinaryArray(int width, IEnumerable<byte[]> values)
        {
            var rows = values.ToList();
            var data = new byte[rows.Count * width];
            for (var i = 0; i < rows.Count; i++)
                Buffer.BlockCopy(rows[i], 0, data, i * width, width);

            return new FixedSizeBinaryArray(new ArrayData(
                new FixedSizeBinaryType(width),
                rows.Count,
                0,
                0,
                new[] { ValidityForRows(rows.Count), new ArrowBuffer(new ReadOnlyMemory<byte>(data)) },
                null));
        }

        private static BooleanArray CreateBooleanArray(IEnumerable<bool> values)
        {
            var b = new BooleanArray.Builder();
            foreach (var value in values)
                b.Append(value);
            return b.Build(default);
        }

        private static UInt64Array CreateUInt64Array(IEnumerable<ulong> values)
        {
            var b = new UInt64Array.Builder();
            foreach (var value in values)
                b.Append(value);
            return b.Build(default);
        }

        private static Int64Array CreateNullableInt64Array(IEnumerable<long?> values)
        {
            var b = new Int64Array.Builder();
            foreach (var value in values)
            {
                if (value.HasValue)
                    b.Append(value.Value);
                else
                    b.AppendNull();
            }
            return b.Build(default);
        }

        private static StringArray CreateStringArray(IEnumerable<string> values)
        {
            var b = new StringArray.Builder();
            foreach (var value in values)
                b.Append(value ?? "", System.Text.Encoding.UTF8);
            return b.Build(default);
        }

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
