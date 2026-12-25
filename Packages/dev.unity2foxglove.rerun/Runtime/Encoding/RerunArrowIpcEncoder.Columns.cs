// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Encoding
// Purpose: Builds the Arrow columns of one Rerun row.

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Types;
using Unity.RerunSDK.Core;

namespace Unity.RerunSDK.Encoding
{
    internal static partial class RerunArrowIpcEncoder
    {
        /// <summary>
        /// Creates the requested SDK helper object.
        /// </summary>
        internal static FixedSizeBinaryArray CreateTuidColumn(RerunTuid tuid)
        {
            return CreateFixedSizeBinaryColumn(16, RerunTuidGenerator.ToBytes(tuid));
        }

        private static FixedSizeBinaryArray CreateFixedSizeBinaryColumn(int width, byte[] data)
        {
            return new FixedSizeBinaryArray(new ArrayData(
                new FixedSizeBinaryType(width), 1, 0, 0,
                new[] { ValidityForRows(1), new ArrowBuffer(new ReadOnlyMemory<byte>(data)) },
                null));
        }

        private static void AppendTimelineValues(List<IArrowArray> arrays,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            foreach (var t in timelines)
            {
                var b = new Int64Array.Builder();
                b.Append(t.Value);
                arrays.Add(b.Build(default));
            }
        }

        private static ListArray CreateStringComponentColumn(string value)
        {
            var b = new StringArray.Builder();
            b.Append(value, System.Text.Encoding.UTF8);
            return WrapComponentInstancesInList(1, b.Build(default));
        }

        private static ListArray CreateBlobComponentColumn(IReadOnlyList<byte> values)
        {
            var b = new UInt8Array.Builder();
            foreach (var v in values)
                b.Append(v);
            var blob = WrapInList(new[] { 0, values.Count }, b.Build(default), false);
            return WrapComponentInstancesInList(1, blob);
        }

        private static ListArray CreateDoubleComponentColumn(double value)
        {
            var b = new DoubleArray.Builder();
            b.Append(value);
            return WrapComponentInstancesInList(1, b.Build(default));
        }

        private static ListArray CreateFloatComponentColumn(float value)
        {
            var b = new FloatArray.Builder();
            b.Append(value);
            return WrapComponentInstancesInList(1, b.Build(default));
        }

        private static ListArray CreateUInt32ComponentColumn(uint value)
        {
            var b = new UInt32Array.Builder();
            b.Append(value);
            return WrapComponentInstancesInList(1, b.Build(default));
        }

        private static ListArray CreateFloatVectorComponentColumn(params float[] values)
        {
            var b = new FloatArray.Builder();
            foreach (var v in values) b.Append(v);
            var arr = b.Build(default);
            var fsl = WrapInFixedSizeList(arr, values.Length, 1);
            return WrapComponentInstancesInList(1, fsl);
        }

        private static ListArray CreateByteVectorComponentColumn(params byte[] values)
        {
            var b = new UInt8Array.Builder();
            foreach (var v in values) b.Append(v);
            var arr = b.Build(default);
            var fsl = WrapInFixedSizeList(arr, values.Length, 1);
            return WrapComponentInstancesInList(1, fsl);
        }

        private static ListArray CreateVec3ComponentColumn<T>(IReadOnlyList<T> values, Func<T, RerunVec3> selector)
        {
            var bytes = NewValueBuffer(values.Count * 3);
            var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
            for (int i = 0, to = 0; i < values.Count; i++, to += 3)
            {
                var v = selector(values[i]);
                floats[to] = v.X;
                floats[to + 1] = v.Y;
                floats[to + 2] = v.Z;
            }

            var fsl = WrapInFixedSizeList(FloatsFrom(bytes, values.Count * 3), 3, values.Count);
            return WrapComponentInstancesInList(values.Count, fsl);
        }

        private static ListArray CreateQuatComponentColumn(IReadOnlyList<RerunBox3D> boxes)
        {
            var b = new FloatArray.Builder();
            for (var i = 0; i < boxes.Count; i++)
            {
                var q = boxes[i].Rotation;
                b.Append(q.X);
                b.Append(q.Y);
                b.Append(q.Z);
                b.Append(q.W);
            }

            var arr = b.Build(default);
            var fsl = WrapInFixedSizeList(arr, 4, boxes.Count);
            return WrapComponentInstancesInList(boxes.Count, fsl);
        }

