// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayCursorAdapterContractsTests
    {
        [Fact]
        public void ReplayCursorAdapterContractsHold()
        {
            var cursor = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var handle = cursor.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Handle" && m.ParameterList.Parameters.Count == 2);
            var optionsCall = handle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.ArgumentList.Arguments.Any(a => a.ToString().Contains("HttpMethod", StringComparison.Ordinal))
                    && i.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax l
                        && l.IsKind(SyntaxKind.StringLiteralExpression)
                        && l.Token.ValueText == "OPTIONS"));
            var authCall = handle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "IsAuthorized"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "context.Request"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "options");
            Assert.True(optionsCall.SpanStart < authCall.SpanStart);

            var replayCtrl = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayController.cs");
            var fireForTests = replayCtrl.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "FireForTests" && m.ParameterList.Parameters.Count == 3);
            Assert.True(fireForTests.Modifiers.Any(SyntaxKind.InternalKeyword));
            Assert.Equal("void", fireForTests.ReturnType.ToString());
            Assert.Equal("ulong", fireForTests.ParameterList.Parameters[2].Type?.ToString());
            Assert.Contains(
                replayCtrl.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "replaySessionId"
                    && a.Expression.ToString() == "replaySessionId");

            var adapterTrees = ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var adapterMethods = adapterTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToList();
            Assert.Contains(adapterMethods, m => m.Identifier.ValueText == "OnEnable" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ParameterList.Parameters.Count == 0);
            var onDisable = adapterMethods.Single(m => m.Identifier.ValueText == "OnDisable" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(
                onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "UnsubscribeReplay");
            var unsub = adapterMethods.Single(m => m.Identifier.ValueText == "UnsubscribeReplay");
            Assert.Contains(
                unsub.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString().EndsWith("OnReplayMessageContext", StringComparison.Ordinal));
            var resolveBehavior = adapterMethods.Single(m => m.Identifier.ValueText == "ResolveBehavior");
            var nonPoseCheck = resolveBehavior.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .First(b => b.ToString() == "behavior == ReplayChannelBehavior.NonPose");
            var returnBehavior = resolveBehavior.DescendantNodes().OfType<ReturnStatementSyntax>()
                .First(r => r.SpanStart > nonPoseCheck.SpanStart && r.Expression?.ToString() == "behavior");
            var classifyCall = resolveBehavior.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "ReplayChannelBehaviorClassifier.ClassifyJsonObject");
            Assert.True(nonPoseCheck.SpanStart < returnBehavior.SpanStart && returnBehavior.SpanStart < classifyCall.SpanStart);

            var adapterRoots = ParseWithPartialsAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs")
                .Concat(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/ReplayPoseReader.cs"))
                .ToArray();
            var resolveFrames = adapterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ResolveFrame"))
                .ToArray();
            var resolveEntities = adapterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ResolveEntity"))
                .ToArray();
            Assert.NotEmpty(resolveFrames);
            Assert.NotEmpty(resolveEntities);
            foreach (var rf in resolveFrames)
            {
                Assert.Contains(
                    rf.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                    u => u.IsKind(SyntaxKind.LogicalNotExpression)
                         && SyntaxFactory.AreEquivalent(u.Operand, SyntaxFactory.ParseExpression("_missedFrames.Contains(childFrameId)")));
            }
            foreach (var re in resolveEntities)
            {
                Assert.Contains(
                    re.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                    u => u.IsKind(SyntaxKind.LogicalNotExpression)
                         && SyntaxFactory.AreEquivalent(u.Operand, SyntaxFactory.ParseExpression("_missedEntities.Contains(entityId)")));
            }
            foreach (var root in adapterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => string.Equals(c.Type.ToString(), "float", StringComparison.Ordinal)
                         && c.Expression is ElementAccessExpressionSyntax ea
                         && ((string.Equals(ea.Expression.ToString(), "translation", StringComparison.Ordinal) && HasStringArg(ea, "x"))
                             || (string.Equals(ea.Expression.ToString(), "rotation", StringComparison.Ordinal) && HasStringArg(ea, "w"))
                             || (string.Equals(ea.Expression.ToString(), "scaleObj", StringComparison.Ordinal) && HasStringArg(ea, "x"))
                             || (string.Equals(ea.Expression.ToString(), "color", StringComparison.Ordinal) && HasStringArg(ea, "r"))));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.AddExpression)
                         && string.Equals(b.Left.ToString(), "type.FullName", StringComparison.Ordinal));
            }
        }

        private static bool HasStringArg(ElementAccessExpressionSyntax ea, string expected)
            => ea.ArgumentList.Arguments.Count == 1
               && ea.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
               && lit.IsKind(SyntaxKind.StringLiteralExpression)
               && string.Equals(lit.Token.ValueText, expected, StringComparison.Ordinal);

        private static List<CompilationUnitSyntax> ParseWithPartials(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            var decomposed = dir == null ? null : Path.Combine(dir, "Decomposed", stem);
            if (decomposed != null && Directory.Exists(decomposed))
            {
                foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
            }
            return list;
        }

        private static IReadOnlyList<CompilationUnitSyntax> ParseWithPartialsAcrossProfiles(string primaryRelativePath)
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

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

    }
}
