// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row Roslyn AST, Markdown, and registry contracts for Plan 233-B2 (Bridge, FoxRun, Services, MCAP, Architecture).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B2 contracts covering ROS2 Bridge clean-room/provider boundaries,
    /// FoxRun conditional/manifest/debug-overlay/model contracts, FoxService RPC/DTO/editor contracts,
    /// MCAP DataLoader docs, and Phase 126 architecture docs.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class RuntimeBridgeFoxRunServicesAndDocsContractsTests
    {
        private static readonly string[][] B2BrProfiles = new[]
        {
            Array.Empty<string>(),
            new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
        };

        /// <summary>
        /// Verifies Phase186 third-party clean-room notice and core/Bridge provider generation boundaries.
        /// </summary>
        [Fact]
        public void Phase186CleanRoomNoticesAndProviderGenerationBoundariesHold()
        {
            var notices = MarkdownContractDocument.LoadRepositoryFile("THIRD_PARTY_NOTICES.md");
            Assert.True(notices.HasHeading("Unity-Technologies/ROS-TCP-Connector (reference-only review)", level: 2));
            var rosTcpSection = notices.GetSectionLines("Unity-Technologies/ROS-TCP-Connector (reference-only review)");
            Assert.Contains(rosTcpSection, line =>
                line.IndexOf("no implementation code or comments were copied", StringComparison.Ordinal) >= 0);
            Assert.True(notices.HasInlineCodeToken("Tools/ros2_bridge/unity2foxglove_ros2_bridge/PROVENANCE.json"));

            var coreEmitterRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var fanoutRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/Transport/FoxRunTransportContributions.cs");
            foreach (var forbidden in new[] { "Ros2Bridge", "Ros2Cdr", "U2R2" })
            {
                B2BrAssertNoSymbolOrLiteralContaining(coreEmitterRoots, forbidden, StringComparison.Ordinal);
                B2BrAssertNoSymbolOrLiteralContaining(fanoutRoots, forbidden, StringComparison.Ordinal);
            }

            var bridgeRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.ros2bridge/Editor/FoxRun/Ros2CustomCdrEmitter.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(bridgeRoots, "System.Reflection");
            B2BrAssertNoQualifiedOrLiteralContaining(bridgeRoots, "System.Reflection", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase141A/B/C/E FoxRun conditional gates, FoxService declarative RPC, DTO analyzer,
        /// and editor schema polish contracts.
        /// </summary>
        [Fact]
        public void Phase141FoxRunAndFoxServiceLedgerDocsAndCodeBoundariesHold()
        {
            var shippedRows = B2BrLoadAnalyzerReleaseRows(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            foreach (var id in new[] { "FOXRUN015", "FOXRUN016", "FOXRUN017" })
            {
                Assert.Contains(shippedRows, row =>
                    string.Equals(row.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(row.Category, "FoxRun", StringComparison.Ordinal));
            }
            foreach (var id in new[] { "FOXSERVICE007", "FOXSERVICE008", "FOXSERVICE009" })
            {
                Assert.Contains(shippedRows, row =>
                    string.Equals(row.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(row.Category, "FoxService", StringComparison.Ordinal));
            }

            var enFoxRun = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/07_FoxRun_Zero_Code_Publishing.md");
            var zhFoxRun = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/zh/07_FoxRun自动发布.md");
            Assert.True(enFoxRun.HasInlineCodeToken("OnlyIf"));
            Assert.True(zhFoxRun.HasInlineCodeToken("OnlyIf"));

            var serviceValidatorRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunServiceValidator.cs");
            B2BrAssertNoIdentifierNamed(serviceValidatorRoots, "ownersByServiceName");

            var demoPaths = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs",
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs",
            };
            foreach (var demoPath in demoPaths)
            {
                var demoRoots = B2BrParseWithPartials(demoPath);
                B2BrAssertNoIdentifierNamed(demoRoots, "_resetSvcId");
                RoslynNegativeContractAssert.AssertNoInvocation(demoRoots, "RegisterService",
                    call => call.ArgumentList.Arguments.Any(arg =>
                        arg.Expression is ObjectCreationExpressionSyntax creation
                        && creation.Type.ToString().IndexOf("ServiceDescriptor", StringComparison.Ordinal) >= 0));
            }

            var demoReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/README.md");
            Assert.True(demoReadme.HasInlineCodeToken("/cube/reset_pose"));
            Assert.Contains(demoReadme.ProseLines, line =>
                line.IndexOf("declarative `/cube/reset_pose`", StringComparison.OrdinalIgnoreCase) >= 0);

            var servicesDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/06_Parameters_and_Services.md");
            Assert.Contains(servicesDoc.Headings, h =>
                h.Text.IndexOf("Generated Service Schemas", StringComparison.Ordinal) >= 0);
            Assert.Contains(servicesDoc.ProseLines, line =>
                line.IndexOf("Copy Service List", StringComparison.Ordinal) >= 0);

            var inspectorDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md");
            Assert.Contains(inspectorDoc.Headings, h =>
                h.Text.IndexOf("FoxServices", StringComparison.Ordinal) >= 0);
            Assert.Contains(inspectorDoc.ProseLines, line =>
                line.IndexOf("Copy Service List", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies Phase112, Phase112B, Phase115G, Phase116, and Phase126 FoxRun/Replay/MCAP/Architecture contracts.
        /// </summary>
        [Fact]
        public void Phase112To126FoxRunReplayMcapAndArchitectureContractsHold()
        {
            var debugOverlayRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveDebugOverlay.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(debugOverlayRoots, "GetOrRegisterSchemaChannel");
            B2BrAssertNoIdentifierNamed(debugOverlayRoots, "GetOrRegisterSchemaChannel");
            foreach (var token in new[]
            {
                "FoxRunManifest",
                "ManifestHasher",
                "FoxRunSchemaInfo",
                "ReplayController",
                "McapReplayEngine",
                "protobuf",
                "ROS2",
                "R2FU",
            })
            {
                B2BrAssertNoSymbolOrLiteralContaining(debugOverlayRoots, token, StringComparison.OrdinalIgnoreCase);
            }

            var playModeHookRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(playModeHookRoots, "GenerateSourceFiles");
            B2BrAssertNoStringLiteralContaining(playModeHookRoots, "Scripts/Generated", StringComparison.Ordinal);

            var foxRunDocPaths = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/07_FoxRun_Zero_Code_Publishing.md",
                "Packages/dev.unity2foxglove.sdk/Documentation~/zh/07_FoxRun自动发布.md",
                "docs/research-shared-emitter-architecture.md",
            };
            foreach (var docPath in foxRunDocPaths)
            {
                var doc = MarkdownContractDocument.LoadRepositoryFile(docPath);
                foreach (var term in new[] { "debug overlay", "non-contract", "not included", "replay" })
                {
                    Assert.Contains(doc.ProseLines, line =>
                        line.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
                }
                foreach (var term in new[] { "canonical manifest", "governance", "timestamps", "machine-local" })
                {
                    Assert.Contains(doc.ProseLines, line =>
                        line.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
                }
            }

            var replayAdapterRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            foreach (var root in replayAdapterRoots)
            {
                var badTimestampDeferral = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.LessThanOrEqualExpression))
                    .Where(b =>
                        b.Left.ToString().IndexOf("LogTimeNs", StringComparison.Ordinal) >= 0
                        && b.Right.ToString().IndexOf("ReplayStartTimeNs", StringComparison.Ordinal) >= 0)
                    .ToArray();
                Assert.Empty(badTimestampDeferral);
            }

            var modelRoots = B2BrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModel.cs");
            var canonicalSelectors = modelRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "SelectCanonicalSourceType", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(canonicalSelectors);
            foreach (var selector in canonicalSelectors)
            {
                var idents = selector.DescendantNodes()
                    .OfType<IdentifierNameSyntax>()
                    .Select(id => id.Identifier.ValueText)
                    .ToArray();
                Assert.DoesNotContain("RawObservedTypeName", idents);
                Assert.Contains("EmissionTypeName", idents);
            }
            foreach (var root in modelRoots)
            {
                var rawFallbackLocals = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "sourceType", StringComparison.Ordinal)
                                && v.Initializer != null
                                && v.Initializer.Value is ConditionalExpressionSyntax cond
                                && cond.Condition.ToString().IndexOf("IsArray", StringComparison.Ordinal) >= 0
                                && cond.WhenFalse.ToString().IndexOf("RawObservedTypeName", StringComparison.Ordinal) >= 0)
                    .ToArray();
                Assert.Empty(rawFallbackLocals);
            }

            var shippedRows = B2BrLoadAnalyzerReleaseRows(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            Assert.Contains(shippedRows, row =>
                string.Equals(row.RuleId, "FOXRUN006", StringComparison.Ordinal)
                && string.Equals(row.Category, "FoxRun", StringComparison.Ordinal)
                && string.Equals(row.Severity, "Error", StringComparison.Ordinal));

            var enMcap = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/08_MCAP_Recording_and_Replay.md");
            var zhMcap = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/zh/08_MCAP录制回放.md");
            Assert.True(enMcap.HasInlineCodeToken("McapDataLoader"));
            Assert.True(zhMcap.HasInlineCodeToken("McapDataLoader"));

            var archDoc = MarkdownContractDocument.LoadRepositoryFile("docs/architecture-patterns.md");
            Assert.Contains(archDoc.Headings, h =>
                h.Text.IndexOf("Phase 126", StringComparison.Ordinal) >= 0);
            Assert.True(archDoc.HasInlineCodeToken("Experimental/"));
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase141B, Phase141C, Phase141E, Phase112, and Phase116.
        /// </summary>
        [Fact]
        public void Phase141And112To116RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var expected = new[]
            {
                ("--phase141b", "FoxServiceDeclarativeRpcValidation.Validate"),
                ("--phase141c", "FoxServiceDtoSerializationAnalyzerValidation.Validate"),
                ("--phase141e", "FoxServiceEditorSchemaPolishValidation.Validate"),
                ("--phase112", "Phase112Validation.Validate"),
                ("--phase116", "Phase116Validation.Validate"),
            };

            foreach (var item in expected)
            {
                var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, item.Item1);
                Assert.Equal(item.Item2, entry.TargetMethodExpression);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B2BrParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
            {
                foreach (var profile in B2BrProfiles)
                    roots.Add(RoslynNegativeContractAssert.ParseRepositoryFile(file, profile));
            }
            return roots;
        }

        private static void B2BrAssertNoIdentifierNamed(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string exactIdentifier)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && string.Equals(t.ValueText, exactIdentifier, StringComparison.Ordinal));
                Assert.True(hit == default, "Forbidden identifier '" + exactIdentifier + "' found in AST.");
            }
        }

        private static void B2BrAssertNoStringLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(hit);
            }
        }

        private static void B2BrAssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static void B2BrAssertNoQualifiedOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string qualifiedFragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var qHit = root.DescendantNodes()
                    .OfType<QualifiedNameSyntax>()
                    .FirstOrDefault(q => q.ToString().IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.Null(qHit);

                var mHit = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .FirstOrDefault(m => m.ToString().IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.Null(mHit);

                var lHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.Null(lHit);
            }
        }

        private static IReadOnlyList<(string RuleId, string Category, string Severity, string Notes)> B2BrLoadAnalyzerReleaseRows(
            string relativePath)
        {
            var doc = MarkdownContractDocument.LoadRepositoryFile(relativePath);
            var rows = new List<(string RuleId, string Category, string Severity, string Notes)>();
            foreach (var line in doc.ProseLines)
            {
                var parts = line.Split('|');
                if (parts.Length < 4)
                    continue;
                var ruleId = parts[0].Trim();
                var category = parts[1].Trim();
                var severity = parts[2].Trim();
                var notes = parts[3].Trim();
                if (string.IsNullOrEmpty(ruleId)
                    || string.Equals(ruleId, "Rule ID", StringComparison.OrdinalIgnoreCase)
                    || ruleId.All(ch => ch == '-' || ch == ' '))
                {
                    continue;
                }
                rows.Add((ruleId, category, severity, notes));
            }
            return rows;
        }
    }
}
