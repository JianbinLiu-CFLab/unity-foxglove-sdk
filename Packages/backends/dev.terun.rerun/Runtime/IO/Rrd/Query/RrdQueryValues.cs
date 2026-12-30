// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Query
// Purpose: Holds the results of queries.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Apache.Arrow;
using Apache.Arrow.Types;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>The latest value of one column.</summary>
    internal sealed class RrdValue
    {
        internal RrdValue(string entityPath, RrdDataColumn column, int row, RrdRowAge age)
        {
            EntityPath = entityPath;
            Column = column;
            Row = row;
            Age = age;
        }

        internal string EntityPath { get; }
        internal RrdDataColumn Column { get; }
        internal int Row { get; }
        internal RrdRowAge Age { get; }

        /// <summary>Null for a static value.</summary>
        internal long? Time => Age.IsStatic ? (long?)null : Age.Time;

        /// <summary>The instances, for example all points. Empty if the row removed them.</summary>
        internal IArrowArray Items => RrdValues.ItemsOf(Column, Row);
    }

    /// <summary>One row and the columns that it changes.</summary>
    internal sealed class RrdRow
    {
        internal RrdRow(RrdChunk chunk, int row, long time, IReadOnlyList<RrdDataColumn> columns)
        {
            Chunk = chunk;
            Row = row;
            Time = time;
            Columns = columns;
        }

        internal RrdChunk Chunk { get; }
        internal int Row { get; }
        internal string EntityPath => Chunk.EntityPath;
        internal RerunTuid RowId => Chunk.RowIds[Row];
        internal long Time { get; }
        internal IReadOnlyList<RrdDataColumn> Columns { get; }

        internal IArrowArray ItemsOf(RrdDataColumn column) => RrdValues.ItemsOf(column, Row);
    }

    /// <summary>Decides which of two rows is newer: static rows first, then the time, then the row ID.</summary>
    internal readonly struct RrdRowAge : IComparable<RrdRowAge>
    {
        internal RrdRowAge(bool isStatic, long time, RerunTuid rowId)
        {
            IsStatic = isStatic;
            Time = time;
            RowId = rowId;
        }

        internal bool IsStatic { get; }
        internal long Time { get; }
        internal RerunTuid RowId { get; }

        public int CompareTo(RrdRowAge other)
        {
            var order = IsStatic.CompareTo(other.IsStatic);
            if (order == 0 && !IsStatic) order = Time.CompareTo(other.Time);
            if (order == 0) order = RowId.TimeNs.CompareTo(other.RowId.TimeNs);
            return order != 0 ? order : RowId.Inc.CompareTo(other.RowId.Inc);
        }
    }

    internal static class RrdValues
    {
        internal static IArrowArray ItemsOf(RrdDataColumn column, int row) => ((ListArray)column.Values).GetSlicedValues(row);

        /// <summary>Returns the bytes of one row of a column, without null flags and offsets.</summary>
        internal static long BytesOf(RrdDataColumn column, int row) => BytesOf(column.Values.Data, column.Values.Data.Offset + row, 1);

        private static long BytesOf(ArrayData data, int start, int count)
        {
            // Empty arrays may leave their offsets out.
            if (count == 0) return 0;
            switch (data.DataType)
            {
                case ListType _:
                    var items = OffsetsOf(data, start, count);
                    return BytesOf(data.Children[0], data.Children[0].Offset + items.First, items.Count);
                case FixedSizeListType list:
                    return BytesOf(data.Children[0], data.Children[0].Offset + start * list.ListSize, count * list.ListSize);
                case StructType _:
                    return data.Children.Sum(child => BytesOf(child, child.Offset + start, count));
                case StringType _:
                case BinaryType _:
                    return OffsetsOf(data, start, count).Count;
                case FixedSizeBinaryType binary:
                    return (long)count * binary.ByteWidth;
                case FixedWidthType type:
                    return ((long)count * type.BitWidth + 7) / 8;
                default:
                    return 0;
            }
        }

        private static (int First, int Count) OffsetsOf(ArrayData data, int start, int count)
        {
            var offsets = MemoryMarshal.Cast<byte, int>(data.Buffers[1].Span);
            return (offsets[start], offsets[start + count] - offsets[start]);
        }
    }
}
