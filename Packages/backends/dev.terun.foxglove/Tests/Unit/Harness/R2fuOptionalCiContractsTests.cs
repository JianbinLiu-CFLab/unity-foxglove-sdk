// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R1 (Phase 179 Terun native ROS2 subscription boundary, ownership probe, sample docs, and CI gates).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces Roslyn AST, Markdown, YAML, XML, and Python AST contracts replacing source-text
    /// assertions in TerunRos2NativeSubscriptionValidation and its decomposed sections (Wave 233-R1).
    /// </summary>
    [Trait("Domain", "Harness")]
        public sealed class R2fuOptionalCiContractsTests
    {
        private const string CorePackageRoot = "Packages/backends/dev.terun.foxglove";

        private const string NativeRoot = "Packages/ros2/dev.terun.ros2.native/Runtime/Native";

        /// <summary>
        /// Verifies permanent optional ROS2 adapter/native compilation gates in local run_ci.py,
        /// GitHub Actions dotnet-tests.yml, and retired runtime test project contracts.
        /// </summary>
        [Fact]
        public void PermanentOptionalCiAndProjectContractsHold()
        {
            const string inboundRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_terun_ros2_inbound_acceptance";
            const string playerHostRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_terun_ros2_player_host";
            const string matrixProfilesRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_terun_ros2_matrix_profiles";
            const string zenohTopologyRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_zenoh_topology";

            var runCiModules = R1P179InspectPythonScriptOrPackage("Scripts/release/run_ci.py");
            Assert.NotEmpty(runCiModules);
            var allRunCiLiterals = runCiModules.SelectMany(m => m.AllStringLiterals).ToArray();
            var allRunCiTopNames = runCiModules
                .SelectMany(m => m.TopLevelStringConstants.Keys
                    .Concat(m.TopLevelStringLists.Keys)
                    .Concat(m.InvalidatedTopLevelNames))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("UNIT_ADAPTER_TEST_PROPS", allRunCiTopNames);
            Assert.Contains("UNIT_NATIVE_TEST_PROPS", allRunCiTopNames);
            foreach (var expected in new[]
            {
                "-p:IncludeRos2ForUnityAdapter=true",
                "-p:IncludeRos2ForUnityNative=true",
                "phase179-ros2-regression",
                inboundRegression,
                playerHostRegression,
                matrixProfilesRegression,
                zenohTopologyRegression,
            })
            {
                Assert.Contains(allRunCiLiterals, s => s.IndexOf(expected, StringComparison.Ordinal) >= 0);
            }

            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            Assert.True(workflow.Jobs.TryGetValue("optional-ros2-adapter", out var adapterJob));
            Assert.Equal("Linux: optional ROS2 adapter xUnit", adapterJob.Name);
            Assert.True(workflow.Jobs.TryGetValue("optional-ros2-native", out var nativeJob));
            Assert.Equal("Linux: optional ROS2 Native compile surface", nativeJob.Name);
            Assert.True(workflow.Jobs.TryGetValue("optional-ros2-runtime-validation", out var runtimeJob));

            var allRunScripts = workflow.Jobs.Values
                .SelectMany(j => j.Steps)
                .Select(s => s.Run)
                .Where(r => !string.IsNullOrEmpty(r))
                .ToArray();
            var runtimeJobScripts = runtimeJob.Steps.Select(s => s.Run).ToArray();
            Assert.Contains(runtimeJobScripts, r => r.IndexOf("-p:IncludeRos2ForUnityAdapter=true --filter \"FullyQualifiedName~R2fuRuntimeCapabilityNormalizationTests|FullyQualifiedName~TerunSubscriptionCatalogTests\"", StringComparison.Ordinal) >= 0);
            Assert.Contains(runtimeJobScripts, r => r.IndexOf("-p:IncludeRos2ForUnityNative=true --filter \"FullyQualifiedName~R2fuRuntimeCapabilityNormalizationTests|FullyQualifiedName~TerunSubscriptionCatalogTests\"", StringComparison.Ordinal) >= 0);
            Assert.Contains(adapterJob.Steps.Select(s => s.Run), r => r.IndexOf("-p:IncludeRos2ForUnityAdapter=true", StringComparison.Ordinal) >= 0);
            Assert.Contains(nativeJob.Steps.Select(s => s.Run), r => r.IndexOf("-p:IncludeRos2ForUnityNative=true", StringComparison.Ordinal) >= 0);
            foreach (var module in new[] { inboundRegression, playerHostRegression, matrixProfilesRegression, zenohTopologyRegression })
            {
                var expectedCmd = "python3 -m unittest " + module;
                Assert.Contains(allRunScripts, r => r.IndexOf(expectedCmd, StringComparison.Ordinal) >= 0);
            }
        }

        private static void R1P179AssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static IReadOnlyList<string> R1P179AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static IReadOnlyList<PythonModuleAstSummary> R1P179InspectPythonScriptOrPackage(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var results = new List<PythonModuleAstSummary>
            {
                StructuredConfigContract.InspectPythonModule(facadeRelativePath),
            };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var pkgDir = Path.Combine(dir, stem);
            if (Directory.Exists(pkgDir))
            {
                foreach (var child in Directory.GetFiles(pkgDir, "*.py", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, child).Replace('\\', '/');
                    results.Add(StructuredConfigContract.InspectPythonModule(rel));
                }
            }
            return results;
        }

        private static IReadOnlyList<CompilationUnitSyntax> R1P179ParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

    }
}
