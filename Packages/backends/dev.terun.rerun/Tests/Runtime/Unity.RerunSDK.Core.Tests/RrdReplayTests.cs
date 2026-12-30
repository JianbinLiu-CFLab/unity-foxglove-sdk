// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Replays recordings and compares the values with those of the recorded time.

using System.Diagnostics;
using System.Globalization;
using Apache.Arrow;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using static RrdHandmadeFiles;
using static RrdSampleFiles;

/// <summary>Tests of the part of the replay that does not need Unity.</summary>
public class RrdReplayTests
{
    private const long Second = 1_000_000_000;
    private const string Translation = "Transform3D:translation";
    private const string Rotation = "Transform3D:quaternion";
    private const string ClearColumn = "Clear:is_recursive";
    private static readonly (string, long[])[] NoTimes = System.Array.Empty<(string, long[])>();

    private static (string, long[])[] Times(params long[] times) => new[] { ("source_time", times) };

    private static ArrowMsg Pose(string entity, ulong rowId, long time, float x)
        => ChunkOf(entity, new[] { rowId }, Times(time), (Translation, Vectors(3, new[] { x, 0, 0 })));

    private static ArrowMsg ClearRow(string entity, ulong rowId, long time, bool recursive)
        => ChunkOf(entity, new[] { rowId }, Times(time), (ClearColumn, Flags(recursive)));

    private static string TextOf(IReadOnlyList<RrdReplayEntity> entities, RrdReplayValues values)
        => string.Join("\n", entities.SelectMany((entity, index) => Enum.GetValues<RrdReplayColumn>().Where(column => column != RrdReplayColumn.Clear)
            .Select(column => (column, Numbers: values.NumbersOf(index, column))).Where(pair => pair.Numbers.Length > 0)
            .Select(pair => $"{entity.Path} {pair.column} " + string.Join(",", pair.Numbers.Select(number => number.ToString(CultureInfo.InvariantCulture))))));

    private static string ValuesAt(RrdReplayReader reader, long time)
    {
        var values = new RrdReplayValues(reader.Entities);
        foreach (var change in reader.SeekTo(time)) values.Apply(change);
        return TextOf(reader.Entities, values);
    }

    /// <summary>The same from the search that leaves out cleared values itself.</summary>
    private static int CountOfValuesAt(RrdDataLoader loader, long time)
        => loader.ReadLatest(time).Next().Results.Count(value => value.Column.Name != ClearColumn && value.Items.Length > 0);

    private static RrdReplayReader ReaderOf(params ArrowMsg[] chunks) => RrdReplayReader.Open(new MemoryStream(FileOf(chunks)));

    private static RrdReplayPlayer PlayerOf(params ArrowMsg[] chunks)
    {
        var file = FileOf(chunks);
        var player = new RrdReplayPlayer(() => new MemoryStream(file));
        FinishReading(player);
        return player;
    }

