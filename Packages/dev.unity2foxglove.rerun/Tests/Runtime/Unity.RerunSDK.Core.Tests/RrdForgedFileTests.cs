// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Reads files whose index or tables were made to look valid.

using System.Buffers.Binary;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Google.Protobuf;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Util;
using Xunit;
using static RrdSampleFiles;

public class RrdForgedFileTests
{
    private static readonly RerunTimelineEntry[] AtFrameOne = FrameTime(1);

    private static byte[] ThreeScalars() => RecordingOf((encoder, write) =>
    {
        foreach (var path in new[] { "a", "b", "c" }) write(encoder.EncodeScalarMessage("rec", "app", path, 1, AtFrameOne));
    });

    private static int IndexEntryOf(byte[] file) => file.Length - RrdConstants.StreamFooterStaticPartSize - RrdFileIndex.EntrySize;

    [Theory]
    [InlineData(2)]
    [InlineData(65)]
    public void RepeatedIndexEntriesAreNotUsed(int count)
    {
        var file = ThreeScalars();
        var start = IndexEntryOf(file);
        var entries = Enumerable.Repeat(file.AsSpan(start, RrdFileIndex.EntrySize).ToArray(), count).SelectMany(entry => entry);
        var tail = file.AsSpan(start + RrdFileIndex.EntrySize).ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(tail.AsSpan(8), count);

        using var reader = RrdIndexedReader.Open(new MemoryStream(file.Take(start).Concat(entries).Concat(tail).ToArray()));
        Assert.False(reader.HasIndex);
        Assert.Contains("damaged", Assert.Single(reader.Warnings));
        Assert.Equal(3, reader.Chunks.Count);
    }

    [Fact]
    public void OneRecordingCanHaveSeveralLists()
    {
        var newFile = WithIndex(ThreeScalars(), index =>
        {
            var whole = Assert.Single(index.Manifests);
            index.Manifests.Clear();
            index.Manifests.Add(RowsOf(whole, 1, 2));
            index.Manifests.Add(RowsOf(whole, 0, 1));
        });

        using var reader = RrdIndexedReader.Open(new MemoryStream(newFile), new RrdReadOptions { Strict = true });
        Assert.True(reader.HasIndex);
        Assert.Equal(new[] { "/a", "/b", "/c" }, reader.Chunks.Select(chunk => reader.Read(chunk).EntityPath));
    }

    [Fact]
    public void IndexColumnsNeedATimeline()
    {
        var newFile = WithIndex(ThreeScalars(), index =>
        {
            var table = index.Manifests[0].Data.Payload.ToByteArray();
            for (var place = table.AsSpan().IndexOf("rerun:index\0"u8); place >= 0; place = table.AsSpan().IndexOf("rerun:index\0"u8))
                table[place] = (byte)'R';
            index.Manifests[0].Data.Payload = ByteString.CopyFrom(table);
        });

        using var reader = RrdIndexedReader.Open(new MemoryStream(newFile));
        Assert.False(reader.HasIndex);
        Assert.Contains("damaged", Assert.Single(reader.Warnings));
        Assert.All(reader.Chunks, chunk => Assert.NotNull(Assert.Single(chunk.Columns).TimesOn("frame")));
    }

    /// <summary>Changes the index and corrects its size and checksum.</summary>
    private static byte[] WithIndex(byte[] file, Action<RrdFooter> change)
    {
        var entry = file.AsSpan(IndexEntryOf(file), RrdFileIndex.EntrySize);
        var (offset, size) = ((int)BinaryPrimitives.ReadInt64LittleEndian(entry), (int)BinaryPrimitives.ReadInt64LittleEndian(entry[8..]));
        var index = RrdFooter.Parser.ParseFrom(file, offset, size);
        change(index);

        var content = index.ToByteArray();
        var newEntry = new byte[RrdFileIndex.EntrySize];
        BinaryPrimitives.WriteInt64LittleEndian(newEntry, offset);
        BinaryPrimitives.WriteInt64LittleEndian(newEntry.AsSpan(8), content.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(newEntry.AsSpan(16), XxHash32.Compute(content, RrdConstants.StreamFooterCrcSeed));
        return file.Take(offset - 8).Concat(BitConverter.GetBytes((ulong)content.Length)).Concat(content).Concat(newEntry)
            .Concat(file.Skip(file.Length - RrdConstants.StreamFooterStaticPartSize)).ToArray();
    }

    private static RrdManifest RowsOf(RrdManifest manifest, int first, int count)
    {
        var part = manifest.Clone();
        using var table = new ArrowStreamReader(new MemoryStream(manifest.Data.Payload.ToByteArray())).ReadNextRecordBatch();
        using var bytes = new MemoryStream();
        using (var writer = new ArrowStreamWriter(bytes, table.Schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(table.Slice(first, count));
            writer.WriteEnd();
        }
        part.Data.Payload = ByteString.CopyFrom(bytes.ToArray());
        part.Data.UncompressedSize = (ulong)bytes.Length;
        return part;
    }

    [Fact]
    public void OneTextForManyColumnsIsLimited()
    {
        const int columns = 40;
        var values = new Int32Array.Builder().Append(1).Build();
        var schema = new Schema(Enumerable.Range(0, columns).Select(i => new Field(i == 0 ? new string('x', 2_000_000) : "x", values.Data.DataType, true)), null);
        using var bytes = new MemoryStream();
        using (var writer = new ArrowStreamWriter(bytes, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(new RecordBatch(schema, Enumerable.Repeat(values, columns), 1));
            writer.WriteEnd();
        }
        var table = bytes.ToArray();
        Assert.Equal(columns, RrdArrowTable.Decode(table, _ => { }).Columns.Count);

        // Every column now points to the description of the first one.
        var list = PlaceOfFieldList(table, columns);
        var first = list + BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(list));
        for (var i = 1; i < columns; i++) BinaryPrimitives.WriteInt32LittleEndian(table.AsSpan(list + i * 4), first - (list + i * 4));
        Assert.Contains("text", Assert.Throws<RrdLimitException>(() => RrdArrowTable.Decode(table, _ => { })).Message);
    }

    private static int PlaceOfFieldList(byte[] table, int count)
    {
        for (var place = 8; ; place += 4)
        {
            if (BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(place)) != count) continue;
            var targets = Enumerable.Range(1, count).Select(i => place + i * 4 + (long)BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(place + i * 4))).ToList();
            if (targets.All(target => target > place && target < table.Length) && targets.Distinct().Count() == count) return place + 4;
        }
    }

    [Fact]
    public void FilesThatAreNoRecordingsAreClosed()
    {
        var file = new MemoryStream(new byte[40]);
        Assert.Throws<InvalidDataException>(() => new RrdStreamingReader(file));
        Assert.False(file.CanRead);
    }
}
