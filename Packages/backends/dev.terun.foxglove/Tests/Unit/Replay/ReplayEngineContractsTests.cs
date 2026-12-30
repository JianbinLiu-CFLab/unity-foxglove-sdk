// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Roslyn AST allocation and ordering guards for McapReplayEngine and its sibling partials.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayEngineContractsTests
    {
        [Fact]
        public void ReplayEngineNullSafetySortingAndAllocationGuardsHold()
        {
            var replayRoots = ParseWithPartials("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            foreach (var root in replayRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.GreaterThanExpression)
                         && string.Equals(b.Left.ToString(), "_summary.ChunkIndexes.Count", StringComparison.Ordinal)
                         && string.Equals(b.Right.ToString(), "0", StringComparison.Ordinal));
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

            var resetMethods = replayRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ResetLoadedState"))
                .ToArray();
            Assert.NotEmpty(resetMethods);
            var readerDisposeExpr = SyntaxFactory.ParseExpression("_reader?.Dispose()");
            var streamDisposeExpr = SyntaxFactory.ParseExpression("_stream?.Dispose()");
            foreach (var reset in resetMethods)
            {
                var calls = reset.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().ToArray();
                var readerDispose = calls.FirstOrDefault(c => SyntaxFactory.AreEquivalent(c, readerDisposeExpr));
                var streamDispose = calls.FirstOrDefault(c => SyntaxFactory.AreEquivalent(c, streamDisposeExpr));
                Assert.NotNull(readerDispose);
                Assert.NotNull(streamDispose);
                Assert.True(
                    readerDispose.SpanStart < streamDispose.SpanStart,
                    "McapReplayEngine.ResetLoadedState must dispose _reader before _stream.");
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> ParseWithPartials(string primaryRelativePath)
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
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }
    }
}
