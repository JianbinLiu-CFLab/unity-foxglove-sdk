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

            var preprocess = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunBuildPreprocess.cs");
            Assert.Contains(preprocess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts");
            Assert.Contains(preprocess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.Refresh"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "ImportAssetOptions.ForceSynchronousImport");

            var playMode = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs");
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
        public void ValidationSourceCacheAndEnumerationContracts()
        {
            var p115h = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase115HValidation.cs");
            AssertPrivateStaticReadOnlyField(p115h, "SourceCache", "Dictionary<string, string>");
            AssertPrivateStaticReadOnlyField(p115h, "ParseCache", "Dictionary<string, SyntaxTree>");
            var p115hValidate = GetMethod(p115h, "Validate");
            AssertZeroArgCall(p115hValidate, "SourceCache.Clear");
            AssertZeroArgCall(p115hValidate, "ParseCache.Clear");
            var p115hReadText = GetMethod(p115h, "ReadRepoText");
            Assert.Contains(p115hReadText.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SourceCache.TryGetValue");
            Assert.Contains(p115hReadText.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SourceCache.Add"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "relativePath"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "text");
            var p115hReadTree = GetMethod(p115h, "ReadRepoSyntaxTree");
            Assert.Contains(p115hReadTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ParseCache.TryGetValue");
            Assert.Contains(p115hReadTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CSharpSyntaxTree.ParseText"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "text");
            Assert.Contains(p115hReadTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ParseCache.Add"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "relativePath"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "tree");
            var checkSummary = GetMethod(p115h, "CheckSummaryBefore");
            Assert.Contains(checkSummary.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DocumentationContainsTerms"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "relativePath"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "declaration"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "requiredTerms");

            var p16 = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs");
            var validateOut = GetMethod(p16, "ValidatePackageBuildOutputsAbsent");
            Assert.Contains(validateOut.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EnumeratePackageBuildOutputDirectories"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "packagesDir");
            var enumDirs = GetMethod(p16, "EnumeratePackageBuildOutputDirectories");
            foreach (var dirName in new[] { "bin", "obj" })
            {
                Assert.Contains(enumDirs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Directory.EnumerateDirectories"
                        && inv.ArgumentList.Arguments.Count >= 2
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "packagesDir"
                        && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, dirName));
            }
            Assert.DoesNotContain(enumDirs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Directory.EnumerateDirectories"
                    && inv.ArgumentList.Arguments.Count >= 3
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "packagesDir"
                    && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "*")
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "SearchOption.AllDirectories");

            var p105 = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase105Validation.cs");
            var lineWindow = p105.DescendantNodes().OfType<StructDeclarationSyntax>()
                .FirstOrDefault(s => s.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && s.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && s.Identifier.ValueText == "LineWindow");
            Assert.NotNull(lineWindow);
            Assert.Contains(lineWindow.DescendantNodes().OfType<ForStatementSyntax>(),
                f => f.Declaration?.Variables.Any(v => v.Identifier.ValueText == "i"
                        && v.Initializer?.Value.ToString() == "_start") == true
                    && f.Condition?.ToString() == "i < _endExclusive");
            Assert.Contains(lineWindow.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_lines[i].IndexOf"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "value"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "comparison");
            var windowBefore = GetMethod(p105, "WindowBefore");
            Assert.Contains(windowBefore.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "LineWindow"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count == 3
                    && oc.ArgumentList.Arguments[0].Expression.ToString() == "lines"
                    && oc.ArgumentList.Arguments[1].Expression.ToString() == "start"
                    && oc.ArgumentList.Arguments[2].Expression.ToString() == "index");
            var p105Read = GetMethod(p105, "ReadRepoText");
            Assert.Contains(p105Read.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "PhaseValidationSourceHelpers.ReadRequiredRepoText");

            var repoReaders = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/PhaseValidationSourceHelpers/RepositoryReaders.cs");
            Assert.Contains(GetStringLiterals(repoReaders),
                s => s.Contains("Could not find repository root for source validation from", StringComparison.Ordinal));

            var p53 = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase53Validation.cs");
            AssertPrivateStaticReadOnlyField(p53, "SourceCache", "Dictionary<string, string>");
            Assert.Contains(p53.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                    && f.Declaration.Type.ToString() == "string"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "CachedRepoRoot"));
            var p53Validate = GetMethod(p53, "Validate");
            AssertZeroArgCall(p53Validate, "SourceCache.Clear");
            Assert.Contains(p53Validate.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "CachedRepoRoot" && a.Right.Kind() == SyntaxKind.NullLiteralExpression);
            var p53Read = GetMethod(p53, "ReadRepoText");
            Assert.Contains(p53Read.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SourceCache.TryGetValue");
            Assert.Contains(p53Read.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "CachedRepoRoot");
            Assert.Contains(p53Read.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SourceCache.Add"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "relativePath"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "text");

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase164_53Validation.cs");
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

        private static void AssertPrivateStaticReadOnlyField(SyntaxNode root, string fieldName, string typeName)
        {
            Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == typeName
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
        }

        private static void AssertZeroArgCall(SyntaxNode root, string expression)
        {
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == expression && inv.ArgumentList.Arguments.Count == 0);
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
