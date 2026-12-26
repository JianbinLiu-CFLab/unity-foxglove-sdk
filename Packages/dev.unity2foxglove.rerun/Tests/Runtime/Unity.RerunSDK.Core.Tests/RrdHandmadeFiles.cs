// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Writes chunks that this package would not write itself.

using System.Buffers.Binary;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Google.Protobuf;
using Rerun.Common.V1Alpha1;
using Rerun.LogMsg.V1Alpha1;
using Schema = Apache.Arrow.Schema;

/// <summary>Chunks whose row IDs, times and missing values the test decides.</summary>
internal static class RrdHandmadeFiles
{
    private static ulong _lastChunkId;

    /// <summary>A recording without an index.</summary>
    internal static byte[] FileOf(params ArrowMsg[] chunks)
    {
        using var file = new MemoryStream();
        file.Write(RrdSampleFiles.RecordingOf((_, _) => { }, withIndex: false));
        foreach (var chunk in chunks)
        {
            var content = chunk.ToByteArray();
            file.Write(BitConverter.GetBytes(2UL));
            file.Write(BitConverter.GetBytes((ulong)content.Length));
            file.Write(content);
        }
        return file.ToArray();
    }

    /// <summary>Without timelines, the chunk is static.</summary>
    internal static ArrowMsg ChunkOf(string entity, ulong[] rowIds, (string Name, long[] Times)[] timelines,
        params (string Name, IArrowArray Values)[] columns)
    {
        var ids = new byte[rowIds.Length * 16];
        for (var i = 0; i < rowIds.Length; i++) BinaryPrimitives.WriteUInt64BigEndian(ids.AsSpan(i * 16), rowIds[i]);
        var idType = new FixedSizeBinaryType(16);
        var fields = new List<Field> { FieldOf("rerun.controls.RowId", idType, "control") };
        var arrays = new List<IArrowArray>
        {
            ArrowArrayFactory.BuildArray(new ArrayData(idType, rowIds.Length, 0, 0, new[] { ArrowBuffer.Empty, new ArrowBuffer(ids) }))
        };
        foreach (var (name, times) in timelines)
        {
            fields.Add(FieldOf(name, Int64Type.Default, "index", ("rerun:index_name", name)));
            arrays.Add(new Int64Array.Builder().AppendRange(times).Build());
        }
        foreach (var (name, values) in columns)
        {
            fields.Add(FieldOf(name, values.Data.DataType, "data", ("rerun:component", name)));
            arrays.Add(values);
        }

        var schema = new Schema(fields, new Dictionary<string, string>
        {
            ["rerun:entity_path"] = entity,
            ["sorbet:version"] = "0.1.3"
        });
        using var table = new MemoryStream();
        using (var writer = new ArrowStreamWriter(table, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(new RecordBatch(schema, arrays, rowIds.Length));
            writer.WriteEnd();
        }
        return new ArrowMsg
        {
            StoreId = new StoreId { Kind = StoreKind.Recording, RecordingId = "rec", ApplicationId = new Rerun.Common.V1Alpha1.ApplicationId { Id = "app" } },
            ChunkId = new Tuid { TimeNs = 1, Inc = Interlocked.Increment(ref _lastChunkId) },
            Encoding = Rerun.LogMsg.V1Alpha1.Encoding.ArrowIpc,
            Compression = Compression.None,
            Payload = ByteString.CopyFrom(table.ToArray())
        };
    }

    /// <summary>Null means that the row does not change the column.</summary>
    internal static IArrowArray Numbers(params double[]?[] rows)
    {
        var lists = new ListArray.Builder(DoubleType.Default);
        foreach (var row in rows)
        {
            if (row == null) lists.AppendNull();
            else ((DoubleArray.Builder)lists.Append().ValueBuilder).AppendRange(row);
        }
        return lists.Build();
    }

    /// <summary>Every row has any number of vectors, written one after the other.</summary>
    internal static IArrowArray Vectors(int size, params float[]?[] rows)
    {
        var lists = new ListArray.Builder(new FixedSizeListType(FloatType.Default, size));
        foreach (var row in rows)
        {
            if (row == null)
            {
                lists.AppendNull();
                continue;
            }
            var vectors = (FixedSizeListArray.Builder)lists.Append().ValueBuilder;
            for (var i = 0; i < row.Length; i += size)
                ((FloatArray.Builder)vectors.Append().ValueBuilder).Append(row.AsSpan(i, size));
        }
        return lists.Build();
    }

    internal static IArrowArray Flags(params bool?[] rows)
    {
        var lists = new ListArray.Builder(BooleanType.Default);
        foreach (var row in rows)
        {
            if (row == null) lists.AppendNull();
            else ((BooleanArray.Builder)lists.Append().ValueBuilder).Append(row.Value);
        }
        return lists.Build();
    }

    private static Field FieldOf(string name, IArrowType type, string kind, params (string Key, string Value)[] more)
        => new(name, type, true, more.Append(("rerun:kind", kind)).ToDictionary(pair => pair.Item1, pair => pair.Item2));
}
