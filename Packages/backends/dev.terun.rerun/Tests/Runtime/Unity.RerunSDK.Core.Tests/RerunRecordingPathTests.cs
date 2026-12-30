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
}
