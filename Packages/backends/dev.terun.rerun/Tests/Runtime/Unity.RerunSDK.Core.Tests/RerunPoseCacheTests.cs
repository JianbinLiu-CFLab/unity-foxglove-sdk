// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Verifies session isolation, capture ordering, pending rollback, and timeline awareness in RerunPoseCache.

using System.Collections.Concurrent;
using Unity.RerunSDK.Core;
using Xunit;

public sealed class RerunPoseCacheTests
{
    private static RerunPose3D MakeTranslation(float x, float y = 0f, float z = 0f)
        => new RerunPose3D(x, y, z, 0f, 0f, 0f, 1f);

    private static RerunTimelineSnapshot SnapshotWith(long tick, params (string Name, long Value)[] userTimelines)
    {
        var snapshot = RerunTimelineSnapshot.Create(tick * 1000L, logTick: tick);
        foreach (var (name, value) in userTimelines)
            snapshot.Set(name, value, RerunTimelineKind.Sequence);
        return snapshot;
    }

    [Fact]
    public void SessionsMaintainIsolatedPoseCaches()
    {
        var pathA = Path.GetTempFileName();
        var pathB = Path.GetTempFileName();
        try
        {
            using var sessionA = new RerunOutputSession(new RerunOutputSessionOptions
            {
                RrdPath = pathA,
                KeepExistingFiles = false
            });
            using var sessionB = new RerunOutputSession(new RerunOutputSessionOptions
            {
                RrdPath = pathB,
                KeepExistingFiles = false
            });

            var t1 = SnapshotWith(1);
            var writtenA = sessionA.WritePose("world/robot", 10f, 0f, 0f, 0f, 0f, 0f, 1f, t1, out _);
            Assert.Equal(RerunOutputs.File, writtenA);

            // Session A stops and Session B is already active before A's late cache update arrives.
            sessionA.Stop();
            sessionA.PoseCache.Add("world/robot", MakeTranslation(10f), writtenA, t1, isStatic: false, order: 1);

            var placeInB = sessionB.PoseCache.ResolvePlaces(
                "world/robot/cloud", RerunOutputs.File, Array.Empty<string>(), out var conflicts);
            Assert.Null(conflicts);
            Assert.Equal(RerunPose3D.Identity, placeInB.Single().Place);
        }
        finally
        {
            if (File.Exists(pathA)) File.Delete(pathA);
            if (File.Exists(pathB)) File.Delete(pathB);
        }
    }