        private static ListArray CreateUInt32ComponentColumn<T>(IReadOnlyList<T> values, Func<T, uint> selector)
        {
            var bytes = NewValueBuffer(values.Count);
            var numbers = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
            for (var i = 0; i < values.Count; i++)
                numbers[i] = selector(values[i]);
            return WrapComponentInstancesInList(values.Count,
                new UInt32Array(new ArrowBuffer(bytes), ArrowBuffer.Empty, values.Count, 0, 0));
        }

        private static ListArray CreateFloatComponentColumn<T>(IReadOnlyList<T> values, Func<T, float> selector)
        {
            var bytes = NewValueBuffer(values.Count);
            var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
            for (var i = 0; i < values.Count; i++)
                floats[i] = selector(values[i]);
            return WrapComponentInstancesInList(values.Count, FloatsFrom(bytes, values.Count));
        }

        // Filling an array is several times faster than the Arrow builders. Arrow pads its buffers to 64 bytes.
        private static byte[] NewValueBuffer(int valueCount) => new byte[checked(valueCount * 4 + 63) & ~63];

        private static FloatArray FloatsFrom(byte[] bytes, int count)
            => new FloatArray(new ArrowBuffer(bytes), ArrowBuffer.Empty, count, 0, 0);

        private static ListArray CreateLineStripPointsColumn(IReadOnlyList<RerunLineStrip3D> strips)
        {
            var b = new FloatArray.Builder();
            var pointCount = 0;
            for (var i = 0; i < strips.Count; i++)
            {
                var points = strips[i].Points;
                for (var j = 0; j < points.Count; j++)
                {
                    b.Append(points[j].X);
                    b.Append(points[j].Y);
                    b.Append(points[j].Z);
                    pointCount++;
                }
            }

            var arr = b.Build(default);
            var fsl = WrapInFixedSizeList(arr, 3, pointCount);
            var offsets = new int[strips.Count + 1];
            pointCount = 0;
            for (var i = 0; i < strips.Count; i++)
            {
                pointCount += strips[i].Points.Count;
                offsets[i + 1] = pointCount;
            }
            var lineStrips = WrapInList(offsets, fsl, false);
            return WrapComponentInstancesInList(strips.Count, lineStrips);
        }

        private static IArrowArray WrapInFixedSizeList(IArrowArray inner, int size, int listCount)
        {
            var fslType = new FixedSizeListType(
                new Field("item", inner.Data.DataType, false), size);
            return ArrowArrayFactory.BuildArray(
                new ArrayData(fslType, listCount, 0, 0,
                    new[] { ValidityForRows(listCount) },
                    new[] { inner.Data }));
        }

        private static ListArray WrapComponentInstancesInList(int componentCount, IArrowArray innerArray)
        {
            return WrapInList(new[] { 0, componentCount }, innerArray, true);
        }

        private static ListArray WrapInList(IReadOnlyList<int> offsets, IArrowArray innerArray, bool innerNullable)
        {
            var offsetBytes = new byte[offsets.Count * 4];
            for (var i = 0; i < offsets.Count; i++)
            {
                var value = offsets[i];
                var offset = i * 4;
                offsetBytes[offset] = (byte)(value & 0xFF);
                offsetBytes[offset + 1] = (byte)((value >> 8) & 0xFF);
                offsetBytes[offset + 2] = (byte)((value >> 16) & 0xFF);
                offsetBytes[offset + 3] = (byte)((value >> 24) & 0xFF);
            }

            var rowCount = offsets.Count - 1;
            var offBuf = new ArrowBuffer(new ReadOnlyMemory<byte>(offsetBytes));
            var listType = new ListType(new Field("item", innerArray.Data.DataType, innerNullable));
            return new ListArray(new ArrayData(listType, rowCount, 0, 0,
                new[] { ValidityForRows(rowCount), offBuf },
                new[] { innerArray.Data }));
        }

        private static ArrowBuffer ValidityForRows(int rowCount)
        {
            var byteCount = (rowCount + 7) / 8;
            var bytes = new byte[byteCount];
            for (int i = 0; i < byteCount; i++) bytes[i] = 0xFF;
            if (rowCount % 8 != 0)
                bytes[byteCount - 1] &= (byte)((1 << (rowCount % 8)) - 1);
            return new ArrowBuffer(new ReadOnlyMemory<byte>(bytes));
        }
    }
}
