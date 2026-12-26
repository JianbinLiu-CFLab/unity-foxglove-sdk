// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class Phase173109ReviewTests
    {
        [Fact]
        public void RemoteGatewayNoticesCarryPreviewRedistributionBoundary()
        {
            var notice = TestSources.Text(
                "Packages/dev.unity2foxglove.remotegateway.win64/THIRD_PARTY_NOTICES.md");

            Assert.Contains("Preview redistribution boundary", notice);
            Assert.DoesNotContain("Before publishing this package", notice);
        }

        [Fact]
        public void Ros2RuntimePackagesDeclareSiblingConflictMetadata()
        {
            AssertSiblingConflicts(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/package.json",
                "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64",
                "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64");
            AssertSiblingConflicts(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/package.json",
                "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
                "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64");
            AssertSiblingConflicts(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/package.json",
                "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
                "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64");
        }

        [Fact]
        public void RuntimeIdentityValidationDoesNotHardcodeSiblingConflictCount()
        {
            var root = CSharpSyntaxTree.ParseText(
                TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs"),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetRoot();

            Assert.False(root.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("conflicts.Count"))
                    && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("2"))));
            Assert.True(root.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.EqualsExpression)
                    && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("conflicts.Count"))
                    && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("0"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => c.Expression is MemberAccessExpressionSyntax m
                    && m.Name.Identifier.ValueText == "Distinct"
                    && c.ArgumentList.Arguments.Count == 1
                    && SyntaxFactory.AreEquivalent(
                        c.ArgumentList.Arguments[0].Expression,
                        SyntaxFactory.ParseExpression("StringComparer.Ordinal"))));
        }

        private static void AssertSiblingConflicts(string relativePath, params string[] expected)
        {
            using var document = JsonDocument.Parse(TestSources.Text(relativePath));
            Assert.True(
                document.RootElement.TryGetProperty("unity2foxgloveConflicts", out var conflicts)
                    && conflicts.ValueKind == JsonValueKind.Array,
                "Missing unity2foxgloveConflicts array: " + relativePath);
            var actual = conflicts.EnumerateArray().Select(item => item.GetString()).ToArray();
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void Ros2RuntimeAssemblyNameIsSharedByDesign()
        {
            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.HumbleWin64.asmdef",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.LyricalWin64.asmdef"
            })
            {
                using var doc = JsonDocument.Parse(TestSources.Text(path));
                Assert.True(doc.RootElement.TryGetProperty("name", out var nameProp));
                Assert.Equal("Unity2Foxglove.Ros2ForUnity.Runtime", nameProp.GetString());
            }

            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/README.md",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/README.md",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/README.md"
            })
            {
                var readme = TestSources.Text(path);
                Assert.True(HasPhraseOrdinal(readme, "intentionally named `Unity2Foxglove.Ros2ForUnity.Runtime`"));
                Assert.True(HasPhraseOrdinal(readme, "one-runtime policy and package conflict metadata"));
            }
        }

        [Fact]
        public void TerunGeneratedLinkXmlIsIgnoredAndDemoLinkCopyIsRemoved()
        {
            var gitignoreLines = TestSources.Text(".gitignore")
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            Assert.True(gitignoreLines.Any(line => string.Equals(line.Trim(), "Unity2Foxglove/Assets/Terun_link.xml", StringComparison.Ordinal)));
            Assert.False(File.Exists(Path.Combine(FindRepoRoot(), "Unity2Foxglove", "Assets", "link.xml")));
        }

        [Fact]
        public void SourceReadingUnitTestsSupportGitWorktreesWithoutLocalBootstrapFiles()
        {
            var worktreeLocatorSources = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/GeneratedProtoScriptMetaTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/UnityDemoEditorExperimentalTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/ConformancePerformanceOptimizationTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/FoxgloveManagerStructureTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/Phase173089ReviewTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/Phase173090ReviewTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/RemoteTimelineOptimizationTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Mcap/McapAttachmentAndSummaryCrcTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Schemas/SceneUpdateSchemaDefinitionTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/CameraDiagnosticsAttributionTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/PointCloudHotPathAllocationTests.cs",
            };

            foreach (var path in worktreeLocatorSources)
            {
                var source = TestSources.Text(path);
                Assert.Matches(@"File\.Exists\(Path\.Combine\([^)]*,\s*""\.git""\)\)", source);
            }

            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Ros2ForUnity/TerunRos2InterfacePackagePreflightTests.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Ros2ForUnity/TerunRos2InterfacePackageWriterTests.cs",
            })
            {
                var syntax = CSharpSyntaxTree.ParseText(TestSources.Text(path)).GetRoot();
                Assert.True(syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(
                        c,
                        SyntaxFactory.ParseExpression("File.Exists(Path.Combine(directory.FullName, \".gitattributes\"))"))));
                Assert.False(syntax.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && HasPhraseOrdinal(lit.Token.ValueText, "AGENTS.md")));
            }
        }

        [Fact]
        public void BackfillQueryDefaultsAvoidFilterListAllocation()
        {
            var query = new McapDataLoaderBackfillQuery();

            query.ChannelIds.Add(1);
            query.Topics.Add("/phase173109/default");
            Assert.Equal(new ushort[] { 1 }, query.ChannelIds);
            Assert.Equal(new[] { "/phase173109/default" }, query.Topics);

            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            Assert.DoesNotContain("query = query ?? new McapDataLoaderBackfillQuery()", source);
        }

        [Fact]
        public void McapDataLoaderPartitionKeepsFacadeAndMovedHelpersVisible()
        {
            var sourceHelpers = TestSources.Runtime("PhaseValidationSourceHelpers.cs");
            var helpersRoot = CSharpSyntaxTree.ParseText(sourceHelpers).GetRoot();
            var helperLiterals = helpersRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(lit => lit.Token.ValueText)
                .ToArray();
            Assert.True(helpersRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "ReadMcapDataLoaderSources"));
            Assert.True(helperLiterals.Any(s => s == "McapDataLoader.cs"));
            Assert.True(helperLiterals.Any(s => s == "McapDataLoader.*.cs"));
            Assert.False(helperLiterals.Any(s => s == "McapDataLoader*.cs"));
        }

        [Fact]
        public void LoggerPrefixesAvoidInterpolationSyntax()
        {
            var unityLogger = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Logging/FoxgloveLogger.cs");
            var coreLogger = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Abstractions/IFoxgloveLogger.cs");

            Assert.DoesNotContain("$\"[Foxglove]", unityLogger);
            Assert.DoesNotContain("$\"[Foxglove]", coreLogger);
        }

        [Fact]
        public void TerunServiceDtoSideRejectsUnknownFutureValues()
        {
            Assert.Equal(TerunServiceDtoRules.RequestSide, TerunServiceDtoSide.Request.ToRuleSide());
            Assert.Equal(TerunServiceDtoRules.ResponseSide, TerunServiceDtoSide.Response.ToRuleSide());
            Assert.Throws<ArgumentOutOfRangeException>(() => ((TerunServiceDtoSide)99).ToRuleSide());
        }

        [Fact]
        public void ManagerSecretSourcePriorityIsDocumented()
        {
            var readme = TestSources.Text("Packages/dev.unity2foxglove.sdk/README.md");
            var inspector = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md");

            foreach (var text in new[] { readme, inspector })
            {
                Assert.Contains("environment variables take priority", text, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("FOXGLOVE_SHARED_TOKEN", text, StringComparison.Ordinal);
                Assert.Contains("FOXGLOVE_CERTIFICATE_PASSWORD", text, StringComparison.Ordinal);
                Assert.Contains("FOXGLOVE_REPLAY_CURSOR_TOKEN", text, StringComparison.Ordinal);
                Assert.Contains("FOXGLOVE_REMOTE_MCAP_TOKEN", text, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void TrailerFieldsAndValidationCategoriesStayExplicit()
        {
            var trailer = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapTrailerInfo.cs");

            Assert.DoesNotContain("public ulong FooterOffset", trailer);
        }

        [Fact]
        public void NativeBackendPlaceholderIsNotPartialImplementation()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Native/NativeFoxgloveBackend.cs");

            Assert.DoesNotContain("RequiresNativePlugin", source);
        }

        private static bool HasPhraseOrdinal(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(needle) || haystack.Length < needle.Length)
                return false;
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                if (string.Compare(haystack, i, needle, 0, needle.Length, StringComparison.Ordinal) == 0)
                    return true;
            }
            return false;
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