    /// <summary>Lets the background work finish without moving the clock.</summary>
    private static void FinishReading(RrdReplayPlayer player)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            Assert.True(clock.Elapsed.TotalSeconds < 20, "The replay does not finish reading.");
            Thread.Sleep(1);
            player.Advance(0);
        } while (player.IsReading);
    }

    private static string TextOf(RrdReplayPlayer player) => TextOf(player.Entities, player.Values);

    /// <summary>One object that is at x = the number of seconds since the start.</summary>
    private static ArrowMsg[] MovingObject(int seconds)
        => Enumerable.Range(0, seconds + 1).Select(i => Pose("/a", (ulong)i + 1, 100 + i * Second, i)).ToArray();

    private static string AtX(double x) => x == 0 ? "/a Translation 0,0,0" : $"/a Translation {x},0,0";

    [Fact]
    public void OnlyEntitiesWithPosesOrBoxesAreListed()
    {
        using var reader = ReaderOf(
            Pose("/world/arm/hand", 1, 5, 1), Pose("/world/arm", 2, 7, 1), Pose("/world/arm\\/hand", 3, 7, 1),
            ChunkOf("/world/arm/hand/part/box", new ulong[] { 4 }, Times(6), ("Boxes3D:half_sizes", Vectors(3, new float[] { 1, 2, 3 }))),
            ChunkOf("/plots", new ulong[] { 5 }, Times(2), ("Scalars:scalars", Numbers(new double[] { 1 }))),
            ChunkOf("/fixed", new ulong[] { 6 }, NoTimes, (Rotation, Vectors(4, new float[] { 0, 0, 0, 1 }))));
        Assert.Equal(new[]
        {
            "/fixed parent=-1 pose=True boxes=False", "/world/arm parent=-1 pose=True boxes=False",
            "/world/arm/hand parent=1 pose=True boxes=False", "/world/arm/hand/part/box parent=2 pose=False boxes=True",
            "/world/arm\\/hand parent=-1 pose=True boxes=False"
        }, reader.Entities.Select(entity => $"{entity.Path} parent={entity.Parent} pose={entity.HasPose} boxes={entity.HasBoxes}"));

        // Data that is not replayed counts for the length.
        Assert.Equal((2L, 7L), (reader.FirstTime, reader.LastTime));
    }

    [Fact]
    public void AllValuesOfAnEntityAreRead()
    {
        var file = RecordingOf((encoder, write) =>
        {
            var time = new[] { new RerunTimelineEntry("source_time", 9, RerunTimelineKind.TimestampNs) };
            write(encoder.EncodeTransform3DMessage("rec", "app", "a", 1, 2, 3, 0, 0, 0.6f, 0.8f, time));
            write(encoder.EncodeBoxes3DMessage("rec", "app", "a", new[]
            {
                new RerunBox3D(new(1, 2, 3), new(4, 5, 6), new(0, 1, 0, 0), 0xFF000033),
                new RerunBox3D(new(7, 8, 9), new(1, 1, 1), new(0, 0, 0, 1), 0x00FF00FF)
            }, time));
        });
        using var reader = RrdReplayReader.Open(new MemoryStream(file));
        Assert.Equal("/a Translation 1,2,3\n/a Rotation 0,0,0.6,0.8\n/a BoxHalfSizes 4,5,6,1,1,1\n/a BoxCenters 1,2,3,7,8,9\n"
            + "/a BoxRotations 0,1,0,0,0,0,0,1\n/a BoxColors 1,0,0,0.2,0,1,0,1", ValuesAt(reader, 9));
        Assert.Equal("", ValuesAt(reader, 8));
    }

    [Fact]
    public void ClearedPosesStayHiddenAfterAnotherClear()
    {
        using var reader = ReaderOf(Pose("/a/b", 1, 1, 5), ClearRow("/a", 2, 2, recursive: true), ClearRow("/a", 3, 3, recursive: false),
            Pose("/a/b", 4, 4, 6));
        Assert.Equal(new[] { "/a/b Translation 5,0,0", "", "", "/a/b Translation 6,0,0" }, new[] { 1, 2, 3, 4 }.Select(time => ValuesAt(reader, time)));

        var played = new RrdReplayValues(reader.Entities);
        foreach (var change in reader.SeekTo(1)) played.Apply(change);
        foreach (var change in reader.ReadOn(100).Changes.Where(change => change.Age.Time <= 3)) played.Apply(change);
        Assert.Equal("", TextOf(reader.Entities, played));
    }

    [Fact]
    public void ValuesThatAreNotNumbersCountAsMissing()
    {
        using var reader = ReaderOf(Pose("/a", 1, 1, 5), Pose("/a", 2, 2, float.NaN), Pose("/a", 3, 3, float.PositiveInfinity));
        Assert.Equal(AtX(5), ValuesAt(reader, 1));
        Assert.Equal("", ValuesAt(reader, 2));
        Assert.Equal("", ValuesAt(reader, 3));
    }

    [Fact]
    public void RecordingsThatCannotBeReplayedAreNamed()
    {
        Assert.Contains("neither poses nor boxes", Assert.Throws<InvalidDataException>(() => ReaderOf(
            ChunkOf("/a", new ulong[] { 1 }, Times(1), ("Scalars:scalars", Numbers(new double[] { 1 }))))).Message);
        Assert.Contains("frame", Assert.Throws<ArgumentException>(() => ReaderOf(
            ChunkOf("/a", new ulong[] { 1 }, new[] { ("frame", new long[] { 1 }) }, (Translation, Vectors(3, new float[] { 1, 2, 3 }))))).Message);

        using var onlyStatic = ReaderOf(ChunkOf("/a", new ulong[] { 1 }, NoTimes, (Translation, Vectors(3, new float[] { 1, 0, 0 }))));
        Assert.Equal((0L, 0L), (onlyStatic.FirstTime, onlyStatic.LastTime));
        Assert.Equal(AtX(1), ValuesAt(onlyStatic, 0));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void PlayingAndSeekingGiveTheSameValues(int seed, bool withStatic)
    {
        var random = new Random(seed);
        for (var round = 0; round < 25; round++)
        {
            var ids = Enumerable.Range(1, 1000).Select(i => (ulong)i).OrderBy(_ => random.Next()).ToArray();
            var nextId = 0;
            var chunks = Enumerable.Range(0, random.Next(1, 30)).Select(_ =>
            {
                var rows = random.Next(1, 6);
                float[]?[] Values(int size) => Enumerable.Range(0, rows).Select(_ => random.Next(3) == 0 ? null
                    : Enumerable.Range(0, size * random.Next(3)).Select(_ => (float)random.Next(1, 100)).ToArray()).ToArray();
                var columns = new List<(string, IArrowArray)> { (Translation, Vectors(3, Values(3))) };
                if (random.Next(2) == 0) columns.Add((Rotation, Vectors(4, Values(4))));
                if (random.Next(2) == 0) columns.Add(("Boxes3D:centers", Vectors(3, Values(3))));
                if (random.Next(4) == 0)
                    columns.Add((ClearColumn, Flags(Enumerable.Range(0, rows).Select(_ => random.Next(3) == 0 ? (bool?)null : random.Next(2) == 0).ToArray())));
                var start = random.Next(20);
                return ChunkOf(new[] { "/", "/a", "/a/b", "/a/b/c", "/ab" }[random.Next(5)], ids[nextId..(nextId += rows)],
                    withStatic && random.Next(20) == 0 ? NoTimes : Times(Enumerable.Range(0, rows).Select(_ => (long)start + random.Next(4)).ToArray()),
                    columns.ToArray());
            }).ToArray();
            using var reader = ReaderOf(chunks);
            using var loader = RrdDataLoader.Open(new MemoryStream(FileOf(chunks)));

            var expected = Enumerable.Range(-1, 27).ToDictionary(time => time, time => ValuesAt(reader, time));
            foreach (var (time, text) in expected)
                Assert.Equal(CountOfValuesAt(loader, time), text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            var from = random.Next(-1, 25);
            var values = new RrdReplayValues(reader.Entities);
            foreach (var change in reader.SeekTo(from)) values.Apply(change);
            var waiting = new Queue<RrdReplayChange>();
            var readUntil = (long)from;
            for (var time = from; time < 26; time++)
            {
                while (readUntil < time)
                {
                    var part = reader.ReadOn(random.Next(1, 5));
                    foreach (var change in part.Changes) waiting.Enqueue(change);
                    Assert.True(part.Until >= readUntil);
                    readUntil = part.Until;
                }
                while (waiting.TryPeek(out var next) && next.Age.Time <= time) values.Apply(waiting.Dequeue());
                Assert.Equal(expected[time], TextOf(reader.Entities, values));
            }
        }
    }

    [Fact]
    public void PlayerOpensPausedAtTheStart()
    {
        var file = FileOf(MovingObject(3));
        using var mayOpen = new ManualResetEventSlim();
        using var player = new RrdReplayPlayer(() =>
        {
            mayOpen.Wait();
            return new MemoryStream(file);
        });
        player.Advance(1);
        Assert.False(player.IsOpen);
        Assert.Equal((0.0, 0.0), (player.Time, player.Length));

        mayOpen.Set();
        FinishReading(player);
        Assert.True(player.IsOpen);
        Assert.False(player.IsPlaying);
        Assert.Equal((0.0, 3.0), (player.Time, player.Length));
        player.Advance(1);
        Assert.Equal((0.0, AtX(0)), (player.Time, TextOf(player)));
    }

    [Fact]
    public void PlayerFollowsTheClock()
    {
        using var player = PlayerOf(MovingObject(5));
        player.Play();
        player.Advance(1.5);
        Assert.Equal((1.5, AtX(1)), (player.Time, TextOf(player)));
        player.Speed = 0.5;
        player.Advance(1);
        Assert.Equal((2.0, AtX(2)), (player.Time, TextOf(player)));
        player.Pause();
        player.Advance(1);
        Assert.Equal((2.0, AtX(2)), (player.Time, TextOf(player)));
        foreach (var wrong in new[] { 0, -1, double.NaN })
        {
            player.Speed = wrong;
            player.Play();
            player.Advance(1);
            Assert.Equal(2.0, player.Time);
        }
    }

    [Fact]
    public void PlayerSeeksInBothDirections()
    {
        using var player = PlayerOf(MovingObject(9));
        foreach (var (seconds, expected) in new[] { (7.5, 7.5), (2.0, 2.0), (99.0, 9.0), (-1.0, 0.0), (double.NaN, 0.0), (double.PositiveInfinity, 9.0) })
        {
            player.Seek(seconds);
            Assert.Equal(expected, player.Time);
            FinishReading(player);
            Assert.Equal((expected, AtX(Math.Floor(expected))), (player.Time, TextOf(player)));
        }
    }

    [Fact]
    public void SeekingBackForgetsWhatWasRead()
    {
        using var player = PlayerOf(MovingObject(9).Append(Pose("/b", 100, 100 + 5 * Second, 1)).ToArray());
        player.Seek(7);
        FinishReading(player);
        Assert.Equal(AtX(7) + "\n/b Translation 1,0,0", TextOf(player));
        player.Seek(2);
        FinishReading(player);
        Assert.Equal(AtX(2), TextOf(player));
        player.Play();
        player.Advance(1);
        Assert.Equal((3.0, AtX(3)), (player.Time, TextOf(player)));
    }

    [Fact]
    public void ValuesAreShownWhileTheUserMovesOn()
    {
        using var player = PlayerOf(MovingObject(9));
        player.Seek(5);
        player.Advance(0);
        player.Seek(7);
        var clock = Stopwatch.StartNew();
        while (TextOf(player) == AtX(0) && clock.Elapsed.TotalSeconds < 20) player.Advance(0);
        Assert.Equal((7.0, AtX(5)), (player.Time, TextOf(player)));
        FinishReading(player);
        Assert.Equal((7.0, AtX(7)), (player.Time, TextOf(player)));
    }

    [Fact]
    public void OnlyTheLastOfManySeeksCounts()
    {
        using var player = PlayerOf(MovingObject(9));
        player.Play();
        for (var i = 0; i < 200; i++)
        {
            player.Seek(i % 9);
            if (i % 3 == 0) player.Advance(0);
        }
        player.Seek(4);
        FinishReading(player);
        Assert.Equal((4.0, AtX(4)), (player.Time, TextOf(player)));
        player.Advance(1);
        Assert.Equal((5.0, AtX(5)), (player.Time, TextOf(player)));
    }

    [Theory]
    [InlineData(6, 6)]
    [InlineData(99, 9)]
    public void SeekBeforeTheFileIsOpenIsKept(double seconds, double expected)
    {
        var file = FileOf(MovingObject(9));
        using var player = new RrdReplayPlayer(() => new MemoryStream(file));
        player.Seek(seconds);
        player.Play();
        FinishReading(player);
        Assert.Equal((expected, expected < player.Length, AtX(expected)), (player.Time, player.IsPlaying, TextOf(player)));
    }

    [Fact]
    public void PlayerStopsAtTheEndAndStartsAgain()
    {
        using var player = PlayerOf(MovingObject(3));
        player.Play();
        player.Advance(60);
        Assert.Equal((3.0, false, AtX(3)), (player.Time, player.IsPlaying, TextOf(player)));
        player.Play();
        FinishReading(player);
        Assert.Equal((0.0, true, AtX(0)), (player.Time, player.IsPlaying, TextOf(player)));
    }

    [Fact]
    public void RecordingWithoutALengthDoesNotLoop()
    {
        using var player = PlayerOf(MovingObject(0));
        Assert.Equal(0, player.Length);
        player.Loop = true;
        player.Play();
        FinishReading(player);
        player.Advance(0.1);
        Assert.Equal((false, false, AtX(0)), (player.IsPlaying, player.IsReading, TextOf(player)));
    }

    [Fact]
    public void LoopShowsTheEndAndGoesToTheStart()
    {
        using var player = PlayerOf(MovingObject(3));
        player.Loop = true;
        player.Play();
        player.Advance(60);
        Assert.Equal((3.0, true, AtX(3)), (player.Time, player.IsPlaying, TextOf(player)));
        player.Advance(0.1);
        FinishReading(player);
        Assert.Equal((0.0, true, AtX(0)), (player.Time, player.IsPlaying, TextOf(player)));
        player.Advance(1);
        Assert.Equal((1.0, AtX(1)), (player.Time, TextOf(player)));
    }

    [Fact]
    public void ClockWaitsForTheFileAndSkipsNothing()
    {
        // More changes than one part of the reader has.
        var rows = 3 * RrdReplayPlayer.RowsPerPart;
        using var player = PlayerOf(ChunkOf("/a", Enumerable.Range(1, rows).Select(i => (ulong)i).ToArray(),
            Times(Enumerable.Range(0, rows).Select(i => i * Second).ToArray()),
            (Translation, Vectors(3, Enumerable.Range(0, rows).Select(i => new float[] { i, 0, 0 }).ToArray()))));
        player.Play();
        player.Advance(1e9);
        Assert.InRange(player.Time, 1, rows - 2);
        Assert.Equal(AtX(Math.Floor(player.Time)), TextOf(player));
        for (var i = 0; i < 100 && player.IsPlaying; i++)
        {
            FinishReading(player);
            player.Advance(1e9);
        }
        Assert.Equal((rows - 1.0, false, AtX(rows - 1)), (player.Time, player.IsPlaying, TextOf(player)));
    }

    [Fact]
    public void ManyChangesAtTheSameTimeDoNotStopTheClock()
    {
        var parts = RrdReplayPlayer.MaximumWaitingChanges / RrdReplayPlayer.RowsPerPart + 2;
        var chunks = Enumerable.Range(0, parts).Select(part => ChunkOf("/a",
            Enumerable.Range(1, RrdReplayPlayer.RowsPerPart).Select(i => (ulong)(part * RrdReplayPlayer.RowsPerPart + i)).ToArray(),
            Times(Enumerable.Repeat(Second, RrdReplayPlayer.RowsPerPart).ToArray()),
            (Translation, Vectors(3, Enumerable.Repeat(new float[] { part, 0, 0 }, RrdReplayPlayer.RowsPerPart).ToArray()))));
        using var player = PlayerOf(chunks.Append(Pose("/b", 999_999, 0, 1)).Append(Pose("/b", 1_000_000, 2 * Second, 2)).ToArray());
        player.Play();
        for (var i = 0; i < 100 && player.IsPlaying; i++)
        {
            player.Advance(1);
            FinishReading(player);
        }
        Assert.Equal((2.0, false), (player.Time, player.IsPlaying));
        Assert.Equal(AtX(parts - 1) + "\n/b Translation 2,0,0", TextOf(player));
    }

    [Fact]
    public void ProblemsAreReported()
    {
        using (var missing = new RrdReplayPlayer(() => throw new FileNotFoundException("not there")))
        {
            FinishReading(missing);
            Assert.Equal((false, "not there"), (missing.IsOpen, missing.Error));
            missing.Play();
            missing.Seek(1);
            missing.Advance(1);
            Assert.False(missing.IsPlaying);
        }

        var file = FileOf(MovingObject(9));
        long offset;
        using (var reader = RrdIndexedReader.Open(new MemoryStream(file))) offset = reader.Chunks[8].Offset;
        var stream = new MemoryStream(file);
        using var damaged = new RrdReplayPlayer(() => stream);
        FinishReading(damaged);
        Assert.Equal("", damaged.Error);
        System.Array.Clear(file, (int)offset, 200);
        damaged.Play();
        damaged.Seek(8);
        FinishReading(damaged);
        Assert.NotEqual("", damaged.Error);
        Assert.False(damaged.IsPlaying);
    }

    /// <summary>Tells when it was closed.</summary>
    private sealed class ClosableStream(byte[] file, ManualResetEventSlim closed) : MemoryStream(file)
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            closed.Set();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FileIsClosedAlsoIfTheReaderIsBusy(bool busy)
    {
        var file = FileOf(MovingObject(9));
        using var closed = new ManualResetEventSlim();
        using var mayOpen = new ManualResetEventSlim(!busy);
        var player = new RrdReplayPlayer(() =>
        {
            mayOpen.Wait();
            return new ClosableStream(file, closed);
        });
        if (!busy) FinishReading(player);
        player.Dispose();
        mayOpen.Set();
        Assert.True(closed.Wait(20_000));
    }

    [Fact]
    public void FileThatCannotBeReplayedIsClosed()
    {
        using var closed = new ManualResetEventSlim();
        var file = FileOf(ChunkOf("/a", new ulong[] { 1 }, Times(1), ("Scalars:scalars", Numbers(new double[] { 1 }))));
        Assert.Throws<InvalidDataException>(() => RrdReplayReader.Open(new ClosableStream(file, closed)));
        Assert.True(closed.IsSet);
    }
}
