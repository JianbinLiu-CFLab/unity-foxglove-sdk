// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Exercises Entity Path Tests behavior for release and regression validation.

// Entity path tests
using Xunit;
using Unity.RerunSDK.Core;
/// <summary>
/// Regression tests for Entity Path Tests.
/// </summary>
public class EntityPathTests
{
    [Fact]
    public void Root_path_is_slash()
    {
        var p = new RerunEntityPath("/");
        Assert.Equal("/", p.Value);
    }

    [Fact]
    public void Simple_path_normalized()
    {
        var p = new RerunEntityPath("world/cube");
        Assert.Equal("world/cube", p.Value);
    }

    [Fact]
    public void Leading_and_trailing_slashes_trimmed()
    {
        var p = new RerunEntityPath("//world/cube//");
        Assert.Equal("world/cube", p.Value);
    }

    [Fact]
    public void Empty_path_is_root()
    {
        var p = new RerunEntityPath("");
        Assert.Equal("/", p.Value);
    }

    [Fact]
    public void Empty_segment_throws()
    {
        Assert.Throws<System.ArgumentException>(() => new RerunEntityPath("world//cube"));
    }

    // The expected values come from rerun.escape_entity_path_part of rerun-sdk 0.31.4.
    [Theory]
    [InlineData("Demo Points", "Demo\\ Points")]
    [InlineData("Cube (1)", "Cube\\ \\(1\\)")]
    [InlineData("x:y,z", "x\\:y\\,z")]
    [InlineData("a\\b", "a\\\\b")]
    [InlineData("tab\tz", "tab\\tz")]
    [InlineData("\u673A\u68B0\u81C2", "\u673A\u68B0\u81C2")]
    [InlineData("\uFF08\u5DE6\uFF09", "\\u{FF08}\u5DE6\\u{FF09}")]
    [InlineData("\U00020000", "\U00020000")]
    [InlineData("\U0001F600", "\\u{1F600}")]
    [InlineData("a_b-c.9", "a_b-c.9")]
    public void NamesAreEscapedLikeTheOfficialLibrary(string name, string expected)
    {
        Assert.Equal("world/" + expected, RerunEntityPath.FromString("world/" + name).Value);
        Assert.Equal("world/" + expected, RerunEntityPath.Child("world", name));
    }

    [Fact]
    public void Double_underscore_prefix_rewritten()
    {
        var p = new RerunEntityPath("__reserved/path");
        Assert.StartsWith("_user", p.Value);
    }
}