    [Fact]
    public void EarlierCapturedPoseCompletingLateDoesNotOverwriteNewerPose()
    {
        var cache = new RerunPoseCache();
        var olderTime = SnapshotWith(1);
        var newerTime = SnapshotWith(2);

        // Pose captured at tick 2 finishes before pose captured at tick 1.
        cache.Add("world/robot", MakeTranslation(20f), RerunOutputs.File, newerTime, isStatic: false, order: 2);
        cache.Add("world/robot", MakeTranslation(10f), RerunOutputs.File, olderTime, isStatic: false, order: 1);

        Assert.Equal(MakeTranslation(20f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud"));
    }

    [Fact]
    public void StaticPosesRespectCommitOrderAndSurviveClear()
    {
        var cache = new RerunPoseCache();
        var empty = new RerunTimelineSnapshot();

        cache.Add("world/robot", MakeTranslation(25f), RerunOutputs.File, empty, isStatic: true, order: 2);
        cache.Add("world/robot", MakeTranslation(5f), RerunOutputs.File, empty, isStatic: true, order: 1);
        cache.Remove("world", recursive: true, RerunOutputs.File, SnapshotWith(10), order: 10);

        Assert.Equal(MakeTranslation(25f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud"));
        Assert.Equal(MakeTranslation(25f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud", "step"));
    }

    [Fact]
    public void ClearAndPoseOrderingPreventStaleResurrectionAndStaleWipe()
    {
        var cache = new RerunPoseCache();

        // Clear at tick 2 completes before pose at tick 1 -> pose 1 must not resurrect.
        cache.Remove("world", recursive: true, RerunOutputs.File, SnapshotWith(2), order: 2);
        cache.Add("world/robot", MakeTranslation(10f), RerunOutputs.File, SnapshotWith(1), isStatic: false, order: 1);
        Assert.Equal(RerunPose3D.Identity, cache.PlaceOn(RerunOutputs.File, "world/robot/cloud"));

        // Pose at tick 4 completes before clear at tick 3 -> clear 3 must not wipe pose 4.
        cache.Add("world/robot", MakeTranslation(40f), RerunOutputs.File, SnapshotWith(4), isStatic: false, order: 4);
        cache.Remove("world", recursive: true, RerunOutputs.File, SnapshotWith(3), order: 3);
        Assert.Equal(MakeTranslation(40f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud"));

        // Escaped-slash ancestor clear handles robot\/ -> robot\//arm cleanly.
        cache.Add("robot\\//arm", MakeTranslation(7f), RerunOutputs.File, SnapshotWith(5), isStatic: false, order: 5);
        cache.Remove("robot\\/", recursive: true, RerunOutputs.File, SnapshotWith(6), order: 6);
        Assert.Equal(RerunPose3D.Identity, cache.PlaceOn(RerunOutputs.File, "robot\\//arm"));
    }

    [Fact]
    public void PendingPoseRollbackRestoresPriorStatePerOutputAndHandlesOutOfOrderArrival()
    {
        var cache = new RerunPoseCache();
        var t1 = SnapshotWith(1);
        var t2 = SnapshotWith(2);
        var t3 = SnapshotWith(3);

        cache.Add("world/Cart", MakeTranslation(10f), RerunOutputs.All, t1, isStatic: false, order: 1);

        // Pending pose at tick 3 is added optimistically for both outputs.
        cache.AddPending("world/Cart", MakeTranslation(30f), RerunOutputs.All, t3, order: 3, subOrder: 0);
        Assert.Equal(MakeTranslation(30f), cache.PlaceOn(RerunOutputs.File, "world/Cart"));
        Assert.Equal(MakeTranslation(30f), cache.PlaceOn(RerunOutputs.Live, "world/Cart"));

        // Out-of-order confirmed pose at tick 2 arrives while tick 3 is still pending.
        cache.Add("world/Cart", MakeTranslation(20f), RerunOutputs.All, t2, isStatic: false, order: 2);
        Assert.Equal(MakeTranslation(30f), cache.PlaceOn(RerunOutputs.File, "world/Cart"));

        // File fails tick 3 while Live accepts tick 3 -> File rolls back to tick 2, Live confirms tick 3.
        cache.CompletePending("world/Cart", t3, order: 3, subOrder: 0, written: RerunOutputs.Live, expected: RerunOutputs.All);
        Assert.Equal(MakeTranslation(20f), cache.PlaceOn(RerunOutputs.File, "world/Cart"));
        Assert.Equal(MakeTranslation(30f), cache.PlaceOn(RerunOutputs.Live, "world/Cart"));
    }

    [Fact]
    public void DuplicateSiblingPendingEntriesConfirmAndRollbackIndependently()
    {
        var cache = new RerunPoseCache();
        var t1 = SnapshotWith(1);

        cache.AddPending("world/Tool", MakeTranslation(1f), RerunOutputs.File, t1, order: 1, subOrder: 0);
        cache.AddPending("world/Tool", MakeTranslation(2f), RerunOutputs.File, t1, order: 1, subOrder: 1);
        Assert.Equal(MakeTranslation(2f), cache.PlaceOn(RerunOutputs.File, "world/Tool"));

        cache.CompletePending("world/Tool", t1, order: 1, subOrder: 1, written: RerunOutputs.None, expected: RerunOutputs.File);
        Assert.Equal(MakeTranslation(1f), cache.PlaceOn(RerunOutputs.File, "world/Tool"));

        cache.CompletePending("world/Tool", t1, order: 1, subOrder: 0, written: RerunOutputs.File, expected: RerunOutputs.File);
        Assert.Equal(MakeTranslation(1f), cache.PlaceOn(RerunOutputs.File, "world/Tool"));
    }

    [Fact]
    public void TimelineResetDivergenceIsDetectedOncePerTimelineAndResolvedWhenRepublished()
    {
        var cache = new RerunPoseCache();
        var stepActive = new[] { "step" };

        // Step 0: parent at x=10 on both built-in and 'step'.
        cache.Add("world/robot", MakeTranslation(10f), RerunOutputs.File, SnapshotWith(1, ("step", 0)), false, 1);

        // ResetTime("step"): parent at x=20 on built-in ONLY.
        cache.Add("world/robot", MakeTranslation(20f), RerunOutputs.File, SnapshotWith(2), false, 2);

        // While 'step' is inactive, no conflict exists.
        cache.ResolvePlaces("world/robot/cloud", RerunOutputs.File, Array.Empty<string>(), out var whileReset);
        Assert.Null(whileReset);

        // Re-activating 'step' reveals the divergence between built-in (20) and 'step' (10).
        Assert.Equal(RerunOutputs.None, cache.OutputsWithConsistentPose("world/robot", stepActive));
        Assert.Equal(MakeTranslation(20f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud", null));
        Assert.Equal(MakeTranslation(10f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud", "step"));

        // Unrelated entity has no conflict.
        cache.ResolvePlaces("world/other/cloud", RerunOutputs.File, stepActive, out var unrelatedConflicts);
        Assert.Null(unrelatedConflicts);

        // Descendant of world/robot reports 'step' once per session.
        cache.ResolvePlaces("world/robot/cloud", RerunOutputs.File, stepActive, out var firstConflicts);
        Assert.Equal(new[] { "step" }, firstConflicts);

        cache.ResolvePlaces("world/robot/cloud", RerunOutputs.File, stepActive, out var secondConflicts);
        Assert.Null(secondConflicts);

        // Logging parent again on 'step' restores full consistency.
        cache.Add("world/robot", MakeTranslation(20f), RerunOutputs.File, SnapshotWith(3, ("step", 1)), false, 3);
        Assert.Equal(RerunOutputs.File, cache.OutputsWithConsistentPose("world/robot", stepActive));
        Assert.Equal(MakeTranslation(20f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud", "step"));
    }

    [Fact]
    public void ClearWhileTimelineResetCreatesDetectableDivergenceOnReactivation()
    {
        var cache = new RerunPoseCache();
        cache.Add("world/robot", MakeTranslation(10f), RerunOutputs.File, SnapshotWith(1, ("step", 0)), false, 1);
        cache.Remove("world/robot", recursive: false, RerunOutputs.File, SnapshotWith(2), order: 2);

        Assert.Equal(RerunPose3D.Identity, cache.PlaceOn(RerunOutputs.File, "world/robot/cloud", null));
        Assert.Equal(MakeTranslation(10f), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud", "step"));

        cache.ResolvePlaces("world/robot/cloud", RerunOutputs.File, new[] { "step" }, out var conflicts);
        Assert.Equal(new[] { "step" }, conflicts);
    }

    [Fact]
    public void PinholeTrackingFollowsClearStaticAndActiveTimelines()
    {
        var cache = new RerunPoseCache();
        var step = new[] { "step" };

        Assert.False(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, Array.Empty<string>()));
        cache.RecordPinhole("world/cam", RerunOutputs.File, SnapshotWith(1), isStatic: false, order: 1);
        Assert.True(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, Array.Empty<string>()));
        Assert.False(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, step));

        cache.RecordPinhole("world/cam", RerunOutputs.File, SnapshotWith(2, ("step", 0)), isStatic: false, order: 2);
        Assert.True(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, step));

        cache.Remove("world", recursive: true, RerunOutputs.File, SnapshotWith(3, ("step", 1)), order: 3);
        Assert.False(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, Array.Empty<string>()));
        Assert.False(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, step));

        cache.RecordPinhole("world/cam", RerunOutputs.File, new RerunTimelineSnapshot(), isStatic: true, order: 4);
        cache.Remove("world", recursive: true, RerunOutputs.File, SnapshotWith(5, ("step", 2)), order: 5);
        Assert.True(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, step));
    }

    [Fact]
    public void ALensOfAnEarlierRowIsNotTheLensOfTheLatestOne()
    {
        var cache = new RerunPoseCache();
        var step = new[] { "step" };
        cache.RecordPinhole("world/cam", RerunOutputs.File, SnapshotWith(1, ("step", 0)), isStatic: false, order: 1);
        Assert.True(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, step));

        cache.RecordPinhole("world/cam", RerunOutputs.File, SnapshotWith(2), isStatic: false, order: 2);
        Assert.False(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, step));

        cache.RecordPinhole("world/cam", RerunOutputs.File, SnapshotWith(3, ("step", 1)), isStatic: false, order: 3);
        Assert.True(cache.HasConsistentPinhole("world/cam", RerunOutputs.File, step));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyLaterClearsDoNotBringBackAClearedPoseOrLens(bool recursive)
    {
        var cache = new RerunPoseCache();
        var step = new[] { "step" };
        var beforeTheClear = SnapshotWith(1, ("step", 1));
        const int clears = 5000;
        for (var i = 2; i <= clears; i++)
        {
            var path = i == 2 ? recursive ? "world" : "world/robot" : "other/" + i;
            cache.Remove(path, recursive, RerunOutputs.File, SnapshotWith(i, ("step", i)), order: i);
        }

        cache.Add("world/robot", MakeTranslation(1f), RerunOutputs.File, beforeTheClear, isStatic: false, order: 1);
        cache.RecordPinhole("world/robot", RerunOutputs.File, beforeTheClear, isStatic: false, order: 1);
        Assert.Equal(RerunPose3D.Identity, cache.PlaceOn(RerunOutputs.File, "world/robot"));
        Assert.Equal(RerunPose3D.Identity, cache.PlaceOn(RerunOutputs.File, "world/robot", "step"));
        Assert.False(cache.HasConsistentPinhole("world/robot", RerunOutputs.File, Array.Empty<string>()));

        var afterAllClears = SnapshotWith(clears + 1, ("step", clears + 1));
        cache.Add("world/robot", MakeTranslation(2f), RerunOutputs.File, afterAllClears, isStatic: false, order: clears + 1);
        cache.RecordPinhole("world/robot", RerunOutputs.File, afterAllClears, isStatic: false, order: clears + 1);
        Assert.Equal(RerunOutputs.File, cache.OutputsWithConsistentPose("world/robot", step));
        Assert.True(cache.HasConsistentPinhole("world/robot", RerunOutputs.File, step));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyClearsOfOtherEntitiesDoNotTakeAwayALatePoseOrLens(bool recursive)
    {
        var cache = new RerunPoseCache();
        var step = new[] { "step" };
        var beforeTheClears = SnapshotWith(1, ("step", 1));
        for (var i = 2; i <= 5000; i++)
            cache.Remove("other/" + i, recursive, RerunOutputs.File, SnapshotWith(i, ("step", i)), order: i);

        cache.Add("world/robot", MakeTranslation(1f), RerunOutputs.File, beforeTheClears, isStatic: false, order: 1);
        cache.RecordPinhole("world/robot", RerunOutputs.File, beforeTheClears, isStatic: false, order: 1);
        Assert.Equal(MakeTranslation(1f), cache.PlaceOn(RerunOutputs.File, "world/robot"));
        Assert.Equal(MakeTranslation(1f), cache.PlaceOn(RerunOutputs.File, "world/robot", "step"));
        Assert.Equal(RerunOutputs.File, cache.OutputsWithConsistentPose("world/robot", step));
        Assert.True(cache.HasConsistentPinhole("world/robot", RerunOutputs.File, step));
    }

    [Fact]
    public void AReservedPoseThatWasClearedStaysAwayWhenItIsWrittenAfterManyClears()
    {
        var cache = new RerunPoseCache();
        cache.AddPending("world/robot", MakeTranslation(1f), RerunOutputs.File, SnapshotWith(1), order: 1, subOrder: 0);
        cache.Remove("world/robot", recursive: false, RerunOutputs.File, SnapshotWith(2), order: 2);
        for (var i = 3; i < 5000; i++)
            cache.Remove("other/" + i, recursive: false, RerunOutputs.File, SnapshotWith(i), order: i);

        cache.CompletePending("world/robot", SnapshotWith(1), 1, 0, written: RerunOutputs.File, expected: RerunOutputs.File);
        Assert.Equal(RerunPose3D.Identity, cache.PlaceOn(RerunOutputs.File, "world/robot"));
    }

    [Fact]
    public void ASmallTurnIsAnotherPose()
    {
        var cache = new RerunPoseCache();
        var turned = new RerunPose3D(0f, 0f, 0f, 0f, 0.001f, 0f, 0.9999995f);
        cache.Add("world/robot", MakeTranslation(0f), RerunOutputs.File, SnapshotWith(1, ("step", 0)), false, 1);
        cache.Add("world/robot", turned, RerunOutputs.File, SnapshotWith(2), false, 2);
        cache.Add("world/robot", MakeTranslation(0f), RerunOutputs.Live, SnapshotWith(3), false, 3);

        Assert.Equal(RerunOutputs.None, cache.OutputsWithConsistentPose("world/robot", new[] { "step" }));
        Assert.Equal(2, cache.ResolvePlaces("world/robot", RerunOutputs.All, Array.Empty<string>(), out _).Length);
    }

    [Fact]
    public void ConcurrentOutOfOrderPoseUpdatesConvergeToHighestCaptureOrder()
    {
        var cache = new RerunPoseCache();
        var clock = new RerunTimelineClock();
        const int totalWrites = 400;
        var captures = new ConcurrentBag<(long Tick, RerunTimelineSnapshot Snapshot)>();

        Parallel.For(0, totalWrites, _ =>
        {
            var snap = clock.Capture(1000L);
            var tick = snap.CaptureOrder;
            captures.Add((tick, snap));
        });

        // Apply captured poses in randomized parallel completion order.
        Parallel.ForEach(captures.OrderBy(entry => entry.Tick % 17), entry =>
        {
            cache.Add("world/robot", MakeTranslation(entry.Tick), RerunOutputs.File, entry.Snapshot, false, entry.Tick);
        });

        Assert.Equal(MakeTranslation(totalWrites), cache.PlaceOn(RerunOutputs.File, "world/robot/cloud"));
    }

    [Fact]
    public void WritePoseAssignsStrictlyIncreasingCommitOrderForAcceptedRows()
    {
        var file = Path.GetTempFileName();
        try
        {
            using var session = new RerunOutputSession(new RerunOutputSessionOptions
            {
                RrdPath = file,
                KeepExistingFiles = false
            });
            var orders = new ConcurrentBag<long>();
            Parallel.For(0, 64, i =>
            {
                var written = session.WritePose(
                    "world/static", i, 0f, 0f, 0f, 0f, 0f, 1f, new RerunTimelineSnapshot(), out var order);
                Assert.Equal(RerunOutputs.File, written);
                orders.Add(order);
            });

            var sorted = orders.OrderBy(o => o).ToArray();
            Assert.Equal(64, sorted.Distinct().Count());
            Assert.Equal(1L, sorted[0]);
            Assert.Equal(64L, sorted[^1]);
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public void TransformedByComposesRotationsAndTreatsNegatedQuaternionAsEqual()
    {
        var halfSqrt2 = MathF.Sqrt(0.5f);
        // 90 degrees around +Y rotates (0, 0, 1) -> (1, 0, 0).
        var parent = new RerunPose3D(10f, 2f, 3f, 0f, halfSqrt2, 0f, halfSqrt2);
        var child = new RerunPose3D(0f, 0f, 4f, 0f, 0f, 0f, 1f);
        var composed = child.TransformedBy(parent);

        Assert.InRange(composed.Px, 13.999f, 14.001f);
        Assert.InRange(composed.Py, 1.999f, 2.001f);
        Assert.InRange(composed.Pz, 2.999f, 3.001f);

        var negated = new RerunPose3D(
            composed.Px, composed.Py, composed.Pz,
            -composed.Rx, -composed.Ry, -composed.Rz, -composed.Rw);
        Assert.True(composed.AlmostEquals(negated));
    }
}
