// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Asks recordings for their contents, a time range and the latest values.

using Apache.Arrow;
using Apache.Arrow.Types;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using static RrdHandmadeFiles;
using static RrdSampleFiles;

/// <summary>
/// Tests of the queries. The rules are those of the official library.
/// They do not run together with other tests, because one of them measures the memory of the whole process.
/// </summary>
[Collection(nameof(RerunBusyThreadPoolTests))]
public class RrdQueryTests
{
    private const string ClearColumn = "Clear:is_recursive";
    private static readonly (string, long[])[] NoTimes = System.Array.Empty<(string, long[])>();

    private static (string, long[])[] Frames(params long[] times) => new[] { ("frame", times) };

    private static ArrowMsg Chunk(string entity, ulong rowId, long frame, string column, params double[] values)
        => ChunkOf(entity, new[] { rowId }, Frames(frame), (column, Numbers(values)));

    private static ArrowMsg ClearChunk(string entity, ulong rowId, long frame, bool recursive)
        => ChunkOf(entity, new[] { rowId }, Frames(frame), (ClearColumn, Flags(recursive)));

    private static RrdDataLoader LoaderOf(byte[] file) => RrdDataLoader.Open(new MemoryStream(file));

    private static string TextOf(RrdValue value)
        => $"{value.EntityPath} {value.Column.Name} {RrdSampleFiles.TextOf(value.Items)} {value.Time?.ToString() ?? "static"}";

    private static string TextOf(RrdRow row)
        => $"{row.EntityPath} {row.Time} " + string.Join(" ", row.Columns.Select(column => $"{column.Name} {RrdSampleFiles.TextOf(row.ItemsOf(column))}"));

    /// <summary>Asks until the query is complete.</summary>
    private static List<T> EverythingOf<T>(RrdQuery<T> query, RrdQueryLimits? limits = null)
    {
        var results = new List<T>();
        for (var calls = 0; ; calls++)
        {
            Assert.True(calls < 100_000, "The query does not end.");
            var part = query.Next(limits);
            results.AddRange(part.Results);
            if (part.IsComplete) return results;
        }
    }

    private static string[] LatestIn(byte[] file, long time, params string[] entities)
    {
        using var loader = LoaderOf(file);
        return EverythingOf(loader.ReadLatest(time, "frame", entities.Length == 0 ? null : entities)).Select(TextOf).ToArray();
    }

    private static string[] RangeIn(byte[] file, long first, long last, string[]? entities = null, string[]? columns = null)
    {
        using var loader = LoaderOf(file);
        return EverythingOf(loader.ReadRange(first, last, "frame", entities, columns)).Select(TextOf).ToArray();
    }

    private static string TextOf(RrdOverview overview)
        => string.Join("\n", overview.Timelines.Select(TextOf)) + "\n" + string.Join("\n", overview.Entities.SelectMany(entity =>
            entity.Columns.Select(column => $"{entity.Path} {column.Name} {column.Archetype} {column.ComponentType} "
                + $"{(column.IsStatic ? "static " : "")}{column.RowCount} {string.Join(" ", column.Times.Select(TextOf))}")));

    private static string TextOf(RrdTimeRange range) => $"{range.Timeline}:{range.Kind}:{range.First}..{range.Last}";

    [Fact]
    public void OverviewNamesTimelinesEntitiesColumnsAndRows()
    {
        using var loader = LoaderOf(FileOf(
            ChunkOf("/a", new ulong[] { 1, 2, 3 }, new[] { ("frame", new long[] { 5, 9, 7 }), ("step", new long[] { 1, 2, 3 }) },
                ("X:x", Numbers(new double[] { 1 }, null, new double[] { 3 })), ("X:empty", Numbers(null, null, null))),
            Chunk("/a", 4, 20, "X:x", 4),
            ChunkOf("/a", new ulong[] { 5 }, NoTimes, ("X:fixed", Numbers(new double[] { 1 }))),
            Chunk("/b", 6, -3, "Y:y", 4)));
        Assert.Equal(
            "frame:Sequence:-3..20\nstep:Sequence:1..3\n"
            + "/a X:fixed   static 1 \n/a X:x   3 frame:Sequence:5..20 step:Sequence:1..3\n/b Y:y   1 frame:Sequence:-3..-3",
            TextOf(loader.Overview));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndexAndScanGiveTheSameAnswers(bool official)
    {
        var file = official
            ? File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "OfficialSample", "official_recording.rrd"))
            : EveryKind(RerunRecordingCompression.Lz4);
        long end;
        using (var reader = RrdIndexedReader.Open(new MemoryStream(file))) end = reader.Chunks.Max(chunk => chunk.Offset + chunk.Size);
        using var withIndex = LoaderOf(file);
        using var scanned = LoaderOf(file[..(int)end]);
        Assert.True(withIndex.HasIndex);
        Assert.False(scanned.HasIndex);

