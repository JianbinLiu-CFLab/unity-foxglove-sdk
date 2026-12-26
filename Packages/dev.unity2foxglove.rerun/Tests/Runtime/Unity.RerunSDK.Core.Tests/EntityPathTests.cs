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

    // The expected values are the paths that rerun-sdk 0.31.4 records for these texts.
    [Theory]
    [InlineData("/world/Robot", "world/Robot")]
    [InlineData("world/Robot/", "world/Robot")]
    [InlineData("world//Robot", "world/Robot")]
    [InlineData("//", "")]
    [InlineData("a b", "a\\ b")]
    [InlineData("a\\ b", "a\\ b")]
    [InlineData("(1)", "\\(1\\)")]
    [InlineData("\\(1\\)", "\\(1\\)")]
    [InlineData("a\\/b/c", "a\\/b/c")]
    [InlineData("a\\\\/b", "a\\\\/b")]
    [InlineData("a\\b", "ab")]
    [InlineData("a\\-b", "a-b")]
    [InlineData("tab\tz", "tab\\tz")]
    [InlineData("tab\\tz", "tab\\tz")]
    [InlineData("x\\u{4F60}", "x\u4F60")]
    [InlineData("x\\u{zz}", "x\\\\u\\{zz\\}")]
    [InlineData("x\\u12", "x\\\\u12")]
    [InlineData("x\\u{", "x\\\\u\\{")]
    [InlineData("x\\u{41}", "x\\\\u\\{41\\}")]
    [InlineData("x\\u{000041}", "x\\\\u\\{000041\\}")]
    [InlineData("x\\u{D83D}", "x\\\\u\\{D83D\\}")]
    [InlineData("x\\u{110000}", "x\\\\u\\{110000\\}")]
    [InlineData("end\\", "end\\\\")]
    public void SpellingsOfOneEntityHaveTheSameCanonicalPath(string path, string expected)
    {
        Assert.Equal(expected, RerunEntityPath.Canonical(path));
        Assert.Equal(expected, RerunEntityPath.Canonical(expected));
    }

    // The official library writes these characters like this, but does not read them again.
    [Theory]
    [InlineData("x\U0001F600", "x\\u{1F600}")]
    [InlineData("x\\u{1F600}/b", "x\\u{1F600}/b")]
    [InlineData("\\u{10FFFF}", "\\u{10FFFF}")]
    public void LargeCodePointsKeepTheirCanonicalPath(string path, string expected)
    {
        Assert.Equal(expected, RerunEntityPath.Canonical(path));
        Assert.Equal(expected, RerunEntityPath.Canonical(expected));
    }

    [Theory]
    [InlineData("a/b/c", "a/b")]
    [InlineData("a", "")]
    [InlineData("", "")]
    [InlineData("a/b\\/c", "a")]
    [InlineData("a/b\\\\/c", "a/b\\\\")]
    [InlineData("\\/name", "")]
    [InlineData("\\/name/part", "\\/name")]
    [InlineData("\\\\/name", "\\\\")]
    public void SlashesInNamesDoNotEndTheParent(string path, string parent)
        => Assert.Equal(parent, RerunEntityPath.ParentOf(path));

    [Theory]
    [InlineData("robot\\/", "arm", "robot\\//arm")]
    [InlineData("robot\\///", "arm", "robot\\//arm")]
    [InlineData("robot\\\\/", "arm", "robot\\\\/arm")]
    [InlineData("\\/", "arm", "\\//arm")]
    [InlineData("world/", "arm", "world/arm")]
    [InlineData("world///", "arm", "world/arm")]
    [InlineData("/", "arm", "/arm")]
    public void ChildPreservesTrailingEscapedSlashes(string parent, string childName, string expected)
    {
        var combined = RerunEntityPath.Child(parent, childName);
        Assert.Equal(expected, combined);
        if (parent != "/")
        {
            var canonical = RerunEntityPath.Canonical(combined);
            Assert.Equal(RerunEntityPath.Canonical(parent), RerunEntityPath.ParentOf(canonical));
        }
    }

    [Fact]
    public void Double_underscore_prefix_rewritten()
    {
        var p = new RerunEntityPath("__reserved/path");
        Assert.StartsWith("_user", p.Value);
    }
}
