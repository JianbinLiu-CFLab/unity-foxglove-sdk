// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R6 (MCAP compatibility/conformance/DataLoader wiring, McapReplayEngine, and transport/TLS/frame-codec security closure).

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
    /// Enforces multi-profile Roslyn AST, Python AST, and Phase Registry contracts replacing
    /// source-text assertions in Phase120, Phase120B, Phase121, Phase140_10, and Phase140_6
    /// validations (Wave 233-R6).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class McapConformanceReplayAndTransportSecurityClosureContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";

        /// <summary>
        /// Verifies Phase120/120B/121 PhaseValidationRegistry wiring, DataLoader backfill bounds,
        /// McapReader zero-temp schema/channel decode, and Phase121 conformance overlay isolation.
        /// </summary>
        [Fact]
        public void McapCompatibilityConformanceAndDataLoaderClosureContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var p120 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase120");
            Assert.Equal("Phase120Validation.Validate", p120.TargetMethodExpression);
            var p120Official = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase120-official");
            Assert.Equal("Phase120Validation.ValidateOfficial", p120Official.TargetMethodExpression);
            foreach (var prior in new[] { "--phase116", "--phase117", "--phase118" })
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, prior);

            var p120b = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase120b");
            Assert.Equal("Phase120BValidation.Validate", p120b.TargetMethodExpression);

            var p121 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase121");
            Assert.Equal("Phase121Validation.Validate", p121.TargetMethodExpression);
            var p121Conf = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase121-conformance");
            Assert.Equal("Phase121Validation.ValidateConformance", p121Conf.TargetMethodExpression);

            var dataLoaderRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var getBackfillMethods = dataLoaderRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "GetBackfill"))
                .ToArray();
            Assert.NotEmpty(getBackfillMethods);
            foreach (var m in getBackfillMethods)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "StartTimeNs", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "0", StringComparison.Ordinal));
            }

            var readerRoots = R6McrParseWithPartials(CoreRoot + "/Runtime/IO/Mcap/Reader/McapReader.cs");
            foreach (var root in readerRoots)
            {
                foreach (var forbiddenVar in new[] { "schemaContent", "channelContent" })
                {
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                        v => string.Equals(v.Identifier.ValueText, forbiddenVar, StringComparison.Ordinal)
                             && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                             && arr.Type.ElementType is PredefinedTypeSyntax pt
                             && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                             && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                                 string.Equals(s.ToString(), "recordLength", StringComparison.Ordinal))));
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                        a => string.Equals(a.Left.ToString(), forbiddenVar, StringComparison.Ordinal)
                             && a.Right is ArrayCreationExpressionSyntax arr
                             && arr.Type.ElementType is PredefinedTypeSyntax pt
                             && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                             && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                                 string.Equals(s.ToString(), "recordLength", StringComparison.Ordinal))));
                }
            }

            var confAst = StructuredConfigContract.InspectPythonModule("Scripts/mcap/conformance/run_phase121_conformance.py");
            Assert.DoesNotContain(
                confAst.AllStringLiterals,
                lit => lit.IndexOf("third-party/mcap/regression_checks/conformance/scripts/run-tests/runners/index.ts", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies Phase140_10 McapReplayEngine null-safety/sorting/cleanup guards and
        /// Phase140_6 WsSendQueue, CertificateDistributor, TlsOptions, and WsFrameCodec security guards.
        /// </summary>
        [Fact]
        public void ReplayEngineAndTransportSecurityClosureContractsHold()
        {
            var replayRoots = R6McrParseWithPartials(CoreRoot + "/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            foreach (var root in replayRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.GreaterThanExpression)
                         && string.Equals(b.Left.ToString(), "_summary.ChunkIndexes.Count", StringComparison.Ordinal)
                         && string.Equals(b.Right.ToString(), "0", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantTrivia(),
                    tr => tr.ToFullString().IndexOf("Dequeues the oldest pending message and updates the last emitted time.", StringComparison.Ordinal) >= 0);
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.LessThanOrEqualExpression)
                         && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("PeekPending().LogTime"))
                         && string.Equals(b.Right.ToString(), "clampedNow", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "LogCrcWarning", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                replayRoots,
                "Insert",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "result", StringComparison.Ordinal));
            var snapshotMethods = replayRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Snapshot"))
                .ToArray();
            Assert.NotEmpty(snapshotMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(snapshotMethods, "OrderBy");
            RoslynNegativeContractAssert.AssertNoInvocation(snapshotMethods, "ThenBy");

            var sendQueueRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/WebSocket/WsSendQueue.cs");
            var waitMethods = sendQueueRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "WaitUntilEmpty"))
                .ToArray();
            Assert.NotEmpty(waitMethods);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                waitMethods,
                "UtcNow",
                n => n is MemberAccessExpressionSyntax ma
                     && string.Equals(ma.Expression.ToString(), "DateTime", StringComparison.Ordinal));

            var certDistRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(certDistRoots, "FileInfo");

            var tlsRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/Security/FoxgloveTlsOptions.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                tlsRoots,
                "Exportable",
                n => n is MemberAccessExpressionSyntax ma
                     && string.Equals(ma.Expression.ToString(), "X509KeyStorageFlags", StringComparison.Ordinal));

            var frameCodecRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/WebSocket/WsFrameCodec.cs");
            var tryReadFrame = frameCodecRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryReadFrame"))
                .ToArray();
            Assert.NotEmpty(tryReadFrame);
            foreach (var m in tryReadFrame)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               string.Equals(s.ToString(), "2", StringComparison.Ordinal)
                               || string.Equals(s.ToString(), "4", StringComparison.Ordinal)
                               || string.Equals(s.ToString(), "8", StringComparison.Ordinal))));
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> R6McrParseWithPartials(string primaryRelativePath)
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
