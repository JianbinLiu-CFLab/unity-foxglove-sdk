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
    public void ResetAllRestartsTheTick()
    {
        var clock = new RerunTimelineClock();
        clock.Set("frame", 7, RerunTimelineKind.Sequence);
        clock.Capture();
        clock.ResetAll();
        var entries = clock.Capture().ToEntries();
        Assert.Equal(1L, entries.Single(entry => entry.Name == "log_tick").Value);
        Assert.DoesNotContain(entries, entry => entry.Name == "frame");
    }

    [Fact]
    public void OneFrameSharesOneTime()
    {
        var clock = new RerunTimelineClock();
        var first = clock.FrameTimeNs(10, 0.5f);
        Thread.Sleep(2);
        Assert.Equal(first, clock.FrameTimeNs(10, 0.5f));
        Assert.InRange(clock.FrameTimeNs(11, 0.5f), first + 1_000_000, first + 10_000_000_000);
    }

    [Fact]
    public void FixedStepsHaveTheirOwnTime()
    {
        var clock = new RerunTimelineClock();
        var times = Enumerable.Range(0, 1000).Select(step => clock.FrameTimeNs(10, step * 0.02f)).ToArray();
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
}