        Assert.Equal(TextOf(scanned.Overview), TextOf(withIndex.Overview));
        Assert.NotEmpty(withIndex.Overview.Timelines);
        foreach (var timeline in withIndex.Overview.Timelines)
        {
            var range = EverythingOf(withIndex.ReadRange(long.MinValue, long.MaxValue, timeline.Timeline)).Select(TextOf).ToList();
            Assert.NotEmpty(range);
            Assert.Equal(range, EverythingOf(scanned.ReadRange(long.MinValue, long.MaxValue, timeline.Timeline)).Select(TextOf));
            foreach (var time in new[] { timeline.First - 1, timeline.First, timeline.First / 2 + timeline.Last / 2, timeline.Last })
                Assert.Equal(EverythingOf(scanned.ReadLatest(time, timeline.Timeline)).Select(TextOf),
                    EverythingOf(withIndex.ReadLatest(time, timeline.Timeline)).Select(TextOf));
        }
    }

    [Fact]
    public void EveryColumnHasItsOwnLatestValue()
    {
        var file = FileOf(
            ChunkOf("/a", new ulong[] { 1, 2, 3 }, Frames(1, 2, 3),
                ("X:x", Numbers(new double[] { 1 }, null, new double[] { 3 })), ("X:y", Numbers(new double[] { 10 }, new double[] { 20 }, null))),
            Chunk("/a", 4, 5, "X:y", 50, 51),
            Chunk("/b", 5, 2, "X:x"));
        Assert.Empty(LatestIn(file, 0));
        Assert.Equal(new[] { "/a X:x [1] 1", "/a X:y [20] 2", "/b X:x [] 2" }, LatestIn(file, 2));
        Assert.Equal(new[] { "/a X:x [3] 3", "/a X:y [20] 2" }, LatestIn(file, 4, "a"));
        Assert.Equal(new[] { "/a X:x [3] 3", "/a X:y [50,51] 5" }, LatestIn(file, 1000, "/a", "/missing"));
    }

    [Fact]
    public void GreatestRowIdWinsAtTheSameTime()
        => Assert.Equal(new[] { "/a X:x [9] 5" }, LatestIn(FileOf(
            ChunkOf("/a", new ulong[] { 7, 3 }, Frames(5, 5), ("X:x", Numbers(new double[] { 7 }, new double[] { 3 }))),
            Chunk("/a", 9, 5, "X:x", 9), Chunk("/a", 8, 5, "X:x", 8), Chunk("/a", 99, 4, "X:x", 0)), 5));

    [Fact]
    public void StaticValuesHideTimedValues()
    {
        var file = FileOf(
            ChunkOf("/a", new ulong[] { 2, 1 }, NoTimes, ("X:x", Numbers(new double[] { 2 }, new double[] { 1 }))),
            ChunkOf("/a", new ulong[] { 50, 51 }, Frames(1, 2),
                ("X:x", Numbers(new double[] { 5 }, new double[] { 6 })), ("X:y", Numbers(new double[] { 7 }, null))));
        Assert.Equal(new[] { "/a X:x [2] static" }, LatestIn(file, 0));
        Assert.Equal(new[] { "/a X:x [2] static", "/a X:y [7] 1" }, LatestIn(file, 9));
        Assert.Equal(new[] { "/a 1 X:y [7]" }, RangeIn(file, 0, 9));
    }

    [Fact]
    public void ClearHidesOlderValues()
    {
        var file = FileOf(
            Chunk("/a", 1, 1, "X:x", 1), Chunk("/a/b", 2, 1, "X:x", 2), Chunk("/a/b/c", 3, 1, "X:x", 3), Chunk("/ab", 4, 1, "X:x", 4),
            ClearChunk("/a/b", 5, 2, recursive: false),
            ClearChunk("/a", 6, 3, recursive: true),
            Chunk("/a/b", 7, 3, "X:x", 7));
        string X(string entity, int value, int time) => $"{entity} X:x [{value}] {time}";
        Assert.Equal(new[] { X("/a", 1, 1), X("/a/b", 2, 1), X("/a/b/c", 3, 1), X("/ab", 4, 1) }, LatestIn(file, 1));
        Assert.Equal(new[] { X("/a", 1, 1), $"/a/b {ClearColumn} [false] 2", X("/a/b/c", 3, 1), X("/ab", 4, 1) }, LatestIn(file, 2));
        Assert.Equal(new[] { $"/a {ClearColumn} [true] 3", $"/a/b {ClearColumn} [false] 2", X("/a/b", 7, 3), X("/ab", 4, 1) }, LatestIn(file, 3));
        Assert.Equal(new[] { "/a 3 Clear:is_recursive [true]", "/a/b 3 X:x [7]" }, RangeIn(file, 3, 3));
    }

    [Fact]
    public void ClearedValuesStayHiddenAfterAnotherClear()
    {
        var file = FileOf(
            ChunkOf("/a", new ulong[] { 2, 3, 5 }, Frames(2, 3, 5), (ClearColumn, Flags(true, false, false))), ClearChunk("/a", 6, 6, recursive: false),
            Chunk("/a/b", 1, 1, "X:x", 1), Chunk("/a/b", 4, 4, "X:x", 4));
        Assert.Equal(new[] { "/a/b X:x [1] 1" }, LatestIn(file, 1));
        Assert.Equal(new[] { $"/a {ClearColumn} [true] 2" }, LatestIn(file, 2));
        Assert.Equal(new[] { $"/a {ClearColumn} [false] 3" }, LatestIn(file, 3));
        Assert.Equal(new[] { $"/a {ClearColumn} [false] 6", "/a/b X:x [4] 4" }, LatestIn(file, 6));
    }

    [Fact]
    public void ClearInTheSameRowHidesItsOtherColumns()
        => Assert.Equal(new[] { $"/a {ClearColumn} [false] 1" }, LatestIn(FileOf(
            ChunkOf("/a", new ulong[] { 1 }, Frames(1), ("X:x", Numbers(new double[] { 1 })), (ClearColumn, Flags(false)))), 1));

    [Fact]
    public void StaticValuesAreOnlyHiddenByStaticClears()
    {
        var fixedValue = ChunkOf("/a", new ulong[] { 1 }, NoTimes, ("X:x", Numbers(new double[] { 1 })));
        Assert.Equal(new[] { $"/a {ClearColumn} [true] 2", "/a X:x [1] static" }, LatestIn(FileOf(fixedValue, ClearChunk("/a", 5, 2, true)), 9));
        var fixedClear = ChunkOf("/", new ulong[] { 5 }, NoTimes, (ClearColumn, Flags(true)));
        Assert.Equal(new[] { $"/ {ClearColumn} [true] static" }, LatestIn(FileOf(fixedValue, fixedClear, Chunk("/b", 9, 3, "X:x", 1)), 9));
    }

    [Fact]
    public void RangeIsInclusiveAndSortedAcrossChunks()
    {
        var file = FileOf(
            ChunkOf("/a", new ulong[] { 4, 1, 3 }, Frames(8, 2, 5), ("X:x", Numbers(new double[] { 8 }, new double[] { 2 }, new double[] { 5 }))),
            Chunk("/b", 2, 5, "Y:y", 0), Chunk("/b", 9, 3, "Y:y", 3), Chunk("/b", 10, 9, "Y:y", 9),
            ChunkOf("/c", new ulong[] { 11 }, new[] { ("other", new long[] { 5 }) }, ("X:x", Numbers(new double[] { 1 }))));
        Assert.Equal(new[] { "/a 2 X:x [2]", "/b 3 Y:y [3]", "/b 5 Y:y [0]", "/a 5 X:x [5]", "/a 8 X:x [8]" }, RangeIn(file, 2, 8));
        Assert.Equal(new[] { "/b 3 Y:y [3]", "/b 5 Y:y [0]" }, RangeIn(file, 3, 8, columns: new[] { "Y:y" }));
        Assert.Equal(new[] { "/a 5 X:x [5]" }, RangeIn(file, 5, 5, entities: new[] { "a" }));
        Assert.Empty(RangeIn(file, 6, 7));
    }

    [Fact]
    public void RangeThatEndsBeforeItStartsReadsNothing()
    {
        using var loader = LoaderOf(FileOf(ChunkOf("/a", new ulong[] { 1, 2 }, Frames(1, 9), ("X:x", Numbers(new double[] { 1 }, new double[] { 9 })))));
        var part = loader.ReadRange(6, 5, "frame").Next();
        Assert.True(part.IsComplete);
        Assert.Empty(part.Results);
        Assert.Equal(0, part.ScannedBytes);
    }

    [Fact]
    public void RowsNameOnlyTheColumnsTheyChange()
    {
        var file = FileOf(ChunkOf("/a", new ulong[] { 1, 2, 3 }, Frames(1, 2, 3),
            ("X:x", Numbers(new double[] { 1 }, null, null)), ("X:y", Numbers(new double[] { 2 }, new double[] { 3 }, null))));
        Assert.Equal(new[] { "/a 1 X:x [1] X:y [2]", "/a 2 X:y [3]" }, RangeIn(file, 0, 9));
        Assert.Equal(new[] { "/a 1 X:x [1]" }, RangeIn(file, 0, 9, columns: new[] { "X:x", "Other" }));
    }

    [Fact]
    public void TimelineMustBeInTheRecording()
    {
        using var loader = LoaderOf(FileOf(Chunk("/a", 1, 1, "X:x", 1)));
        Assert.Contains("source_time", Assert.Throws<ArgumentException>(() => loader.ReadLatest(1)).Message);
        Assert.Contains("frame", Assert.Throws<ArgumentException>(() => loader.ReadRange(0, 1, "Frame")).Message);

        using var usual = LoaderOf(EveryKind(RerunRecordingCompression.None));
        Assert.Contains("/plots/value Scalars:scalars [0.1] 1700000000000000123",
            EverythingOf(usual.ReadLatest(long.MaxValue)).Select(TextOf));

        using var onlyStatic = LoaderOf(FileOf(ChunkOf("/a", new ulong[] { 1 }, NoTimes, ("X:x", Numbers(new double[] { 1 })))));
        Assert.Equal(new[] { "/a X:x [1] static" }, EverythingOf(onlyStatic.ReadLatest(0)).Select(TextOf));
        Assert.Empty(EverythingOf(onlyStatic.ReadRange(0, 1)));
    }

    /// <summary>Ten rows of one chunk each, with 1, 2, 3... numbers of 8 bytes.</summary>
    private static byte[] TenChunks()
        => FileOf(Enumerable.Range(1, 10).Select(i => Chunk("/a", (ulong)i, i, "X:x", new double[i])).ToArray());

    [Fact]
    public void NumberOfResultsIsLimited()
    {
        using var loader = LoaderOf(TenChunks());
        var query = loader.ReadRange(0, 99, "frame");
        var limits = new RrdQueryLimits { MaximumResults = 4 };
        var parts = new[] { query.Next(limits), query.Next(limits), query.Next(limits), query.Next(limits) };
        Assert.Equal(new[] { "1,2,3,4", "5,6,7,8", "9,10", "" }, parts.Select(part => string.Join(",", part.Results.Select(row => row.Time))));
        Assert.Equal(new[] { false, false, true, true }, parts.Select(part => part.IsComplete));
    }

    [Fact]
    public void BytesOfTheResultsAreLimited()
    {
        using var loader = LoaderOf(TenChunks());
        var query = loader.ReadRange(0, 99, "frame");
        var part = query.Next(new RrdQueryLimits { MaximumResultBytes = 8 * (1 + 2 + 3) + 7 });
        Assert.Equal(new long[] { 1, 2, 3 }, part.Results.Select(row => row.Time));
        Assert.False(part.IsComplete);

        // One result is always returned, so that the caller gets ahead.
        Assert.Equal(4, Assert.Single(query.Next(new RrdQueryLimits { MaximumResultBytes = 1 }).Results).Time);
        Assert.Equal(6, EverythingOf(query).Count);
    }

    [Fact]
    public void SizeOfAValueIsTheSizeOfItsContent()
    {
        using var loader = LoaderOf(EveryKind(RerunRecordingCompression.None));
        var sizes = EverythingOf(loader.ReadRange(long.MinValue, long.MaxValue))
            .SelectMany(row => row.Columns.Select(column => (column.Name, Bytes: RrdValues.BytesOf(column, row.Row))))
            .ToDictionary(column => column.Name, column => column.Bytes);
        Assert.Equal(8, sizes["Scalars:scalars"]);
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount("Arm 臂"), sizes["TextLog:text"]);
        Assert.Equal(3, sizes["EncodedImage:blob"]);
        Assert.Equal(2 * 3 * sizeof(float), sizes["Points3D:positions"]);
        Assert.Equal(3 * 3 * sizeof(float), sizes["LineStrips3D:strips"]);
        Assert.Equal(1, sizes[ClearColumn]);
    }

    private static ListArray ListOf(IArrowType type, int count, params ArrowBuffer[] buffers)
        => new(new ArrayData(new ListType(type), 1, 0, 0,
            new[] { ArrowBuffer.Empty, new ArrowBuffer.Builder<int>().Append(0).Append(count).Build() },
            new[] { new ArrayData(type, count, 0, 0, buffers) }));

    [Fact]
    public void EmptyValuesHaveNoSize()
    {
        // Arrow allows to leave the offsets out if there are no items.
        var texts = new RrdDataColumn("X:text", null, null, ListOf(StringType.Default, 0, ArrowBuffer.Empty, ArrowBuffer.Empty, ArrowBuffer.Empty));
        Assert.Equal(0, RrdValues.BytesOf(texts, 0));
    }

    [Fact]
    public void WideValuesHaveTheirWholeSize()
    {
        var blobs = new RrdDataColumn("X:blob", null, null, ListOf(new FixedSizeBinaryType(1 << 28), 3, ArrowBuffer.Empty, ArrowBuffer.Empty));
        Assert.Equal(3L << 28, RrdValues.BytesOf(blobs, 0));
    }

    [Fact]
    public void ReadBytesAreLimited()
    {
        var file = TenChunks();
        long[] sizes;
        using (var reader = RrdIndexedReader.Open(new MemoryStream(file))) sizes = reader.Chunks.Select(chunk => chunk.Size).ToArray();
        using var loader = LoaderOf(file);
        var query = loader.ReadRange(0, 99, "frame");
        var part = query.Next(new RrdQueryLimits { MaximumScannedBytes = sizes[0] + sizes[1] + 1 });
        Assert.Equal(sizes[0] + sizes[1], part.ScannedBytes);
        Assert.False(part.IsComplete);

        var step = query.Next(new RrdQueryLimits { MaximumScannedBytes = 1 });
        Assert.Equal(sizes[2], step.ScannedBytes);
        Assert.Equal(10, part.Results.Count + step.Results.Count + EverythingOf(query).Count);
    }

    [Fact]
    public void LatestValueReadsOnlyTheChunkItNeeds()
    {
        var file = TenChunks();
        using var loader = LoaderOf(file);
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        var part = loader.ReadLatest(6, "frame").Next();
        Assert.Equal(6, Assert.Single(part.Results).Time);
        Assert.True(part.IsComplete);
        Assert.Equal(reader.Chunks[5].Size, part.ScannedBytes);
    }

    [Fact]
    public void CancelledQueryKeepsItsPlace()
    {
        using var loader = LoaderOf(TenChunks());
        var query = loader.ReadRange(0, 99, "frame");
        Assert.Throws<OperationCanceledException>(() => query.Next(token: new CancellationToken(canceled: true)));

        using var stopLater = new CancellationTokenSource();
        var file = new CancellingStream(TenChunks(), stopLater);
        using var slowLoader = RrdDataLoader.Open(file);
        var slowQuery = slowLoader.ReadRange(0, 99, "frame");
        file.ReadsUntilCancel = 5;
        Assert.Throws<OperationCanceledException>(() => slowQuery.Next(token: stopLater.Token));
        Assert.Equal(5, file.ReadsAfterStart);

        Assert.Equal(Enumerable.Range(1, 10).Select(i => (long)i), EverythingOf(query).Select(row => row.Time));
        Assert.Equal(Enumerable.Range(1, 10).Select(i => (long)i), EverythingOf(slowQuery).Select(row => row.Time));
    }

    /// <summary>Cancels while the query reads.</summary>
    private sealed class CancellingStream(byte[] file, CancellationTokenSource source) : MemoryStream(file)
    {
        internal int? ReadsUntilCancel { get; set; }
        internal int ReadsAfterStart { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (ReadsUntilCancel != null && ++ReadsAfterStart == ReadsUntilCancel) source.Cancel();
            return base.Read(buffer, offset, count);
        }
    }

    [Fact]
    public void FailedQueryIsNotComplete()
    {
        var file = TenChunks();
        using var loader = LoaderOf(file);
        using (var reader = RrdIndexedReader.Open(new MemoryStream(file)))
            System.Array.Clear(file, (int)reader.Chunks[4].Offset, (int)reader.Chunks[4].Size);
        var query = loader.ReadRange(0, 99, "frame");
        Assert.Throws<InvalidDataException>(() => query.Next());
        Assert.Throws<InvalidOperationException>(() => query.Next());
        Assert.Equal(6, Assert.Single(EverythingOf(loader.ReadLatest(6, "frame"))).Time);
    }

    [Theory]
    [InlineData("frame")]
    [InlineData("X:x")]
    public void ChunkWithoutAListedColumnIsDamaged(string column)
    {
        var file = TenChunks();
        using var loader = LoaderOf(file);
        using (var reader = RrdIndexedReader.Open(new MemoryStream(file)))
        {
            var chunk = file.AsSpan((int)reader.Chunks[0].Offset, (int)reader.Chunks[0].Size);
            var name = System.Text.Encoding.UTF8.GetBytes(column);
            for (var place = chunk.IndexOf(name); place >= 0; place = chunk.IndexOf(name)) chunk[place]++;
        }
        Assert.Contains(column, Assert.Throws<InvalidDataException>(() => loader.ReadRange(0, 99, "frame").Next()).Message);
        Assert.Contains(column, Assert.Throws<InvalidDataException>(() => loader.ReadLatest(1, "frame").Next()).Message);
        Assert.Equal(5, Assert.Single(EverythingOf(loader.ReadLatest(5, "frame"))).Time);
    }

    [Fact]
    public void AMissingColumnIsDamageAlsoBehindAnUnsupportedOne()
    {
        var dates = new ListArray.Builder(Date32Type.Default);
        ((Date32Array.Builder)dates.Append().ValueBuilder).Append(new DateTime(2026, 1, 1));
        var values = dates.Build();
        var file = FileOf(ChunkOf("/a", new ulong[] { 1 }, Frames(1), ("X:date", values), ("X:gone", values)));
        using var loader = LoaderOf(file);
        var name = "X:gone"u8;
        for (var place = file.AsSpan().IndexOf(name); place >= 0; place = file.AsSpan().IndexOf(name)) file[place]++;

        Assert.Contains("X:gone", Assert.Throws<InvalidDataException>(() => loader.ReadRange(0, 9, "frame").Next()).Message);
        Assert.Contains("X:gone", Assert.Throws<InvalidDataException>(
            () => loader.ReadRange(0, 9, "frame", columns: new[] { "X:date", "X:gone" }).Next()).Message);
    }

    [Fact]
    public void ClearsDoNotKeepTheirChunksInMemory()
    {
        const int entities = 30;
        const int numbers = 100_000;
        using var loader = LoaderOf(FileOf(Enumerable.Range(1, entities).Select(i => ChunkOf($"/e{i}", new[] { (ulong)i }, Frames(1),
            (ClearColumn, Flags(false)), ("X:x", Numbers(new double[numbers])))).ToArray()));
        var query = loader.ReadLatest(1, "frame", columns: new[] { "X:x" });
        var before = GC.GetTotalMemory(forceFullCollection: true);
        while (!query.Next(new RrdQueryLimits { MaximumResults = 1 }).IsComplete) { }

        Assert.InRange(GC.GetTotalMemory(forceFullCollection: true) - before, long.MinValue, 5L * numbers * sizeof(double));
        GC.KeepAlive(query);
    }

    /// <summary>Five chunks with about 8000 bytes each. All of them have a row at the end.</summary>
    private static byte[] OverlappingChunks()
        => FileOf(Enumerable.Range(1, 5).Select(i => ChunkOf("/a", new[] { (ulong)i, 100 + (ulong)i }, Frames(i, 99),
            ($"X:{i}", Numbers(new double[1000], new double[] { i })))).ToArray());

    [Fact]
    public void ChunksThatOverlapAreLimited()
    {
        using var loader = RrdDataLoader.Open(new MemoryStream(OverlappingChunks()), new RrdReadOptions { MaximumOpenBytes = 30_000 });
        var limits = new RrdQueryLimits { MaximumResults = 1 };
        var query = loader.ReadRange(0, 99, "frame");
        Assert.Equal(new long[] { 1, 2 }, new[] { query.Next(limits), query.Next(limits) }.Select(part => Assert.Single(part.Results).Time));
        Assert.Contains("30000", Assert.Throws<RrdLimitException>(() => EverythingOf(query, limits)).Message);

        // A shorter time or fewer columns need less.
        Assert.Equal(new long[] { 1, 2 }, EverythingOf(loader.ReadRange(0, 2, "frame"), limits).Select(row => row.Time));
        Assert.Equal(4, EverythingOf(loader.ReadRange(0, 99, "frame", columns: new[] { "X:1", "X:5" }), limits).Count);
        Assert.Equal(5, EverythingOf(loader.ReadLatest(99, "frame"), limits).Count);
    }

    [Fact]
    public void ChunksOneAfterTheOtherNeedNoMoreThanOne()
    {
        using var loader = RrdDataLoader.Open(new MemoryStream(TenChunks()), new RrdReadOptions { MaximumOpenBytes = 1 });
        Assert.Equal(10, EverythingOf(loader.ReadRange(0, 99, "frame")).Count);
    }

    [Fact]
    public void WrongNullFlagsAreDamage()
    {
        var hidden = new ArrayData(new ListType(DoubleType.Default), 1, 0, 0,
            new[] { new ArrowBuffer.Builder<byte>().Append(0).Build(), new ArrowBuffer.Builder<int>().Append(0).Append(0).Build() },
            new[] { new DoubleArray.Builder().Build().Data });
        Assert.Throws<InvalidDataException>(() => LoaderOf(FileOf(ChunkOf("/a", new ulong[] { 1 }, Frames(1), ("X:x", new ListArray(hidden))))));
    }

    [Fact]
    public void ColumnsWithoutListsAreNotRead()
    {
        var file = FileOf(ChunkOf("/a", new ulong[] { 1 }, Frames(1),
            ("X:x", Numbers(new double[] { 1 })), ("X:plain", new Int32Array.Builder().Append(5).Build())));
        Assert.Equal(new[] { "/a X:x [1] 1" }, LatestIn(file, 1));
        Assert.Equal(new[] { "/a 1 X:x [1]" }, RangeIn(file, 1, 1));
    }

    [Fact]
    public void ColumnsOfOtherTypesAreOnlyAnErrorIfTheyAreRequested()
    {
        var dates = new ListArray.Builder(Apache.Arrow.Types.Date32Type.Default);
        ((Date32Array.Builder)dates.Append().ValueBuilder).Append(new DateTime(2026, 1, 1));
        var file = FileOf(ChunkOf("/a", new ulong[] { 1 }, Frames(1), ("X:x", Numbers(new double[] { 1 })), ("X:date", dates.Build())));
        Assert.Equal(new[] { "/a X:x [1] 1" }, LatestIn(file, 1));
        Assert.Equal(new[] { "/a 1 X:x [1]" }, RangeIn(file, 1, 1));

        using var loader = LoaderOf(file);
        Assert.Contains(loader.Overview.Entities[0].Columns, column => column.Name == "X:date");
        Assert.Contains("X:date", Assert.Throws<NotSupportedException>(
            () => loader.ReadLatest(1, "frame", columns: new[] { "X:date" }).Next()).Message);
        Assert.Contains("X:date", Assert.Throws<NotSupportedException>(
            () => loader.ReadRange(1, 1, "frame", columns: new[] { "X:date" }).Next()).Message);
    }

    private sealed record Cell(string Entity, string Column, long? Time, ulong RowId, string Items)
    {
        /// <summary>Static cells are newer than all others.</summary>
        internal (bool, long, ulong) Age => (Time == null, Time ?? 0, RowId);
    }

    /// <summary>The same rules, written in the simplest way: look at every value of the file.</summary>
    private static IEnumerable<string> LatestBySimpleSearch(List<Cell> cells, long time)
    {
        Cell? Latest(string entity, string column, bool onlyRecursive = false)
        {
            var all = cells.Where(cell => cell.Entity == entity && cell.Column == column).ToList();
            var isStatic = all.Any(cell => cell.Time == null);
            return all.Where(cell => (isStatic ? cell.Time == null : cell.Time <= time) && (!onlyRecursive || cell.Items == "[true]"))
                .MaxBy(cell => (cell.Time, cell.RowId));
        }

        foreach (var (entity, column) in cells.Select(cell => (cell.Entity, cell.Column)).Distinct()
            .OrderBy(pair => pair.Entity, StringComparer.Ordinal).ThenBy(pair => pair.Column, StringComparer.Ordinal))
        {
            var latest = Latest(entity, column);
            if (latest == null) continue;
            var clears = new[] { "/a", "/a/b", "/a/b/c" }
                .Where(other => entity == other || entity.StartsWith(other + "/"))
                .Select(other => Latest(other, ClearColumn, onlyRecursive: other != entity)).Where(clear => clear != null);
            if (column == ClearColumn || clears.All(clear => latest.Age.CompareTo(clear!.Age) > 0))
                yield return $"{entity} {column} {latest.Items} {latest.Time?.ToString() ?? "static"}";
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void RandomRecordingsGiveTheSameAnswersAsASimpleSearch(int seed, bool withStatic)
    {
        var random = new Random(seed);
        for (var round = 0; round < 25; round++)
        {
            var ids = Enumerable.Range(1, 1000).Select(i => (ulong)i).OrderBy(_ => random.Next()).ToArray();
            var nextId = 0;
            var chunks = Enumerable.Range(0, random.Next(1, 30)).Select(_ =>
            {
                var rows = random.Next(1, 6);
                double[]?[] Values() => Enumerable.Range(0, rows).Select(_ => random.Next(3) == 0 ? null
                    : Enumerable.Range(0, random.Next(3)).Select(_ => (double)random.Next(100)).ToArray()).ToArray();
                var columns = new List<(string, IArrowArray)> { ("X:x", Numbers(Values())) };
                if (random.Next(2) == 0) columns.Add(("X:y", Numbers(Values())));
                if (random.Next(4) == 0)
                    columns.Add((ClearColumn, Flags(Enumerable.Range(0, rows).Select(_ => random.Next(3) == 0 ? (bool?)null : random.Next(2) == 0).ToArray())));
                var start = random.Next(20);
                var times = Enumerable.Range(0, rows).Select(_ => (long)start + random.Next(4)).ToArray();
                return ChunkOf(new[] { "/a", "/a/b", "/a/b/c" }[random.Next(3)], ids[nextId..(nextId += rows)],
                    withStatic && random.Next(20) == 0 ? NoTimes : Frames(times), columns.ToArray());
            }).ToArray();
            var file = FileOf(chunks);
            var cells = StreamedChunks(file).SelectMany(chunk => chunk.Columns.SelectMany(column => Enumerable.Range(0, chunk.RowCount)
                .Where(row => !column.Values.IsNull(row))
                .Select(row => new Cell(chunk.EntityPath, column.Name, chunk.IsStatic ? null : chunk.Timelines[0].Values[row],
                    chunk.RowIds[row].TimeNs, RrdSampleFiles.TextOf(((ListArray)column.Values).GetSlicedValues(row)))))).ToList();

            using var loader = LoaderOf(file);
            var limits = new RrdQueryLimits
            {
                MaximumResults = random.Next(1, 5),
                MaximumResultBytes = random.Next(1, 40),
                MaximumScannedBytes = random.Next(1, 5000)
            };
            for (var time = -1; time < 25; time++)
                Assert.Equal(LatestBySimpleSearch(cells, time), EverythingOf(loader.ReadLatest(time, "frame"), limits).Select(TextOf));

            var (first, last) = (random.Next(20), random.Next(25));
            var expected = cells.Where(cell => cell.Time >= first && cell.Time <= last
                    && !cells.Any(other => other.Time == null && other.Entity == cell.Entity && other.Column == cell.Column))
                .GroupBy(cell => (cell.Time, cell.RowId, cell.Entity)).OrderBy(row => (row.Key.Time, row.Key.RowId))
                .Select(row => $"{row.Key.Entity} {row.Key.Time} {string.Join(" ", row.Select(cell => $"{cell.Column} {cell.Items}"))}");
            Assert.Equal(expected, EverythingOf(loader.ReadRange(first, last, "frame"), limits).Select(TextOf));
        }
    }
}
