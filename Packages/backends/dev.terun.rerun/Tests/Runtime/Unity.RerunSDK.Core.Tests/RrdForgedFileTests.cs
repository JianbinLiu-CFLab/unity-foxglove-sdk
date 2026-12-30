// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Reads files whose index or tables were made to look valid.

using System.Buffers.Binary;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Google.Protobuf;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Util;
using Xunit;
using static RrdSampleFiles;
using StoreId = Rerun.Common.V1Alpha1.StoreId;
using StoreKind = Rerun.Common.V1Alpha1.StoreKind;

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
        var file = WithLists(ThreeScalars(), lists => new[] { RowsOf(lists[0], 1, 2), RowsOf(lists[0], 0, 1) });
        using var reader = RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { Strict = true });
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

    [Theory]
    [InlineData(10)]
    [InlineData(2000)]
    public void ChunksInTheListOfABlueprintAreFound(int applicationIdLength)
    {
        // Rerun 0.31.4 puts the chunks that follow a blueprint into the list of that blueprint.
        var original = RecordingOf((encoder, write) =>
        {
            foreach (var path in new[] { "a", "b", "c" })
                write(encoder.EncodeScalarMessage(path == "b" ? "other" : "rec", new string('x', applicationIdLength), path, 1, AtFrameOne));
        });
        var file = WithLists(original, lists =>
        {
            var recording = lists.Single(list => list.StoreId.RecordingId == "rec");
            var blueprint = RowsOf(recording, 1, 1);
            blueprint.StoreId.Kind = StoreKind.Blueprint;
            return lists.Where(list => list != recording).Append(RowsOf(recording, 0, 1)).Append(blueprint);
        });
        using var reader = RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { Strict = true });
        Assert.True(reader.HasIndex);
        Assert.Equal(new[] { "/a", "/c" }, reader.Chunks.Select(chunk => reader.Read(chunk).EntityPath));
        Assert.Contains("'other'", Assert.Single(reader.Warnings));
    }

    [Theory]
    [InlineData(StoreKind.Blueprint, "rec", false)]
    [InlineData(StoreKind.Blueprint, "rec", true)]
    [InlineData(StoreKind.Recording, "other", false)]
    [InlineData(StoreKind.Recording, "other", true)]
    public void BothReadersJoinARecordingThatIsNamedTwice(StoreKind kind, string recording, bool isAtTheEnd)
    {
        var file = RecordingOf((encoder, write) =>
        {
            foreach (var path in new[] { "a", "b", "c" })
            {
                var message = encoder.EncodeScalarMessage("rec", "app", path, 1, AtFrameOne);
                var content = message.RrdPayload;
                if (path == "b")
                {
                    var first = new ArrowMsg { StoreId = ArrowMsg.Parser.ParseFrom(content).StoreId }.CalculateSize();
                    var place = isAtTheEnd ? content.Length : first;
                    var second = new ArrowMsg { StoreId = new StoreId { Kind = kind, RecordingId = recording } }.ToByteArray();
                    content = content.Take(place).Concat(second).Concat(content.Skip(place)).ToArray();
                }
                write(new EncodedRerunMessage(message.RrdKind, content, System.Array.Empty<byte>(), false, false, message.ManifestChunkInfo));
            }
        });
        Assert.Equal(new[] { "/a", "/c" }, StreamedChunks(file).Select(chunk => chunk.EntityPath));
        using var reader = RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { Strict = true });
        Assert.True(reader.HasIndex);
        Assert.Equal(new[] { "/a", "/c" }, reader.Chunks.Select(chunk => reader.Read(chunk).EntityPath));
    }

    [Theory]
    [InlineData("whole file", 1, 2)]
    [InlineData("whole file", 0, 1, 2, 1)]
    [InlineData("whole file", 0, 2)]
    [InlineData("damaged", 0, 3, 1, 1)]
    public void ListsThatDoNotFitTheFileAreNotUsed(string problem, params int[] firstAndCount)
    {
        var file = WithLists(ThreeScalars(), lists => Enumerable.Range(0, firstAndCount.Length / 2)
            .Select(i => RowsOf(lists[0], firstAndCount[2 * i], firstAndCount[2 * i + 1])));
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        Assert.False(reader.HasIndex);
        Assert.Contains(problem, Assert.Single(reader.Warnings));
        Assert.Equal(new[] { "/a", "/b", "/c" }, reader.Chunks.Select(chunk => reader.Read(chunk).EntityPath));

        Assert.Contains(problem, Assert.Throws<InvalidDataException>(
            () => RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { Strict = true })).Message);
    }

    [Fact]
    public void AListCannotHideAChunkBehindAWrongSize()
    {
        var file = WithLists(ThreeScalars(), lists => new[] { Rewritten(lists[0], table =>
        {
            var offsets = (UInt64Array)table.Column("chunk_byte_offset");
            var sizes = (UInt64Array)table.Column("chunk_byte_size");
            var both = offsets.GetValue(1)!.Value + sizes.GetValue(1)!.Value - offsets.GetValue(0)!.Value;
            return WithColumn(table, "chunk_byte_size", new UInt64Array.Builder().Append(both).Append(both).Append(sizes.GetValue(2)!.Value).Build());
        }) });
        // The first chunk seems to reach to the end of the second one, which is missing.
        file = WithLists(file, lists => new[] { RowsOf(lists[0], 0, 1), RowsOf(lists[0], 2, 1) });
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        Assert.False(reader.HasIndex);
        Assert.Contains("damaged", Assert.Single(reader.Warnings));
        Assert.Equal(new[] { "/a", "/b", "/c" }, reader.Chunks.Select(chunk => reader.Read(chunk).EntityPath));
        Assert.Throws<InvalidDataException>(() => RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { Strict = true }));
    }

    [Fact]
    public void ARecordingInTheListOfOneBlueprintIsFound()
    {
        var file = WithLists(ThreeScalars(), lists =>
        {
            lists[0].StoreId.Kind = StoreKind.Blueprint;
            return lists;
        });
        using var reader = RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { Strict = true });
        Assert.True(reader.HasIndex);
        Assert.Empty(reader.Warnings);
        Assert.Equal(new[] { "/a", "/b", "/c" }, reader.Chunks.Select(chunk => reader.Read(chunk).EntityPath));
    }

    [Fact]
    public void PathsThatRerunEscapesTwiceInTheIndexAreReadFromTheChunk()
    {
        var file = WithLists(RecordingOf((encoder, write) =>
        {
            foreach (var path in new[] { "robot \U0001F600", @"a\\u\{1F600\}" }) write(encoder.EncodeScalarMessage("rec", "app", path, 1, AtFrameOne));
        }), lists => new[] { Rewritten(lists[0], table => WithColumn(table, "chunk_entity_path",
            new StringArray.Builder().Append(@"/robot\ \\u\{1F600\}").Append(@"/a\\u\{1F600\}").Build())) });
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        Assert.True(reader.HasIndex);
        Assert.Equal(new[] { @"/robot\ \u{1F600}", @"/a\\u\{1F600\}" }, reader.Chunks.Select(chunk => chunk.EntityPath));
        Assert.Equal(reader.Chunks.Select(chunk => chunk.EntityPath), reader.Chunks.Select(chunk => reader.Read(chunk).EntityPath));
    }

    [Fact]
    public void AllListsTogetherAreLimited()
    {
        var size = 0L;
        var file = WithLists(ThreeScalars(), lists =>
        {
            var parts = Enumerable.Range(0, 3).Select(i => RowsOf(lists[0], i, 1)).ToList();
            size = parts.Sum(part => part.Data.Payload.Length);
            return parts;
        });
        using (var reader = RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { MaximumUncompressedBytes = size }))
            Assert.Equal(3, reader.Chunks.Count);
        Assert.Contains("index", Assert.Throws<RrdLimitException>(
            () => RrdIndexedReader.Open(new MemoryStream(file), new RrdReadOptions { MaximumUncompressedBytes = size - 1 })).Message);
    }

    [Fact]
    public void ListsWithMoreChunksThanTheFileCanHoldAreNotUsed()
    {
        const int count = 100_000;
        var file = WithLists(ThreeScalars(), lists => new[] { Rewritten(lists[0], table => new RecordBatch(table.Schema,
            table.Arrays.Select(array => ArrowArrayConcatenator.Concatenate(Enumerable.Repeat(array, count).ToList())), count * table.Length)) });
        var before = GC.GetAllocatedBytesForCurrentThread();
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        Assert.False(reader.HasIndex);
        Assert.Contains("more chunks", Assert.Single(reader.Warnings));
        Assert.Equal(3, reader.Chunks.Count);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 2L * file.Length + 10_000_000);
    }

    private static RecordBatch WithColumn(RecordBatch table, string column, IArrowArray values)
    {
        var place = table.Schema.GetFieldIndex(column);
        return new RecordBatch(table.Schema, table.Arrays.Select((other, i) => i == place ? values : other), table.Length);
    }

    public static TheoryData<string, IArrowArray> WrongDescriptions => new()
    {
        { "chunk_entity_path", new StringArray.Builder().Append("/a").Append("/c").Append("/c").Build() },
        { "chunk_num_rows", new UInt64Array.Builder().Append(1).Append(2).Append(1).Build() },
        { "chunk_is_static", new BooleanArray.Builder().Append(false).Append(true).Append(false).Build() }
    };

    [Theory]
    [MemberData(nameof(WrongDescriptions))]
    public void ListsMustDescribeTheChunkThatIsRead(string column, IArrowArray values)
    {
        var file = WithLists(ThreeScalars(), lists => new[] { Rewritten(lists[0], table => WithColumn(table, column, values)) });
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        Assert.True(reader.HasIndex);
        Assert.Equal("/a", reader.Read(reader.Chunks[0]).EntityPath);
        var error = Assert.Throws<InvalidDataException>(() => reader.Read(reader.Chunks[1]));
        Assert.Contains("another chunk", error.Message);
    }

    private static byte[] WithLists(byte[] file, Func<List<RrdManifest>, IEnumerable<RrdManifest>> change) => WithIndex(file, index =>
    {
        var changed = change(index.Manifests.ToList()).ToList();
        index.Manifests.Clear();
        index.Manifests.AddRange(changed);
    });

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

    private static RrdManifest RowsOf(RrdManifest manifest, int first, int count) => Rewritten(manifest, table => table.Slice(first, count));

    private static RrdManifest Rewritten(RrdManifest manifest, Func<RecordBatch, RecordBatch> change)
    {
        var part = manifest.Clone();
        using var table = new ArrowStreamReader(new MemoryStream(manifest.Data.Payload.ToByteArray())).ReadNextRecordBatch();
        using var bytes = new MemoryStream();
        using (var writer = new ArrowStreamWriter(bytes, table.Schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(change(table));
            writer.WriteEnd();
        }
        part.Data.Payload = ByteString.CopyFrom(bytes.ToArray());
        part.Data.UncompressedSize = (ulong)bytes.Length;
        return part;
    }

    [Fact]
    public void ColumnsCannotShareTheirBytes()
    {
        const int columns = 40, rows = 8;
        var schema = new Schema(Enumerable.Range(0, columns).Select(i => new Field("x" + i, Int64Type.Default, true)), null);
        using var bytes = new MemoryStream();
        using (var writer = new ArrowStreamWriter(bytes, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(new RecordBatch(schema, Enumerable.Range(0, columns)
                .Select(i => new Int64Array.Builder().AppendRange(Enumerable.Repeat((long)i, rows)).Build()), rows));
            writer.WriteEnd();
        }
        var table = bytes.ToArray();
        Assert.Equal(columns, RrdArrowTable.Decode(table, _ => { }).Columns.Count);

        // Every column has a list of null flags, which is empty here, and a list of values. All lists become the whole content.
        long NumberAt(int place) => BinaryPrimitives.ReadInt64LittleEndian(table.AsSpan(place));
        var buffers = Enumerable.Range(8, table.Length).First(place => BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(place)) == 2 * columns
            && NumberAt(place + 12) == 0 && NumberAt(place + 28) == rows * sizeof(long)) + 4;
        for (var i = 0; i < columns; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(table.AsSpan(buffers + 32 * i + 16), 0);
            BinaryPrimitives.WriteInt64LittleEndian(table.AsSpan(buffers + 32 * i + 24), columns * rows * sizeof(long));
        }
        Assert.Contains("do not fit", Assert.Throws<InvalidDataException>(() => RrdArrowTable.Decode(table, _ => { })).Message);
    }

    [Fact]
    public void ColumnsBehindNewerTypesAreRead()
    {
        // Written by pyarrow 21.0.0: run-end encoded numbers, texts and bytes as views, lists as views and one int32 column.
        const string compressed = "eNq9lL1OwzAQgC8h0AgilAFBqRgydGBgYOzAwMgDMLDRVJi2UkhR4vIjMfQxGBkYeAQGBkYGhgwMfQRGngBzZzslOghCQuKky/lyn8/2nROllB"
            + "q4ACGQLEIACzAPPo5QHA99QM/Hp2efAA1U6QDsoW6gvqF/jdqxcfmuFE52KWfTviOZR42PpcjQRpoBJ8LHreFbKzjesDymhRU7J4mzvkD7glxR"
            + "k5vsUIoTGl9VcoPS/Hpd7rOhOM/RbiO3ZdjmT7kPkNmv4ShfPhhlEu0EmSvDrX3H9S6loHXvkLn9IZ8UF5K4Aplnw60S07acS/VB3bR+Nk5zs2"
            + "dP+yGe1MeeNnQnQ9vnr/VboFrEyZg29aBM/XZn84HNBz2/XZnvm7UPRXqUGz9Abej3s16Ydqipa+pPEsCqvXGBXgHmPN2nKZSyjH5ob1+AHsAr"
            + "NnAHzJ114FO8il9nSVpQL9XzVMVnNmTxkNnyvE1rO4zvMH6P8V3Gdxl/yuJ1fnmeC+ZPGD9h+75h+7ln/D2rxyPznxj/xOIFixdsfyRLrG/wD7"
            + "77x7hT+XbL+iWjtF/GaSyySA7iNJLnIjkTkf4V/Jaj/PE399atWY/4XoWry8vzOHbcqHy3ZD8Anl2dDw==";
        using var zip = new System.IO.Compression.ZLibStream(
            new MemoryStream(Convert.FromBase64String(compressed)), System.IO.Compression.CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        zip.CopyTo(bytes);

        var table = RrdArrowTable.Decode(bytes.ToArray(), _ => { });
        Assert.Equal(new[] { "runs", "texts", "bytes", "short", "views", "large" },
            table.Columns.Where(column => column.Values == null).Select(column => column.Name));
        Assert.Equal(7, table.Column<Int32Array>("after").GetValue(0));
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
