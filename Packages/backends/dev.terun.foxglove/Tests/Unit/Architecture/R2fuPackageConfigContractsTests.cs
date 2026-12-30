// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    public sealed class R2fuPackageConfigContractsTests
    {
        private const string R2fuPackageRoot = "Packages/ros2/dev.terun.ros2.native";

        [Fact]
        public void NativeAndEditorAsmdefsEnforceExpectedBoundaries()
        {
            using (var doc = StructuredConfigContract.LoadJsonDocument(
                       R2fuPackageRoot + "/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"))
            {
                var refs = doc.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity.FoxgloveSDK", refs);
                Assert.Contains("Unity2Foxglove.Ros2ForUnity.Runtime", refs);
                Assert.DoesNotContain("Unity.FoxgloveSDK.Runtime", refs);

                var constraints = doc.RootElement.GetProperty("defineConstraints")
                    .EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToArray();
                Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", constraints);
                Assert.DoesNotMatch("JAZZY_WIN64_PACKAGE|LYRICAL_WIN64_PACKAGE", doc.RootElement.GetRawText());
            }

            foreach (var asmdef in new[]
                     {
                         R2fuPackageRoot + "/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef",
                         R2fuPackageRoot + "/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef",
                     })
            {
                using var doc = StructuredConfigContract.LoadJsonDocument(asmdef);
                Assert.True(doc.RootElement.GetProperty("autoReferenced").GetBoolean());
            }

            using (var editorDoc = StructuredConfigContract.LoadJsonDocument(
                       R2fuPackageRoot + "/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef"))
            {
                var refs = editorDoc.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity.FoxgloveSDK.Editor", refs);
                Assert.Empty(editorDoc.RootElement.GetProperty("defineConstraints").EnumerateArray());
            }
        }

        [Fact]
        public void R2fuPackageReadmeDocumentsPlatformAndFailureContracts()
        {
            var readme = MarkdownContractDocument.LoadRepositoryFile(R2fuPackageRoot + "/README.md");
            Assert.DoesNotContain(readme.ProseLines, l =>
                Regex.IsMatch(l, "set the symbol manually for external imports", RegexOptions.CultureInvariant)
                || Regex.IsMatch(l, @"For an external, non-package ROS2 For Unity import, add that symbol manually\.", RegexOptions.CultureInvariant));
            Assert.True(
                readme.InlineCodeTokens.Any(t => Regex.IsMatch(t, @"manifest\.json", RegexOptions.CultureInvariant))
                || readme.Links.Any(l => Regex.IsMatch(l.Target, @"manifest\.json", RegexOptions.CultureInvariant)));
            Assert.Contains(readme.ProseLines, l => Regex.IsMatch(l, "candidate runtime packages", RegexOptions.CultureInvariant));
            Assert.Contains(readme.ProseLines, l => Regex.IsMatch(l, "external source-only adapter samples", RegexOptions.CultureInvariant));

            var lines = new List<string>(readme.ProseLines);
            foreach (var block in readme.CodeBlocks)
                lines.AddRange(block.Lines);
            foreach (var token in new[]
                     {
                         "WindowsStandalone64",
                         "ROS domain IDs are discovery isolation, not authentication",
                         "FOXR2F007",
                         "4 MiB",
                         "CopyFailed",
                     })
            {
                Assert.Contains(lines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }
        }

        [Fact]
        public void ImportedMazeDemoReadmeDocumentsCameraInfoTopic()
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var sdkSamplesBase = Path.Combine(repoRoot, "Unity2Foxglove", "Assets", "Samples", "Unity2Foxglove SDK");
            var versionDirs = Directory.GetDirectories(sdkSamplesBase)
                .Where(d => Directory.Exists(Path.Combine(d, "Virtual LiDAR Maze Demo")))
                .ToArray();
            Assert.Single(versionDirs);
            var readmePath = Path.Combine(versionDirs[0], "Virtual LiDAR Maze Demo", "README.md");
            Assert.Contains(File.ReadLines(readmePath), l => l.IndexOf("/unity/sensor/camera/camera_info", StringComparison.Ordinal) >= 0);
        }
    }
}
