// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, JSON, and script-binding structural contracts for schema paths, validation caches, performance harness, and R2FU tooling.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class SchemaPreprocessPerfAndValidationCacheStructuralContractTests
    {
        private const string ProbeTestPath = "Scripts/smoke/ros2/regression_checks/test_schema_sample_and_r2fu_builder_contracts.py";
        private const string ProbeTestModule = "Scripts.smoke.ros2.regression_checks.test_schema_sample_and_r2fu_builder_contracts";
        private const string ProbeTestSha256 = "9a95fcc2e83b254d5ae146c7b7f00b986ff0110d5c82f0cc4dfeb53836a2a7f1";

        [Fact]
        public void SchemaPathsAndPlayModePreprocessContracts()
        {
            var paths = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            Assert.Contains(paths.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Application.dataPath");
            Assert.Contains(GetStringLiterals(paths),
                s => s == "Schema evidence root must stay inside Assets.");
            Assert.Contains(paths.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "IsSameOrChildPath"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "fullCandidate"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "assetsRoot");

            var preprocess = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunBuildPreprocess.cs");
            Assert.Contains(preprocess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts");
            Assert.Contains(preprocess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.Refresh"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "ImportAssetOptions.ForceSynchronousImport");

            var playMode = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunManifestPlayModeHook.cs");
            Assert.Contains(playMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "refresh.Manifest");
            var callback = GetMethod(playMode, "OnPlayModeStateChanged");
            Assert.Contains(callback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "QueueSchemaInfoRefreshAfterPlayCancellation");
            Assert.Contains(playMode.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "EditorApplication.delayCall");
            Assert.Contains(playMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.Refresh"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "ImportAssetOptions.ForceSynchronousImport");

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase163_24Validation.cs");
        }

        [Fact]
        public void JazzyBuilderSafetyAndValidatorContracts()
        {
            var scriptPath = Path.Combine(TestSources.RepoRoot, ProbeTestPath.Replace('/', Path.DirectorySeparatorChar));
            var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(scriptPath))).ToLowerInvariant();
            Assert.Equal(ProbeTestSha256, actualHash);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var invText = File.ReadAllText(invPath, Encoding.UTF8);
            var marker = "\"portable-regression-tooling\": (";
            var start = invText.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = invText.IndexOf("),", start, StringComparison.Ordinal);
            Assert.True(end > start);
            Assert.Contains("\"" + ProbeTestModule + "\"", invText.Substring(start, end - start), StringComparison.Ordinal);

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase134_28Validation.cs");
        }

        [Fact]
        public void DataLoaderPerformanceHarnessContracts()
        {
            var result = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Performance/PerformanceResult.cs");
            var propNames = result.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Select(p => p.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "fixtureKind", "fixturePath", "channelCount", "schemaCount",
                "selectedChannelCount", "selectedTopicCount", "queryStartTimeNs",
                "queryEndTimeNs", "returnedMessageCount", "backfillHitCount", "fixtureBytes",
                "thresholdsEvaluated", "thresholdNotes"
            })
            {
                Assert.Contains(expected, propNames);
            }

            var runnerFiles = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Tests/Performance/PerformanceRunner.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Performance/Decomposed/PerformanceRunner/ResolveElapsedMilliseconds.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Performance/Decomposed/PerformanceRunner/RunMcapDataLoaderInitializeIndexed.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Performance/Decomposed/PerformanceRunner/RunMcapRecord.cs"
            }.Select(path => ParseCSharp(path)).ToList();

            var runnerStrings = runnerFiles.SelectMany(r => GetStringLiterals(r)).ToHashSet(StringComparer.Ordinal);
            foreach (var scenario in new[]
            {
                "McapDataLoaderInitializeIndexed",
                "McapDataLoaderInitializeDirect",
                "McapDataLoaderIterateAllIndexed",
                "McapDataLoaderIterateTopicFilterIndexed",
                "McapDataLoaderIterateTimeWindowIndexed",
                "McapDataLoaderIterateAllDirect",
                "McapDataLoaderBackfillIndexed",
                "McapDataLoaderBackfillSparse"
            })
            {
                Assert.Contains(scenario, runnerStrings);
            }

            var allCalls = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToList();
            Assert.Contains(allCalls, inv => inv.Expression.ToString() == "Path.Combine"
                && inv.ArgumentList.Arguments.Count == 4
                && inv.ArgumentList.Arguments[0].Expression.ToString() == "RepoRoot"
                && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "build")
                && IsStringLiteral(inv.ArgumentList.Arguments[2].Expression, "performance")
                && IsStringLiteral(inv.ArgumentList.Arguments[3].Expression, "fixtures"));
            var runnerMethods = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var methodName in new[]
            {
                "CreateDataLoaderIndexedFixture",
                "CreateDataLoaderDirectFixture",
                "CreateDataLoaderSparseFixture",
                "RunThresholdSelfTest",
                "ResolveThresholdConfigForMode"
            })
            {
                Assert.Contains(methodName, runnerMethods);
            }
            Assert.Contains(allCalls, inv => inv.Expression.ToString() == "ApplyThresholds"
                && inv.ArgumentList.Arguments.Count == 2);
            var runnerVars = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("passPathOk", runnerVars);
            var runnerProps = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Select(p => p.Identifier.ValueText)
                .Concat(runnerFiles.SelectMany(r => r.DescendantNodes().OfType<AssignmentExpressionSyntax>())
                    .Select(a => a.Left.ToString()))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("maxAllocatedBytesPerMessage", runnerProps);
            Assert.Contains("minMessagesPerSecond", runnerProps);
            var runnerIdentifiers = runnerFiles.SelectMany(r => r.DescendantTokens())
                .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                .Select(t => t.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("_activeThresholds", runnerIdentifiers);

            var program = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Performance/Program.cs");
            var programStrings = GetStringLiterals(program).ToList();
            Assert.Contains(programStrings, s => s == "--thresholds");
            Assert.Contains(programStrings, s => s == "--threshold-self-test");
            Assert.Contains(programStrings, s => s.Contains("Performance thresholds:", StringComparison.Ordinal));
            Assert.Contains(program.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                t => t.TextToken.ValueText.Contains("could not be loaded; using built-in", StringComparison.Ordinal));

            var thresholdsPath = Path.Combine(TestSources.RepoRoot, "Packages", "dev.unity2foxglove.sdk", "Tests", "Performance", "performance-thresholds.json");
            var obj = JObject.Parse(File.ReadAllText(thresholdsPath, Encoding.UTF8));
            var defaults = Assert.IsType<JObject>(obj["defaults"]);
            Assert.IsType<JObject>(obj["scenarios"]);
            var modes = Assert.IsType<JObject>(obj["modes"]);
            Assert.NotNull(modes["full"]);
            foreach (var key in new[] { "maxElapsedMs", "minMessagesPerSecond", "maxAllocatedBytesTotal", "maxGen0Collections", "maxGen1Collections" })
            {
                Assert.NotNull(defaults[key]);
            }

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase118Validation.cs");
        }

        private static void AssertXmlCompileInclude(string relativePath, string expectedInclude)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var doc = XDocument.Load(fullPath);
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), expectedInclude, StringComparison.Ordinal));
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), path: fullPath).GetRoot();
        }
    }
}
