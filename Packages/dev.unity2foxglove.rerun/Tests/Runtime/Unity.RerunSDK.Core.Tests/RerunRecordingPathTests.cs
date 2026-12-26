// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.RerunSDK.Core;
using Xunit;

public sealed class RerunRecordingPathTests
{
    private const string Stamp = "20261225_101112_1234567Z";
    private static readonly DateTime Now = new DateTime(2026, 12, 25, 10, 11, 12, DateTimeKind.Utc).AddTicks(1234567);
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "project");
    private static readonly string Data = Path.Combine(Path.GetTempPath(), "data");

    [Theory]
    [InlineData("", "unity_recording", "project/Recordings/unity_recording_" + Stamp + ".rrd")]
    [InlineData("  ", " run ", "project/Recordings/run_" + Stamp + ".rrd")]
    [InlineData("../build/RRD", "a", "build/RRD/a_" + Stamp + ".rrd")]
    [InlineData(".", "", "project/" + Stamp + ".rrd")]
    [InlineData("{PERSISTENT}/runs", "a", "data/runs/a_" + Stamp + ".rrd")]
    [InlineData("day/{TIMESTAMP}", "a", "project/day/" + Stamp + "/a_" + Stamp + ".rrd")]
    public void BuildPlacesTheFile(string directory, string prefix, string expected)
    {
        Assert.Equal(
            Path.GetFullPath(Path.Combine(Path.GetTempPath(), expected)),
            RerunRecordingPath.Build(directory, prefix, Project, Data, Now));
    }

    [Fact]
    public void AbsoluteFolderIsKept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "elsewhere");
        Assert.Equal(
            Path.Combine(folder, "a_" + Stamp + ".rrd"),
            RerunRecordingPath.Build(folder, "a", Project, Data, Now));
    }

    [Theory]
    [InlineData("../build/RRD/unity_recording_{TIMESTAMP}.rrd", "../build/RRD", "unity_recording")]
    [InlineData("{PERSISTENT}/unity_recording.rrd", "../build/RRD", "unity_recording")]
    [InlineData("{PERSISTENT}/runs/a_{TIMESTAMP}.rrd", "{PERSISTENT}/runs", "a")]
    [InlineData(@"D:\data\fixed.rrd", "D:/data", "fixed")]
    [InlineData(@"D:\fixed.RRD", "D:/", "fixed")]
    [InlineData("/fixed.rrd", "/", "fixed")]
    [InlineData("../RRD/{TIMESTAMP}/x.rrd", "../RRD/{TIMESTAMP}", "x")]
    [InlineData("run_{TIMESTAMP}_a.rrd", ".", "run_a")]
    [InlineData("{TIMESTAMP}.rrd", ".", "")]
    [InlineData(" out/v1.2 ", "out", "v1.2")]
    public void MigrationKeepsTheFolder(string legacy, string directory, string prefix)
    {
        Assert.True(RerunRecordingPath.TryMigrate(legacy, out var movedDirectory, out var movedPrefix));
        Assert.Equal((directory, prefix), (movedDirectory, movedPrefix));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NothingToMigrate(string? legacy)
    {
        Assert.False(RerunRecordingPath.TryMigrate(legacy, out _, out _));
    }
}
