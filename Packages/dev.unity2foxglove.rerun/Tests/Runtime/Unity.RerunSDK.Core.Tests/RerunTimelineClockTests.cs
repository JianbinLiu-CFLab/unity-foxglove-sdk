// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using Unity.RerunSDK.Core;
using Xunit;

public sealed class RerunTimelineClockTests
{
    [Fact]
    public void CaptureWritesTheBuiltInTimelines()
    {
        var clock = new RerunTimelineClock();
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
        var first = clock.Capture(42L).ToEntries().ToDictionary(entry => entry.Name);
        var second = clock.Capture().ToEntries().ToDictionary(entry => entry.Name);
        var after = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1) * 1_000_000;

        Assert.Equal(new[] { "log_tick", "log_time", "source_time" }, first.Keys.OrderBy(name => name));
        Assert.Equal((1L, RerunTimelineKind.Sequence), (first["log_tick"].Value, first["log_tick"].Kind));
        Assert.Equal((42L, RerunTimelineKind.TimestampNs), (first["source_time"].Value, first["source_time"].Kind));
        Assert.InRange(first["log_time"].Value, before, after);
        Assert.Equal(RerunTimelineKind.TimestampNs, first["log_time"].Kind);
        Assert.Equal(2L, second["log_tick"].Value);
        Assert.False(second.ContainsKey("source_time"));
    }

    [Fact]
    public void UserSourceTimeWins()
    {
        var clock = new RerunTimelineClock();
        clock.Set("source_time", 1700000000000000123L, RerunTimelineKind.TimestampNs);
        Assert.Equal(1700000000000000123L, clock.Get("source_time"));
        Assert.Equal(1700000000000000123L,
            clock.Capture(5L).ToEntries().Single(entry => entry.Name == "source_time").Value);

        clock.Reset("source_time");
        Assert.Equal(0L, clock.Get("source_time"));
        Assert.Equal(5L, clock.Capture(5L).ToEntries().Single(entry => entry.Name == "source_time").Value);
    }

    [Fact]
    public void AScriptCannotChangeTheOrderOfTheRows()
    {
        var clock = new RerunTimelineClock();
        var first = clock.Capture();
        clock.Set("log_tick", 100, RerunTimelineKind.Sequence);
        var second = clock.Capture();
        var third = clock.Capture().Clone();

        Assert.Equal(new[] { 1L, 100L, 100L }, new[] { first, second, third }.Select(row => row.GetLogTick()));
        Assert.Equal(new[] { 1L, 2L, 3L }, new[] { first, second, third }.Select(row => row.CaptureOrder));
    }

    [Fact]
    public void ATimelineStartsOnceUntilItIsReset()
    {
        var clock = new RerunTimelineClock();
        clock.Set("step", 1, RerunTimelineKind.Sequence);
        clock.Set("step", 2, RerunTimelineKind.Sequence);
        Assert.Equal(1, clock.Started);
        clock.Reset("step");
        clock.Set("step", 3, RerunTimelineKind.Sequence);
        Assert.Equal(2, clock.Started);
    }

    [Fact]
    public void OnlyANewRecordingRestartsTheTick()
    {
        var clock = new RerunTimelineClock();
        clock.Set("frame", 7, RerunTimelineKind.Sequence);
        clock.Capture();
        clock.ResetAll();
        AssertTickWithoutFrame(2);
        clock.Set("frame", 8, RerunTimelineKind.Sequence);
        clock.Restart();
        AssertTickWithoutFrame(1);

        void AssertTickWithoutFrame(long tick)
        {
            var entries = clock.Capture().ToEntries();
            Assert.Equal(tick, entries.Single(entry => entry.Name == "log_tick").Value);
            Assert.DoesNotContain(entries, entry => entry.Name == "frame");
        }
    }

    [Fact]
    public void ATimelineThatGoesBackIsNoticedUntilTheNextRecording()
    {
        var clock = new RerunTimelineClock();
        Assert.True(MoveTo("frame", 5));
        Assert.True(MoveTo("frame", 5));
        Assert.True(MoveTo("other", -3));
        Assert.False(MoveTo("frame", 4));
        Assert.Equal(4L, clock.Get("frame"));
        Assert.True(MoveTo("frame", 6));
        clock.Reset("frame");
        Assert.False(MoveTo("frame", 0));
        clock.ResetAll();
        Assert.False(MoveTo("frame", 5));
        clock.Restart();
        Assert.True(MoveTo("frame", 0));

        bool MoveTo(string name, long value) => clock.Set(name, value, RerunTimelineKind.Sequence);
    }

    [Fact]
    public void OneFrameSharesOneTime()
    {
        var clock = new RerunTimelineClock();
        var first = clock.FrameTimeNs(10, 0.5);
        Thread.Sleep(2);
        Assert.Equal(first, clock.FrameTimeNs(10, 0.5));
        Assert.InRange(clock.FrameTimeNs(11, 0.5), first + 1_000_000, first + 10_000_000_000);
    }

    [Fact]
    public void FixedStepsHaveTheirOwnTime()
    {
        var clock = new RerunTimelineClock();
        var times = Enumerable.Range(0, 1000).Select(step => clock.FrameTimeNs(10, step * 0.02)).ToArray();
        for (var i = 1; i < times.Length; i++)
            Assert.True(times[i] > times[i - 1], $"Step {i} did not advance.");
    }

    [Fact]
    public void ParallelCapturesNeverRepeatATick()
    {
        var clock = new RerunTimelineClock();
        var ticks = new ConcurrentBag<long>();
        Parallel.For(0, 4, _ =>
        {
            for (var i = 0; i < 1000; i++)
                ticks.Add(clock.Capture().GetLogTick());
        });
        Assert.Equal(4000, ticks.Distinct().Count());
        Assert.Equal(4000L, ticks.Max());
    }

    [Fact]
    public void ActiveUserTimelinesExcludeBuiltInsAndFollowReset()
    {
        var clock = new RerunTimelineClock();
        Assert.Empty(clock.ActiveUserTimelines());

        clock.Set("source_time", 100, RerunTimelineKind.TimestampNs);
        clock.Set("log_tick", 1, RerunTimelineKind.Sequence);
        clock.Set("log_time", 200, RerunTimelineKind.TimestampNs);
        Assert.Empty(clock.ActiveUserTimelines());

        clock.Set("step", 0, RerunTimelineKind.Sequence);
        clock.Set("episode", 1, RerunTimelineKind.Sequence);
        Assert.Equal(new[] { "episode", "step" }, clock.ActiveUserTimelines().OrderBy(name => name));

        clock.Reset("step");
        Assert.Equal(new[] { "episode" }, clock.ActiveUserTimelines());

        clock.ResetAll();
        Assert.Empty(clock.ActiveUserTimelines());
    }
}
