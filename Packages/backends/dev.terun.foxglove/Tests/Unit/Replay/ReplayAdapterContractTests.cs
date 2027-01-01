// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Structural wiring contracts for Unity-only FoxgloveReplayObjectAdapter and Manager replay forwarders.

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
    public sealed class ReplayAdapterContractTests
    {
        private static readonly string[] UnityRuntimeSymbols = { "UNITY_5_3_OR_NEWER" };

        [Fact]
        public void ReplayPoseOwnershipArbitrationAndForwardingContractsHold()
        {
            var replayForwarders = ParseCSharpUnit(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ReplayForwarders.cs");
            Assert.Contains(replayForwarders.DescendantNodes().OfType<EventDeclarationSyntax>(),
                e => e.Identifier.ValueText == "OnReplayMessageContext"
                     && e.Type.ToString() == "Action<ReplayMessageContext>"
                     && !e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Contains(replayForwarders.DescendantNodes().OfType<EventDeclarationSyntax>(),
                e => e.Identifier.ValueText == "OnReplayMessage"
                     && !e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var adapter = ParseCSharpUnit(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var adapterScene = ParseCSharpUnit(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.Scene.cs");
            var adapterAll = SyntaxFactory.CompilationUnit()
                .AddMembers(adapter.Members.Concat(adapterScene.Members).ToArray());
            var arbiterVar = LocateFieldVar(adapterAll, "_poseArbiter");
            var arbiterDecl = (FieldDeclarationSyntax)arbiterVar.Parent.Parent;
            Assert.DoesNotContain(arbiterDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("ReplayPoseOwnershipArbiter", arbiterDecl.Declaration.Type.ToString());

            var onReplay = LocateMethod(adapterAll, "OnReplayMessage");
            Assert.Single(onReplay.ParameterList.Parameters);
            Assert.Equal("ReplayMessageContext", onReplay.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("context", onReplay.ParameterList.Parameters[0].Identifier.ValueText);

            Assert.Contains(adapterAll.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_poseArbiter.OfferPose");
            Assert.Contains(adapterAll.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_poseArbiter.EndInitDeferral");
            Assert.NotNull(LocateMethod(adapterAll, "ApplyPoseSample"));
            Assert.NotNull(LocateMethod(adapterAll, "ApplySceneVisuals"));
            Assert.Contains(adapterAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "target.localScale");

            var traceVar = LocateFieldVar(adapterAll, "ReplayPoseTraceEnabled");
            var traceDecl = (FieldDeclarationSyntax)traceVar.Parent.Parent;
            Assert.Contains(traceDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("false", traceVar.Initializer.Value.ToString());
            var traceMethod = LocateMethod(adapterAll, "TracePoseWrite");
            Assert.Contains(GatherLiterals(traceMethod), s => s.IndexOf("channel=", StringComparison.Ordinal) >= 0);

            var contentionCalls = adapterAll.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => GatherLiterals(i).Any(s =>
                    s.IndexOf("Pose ownership contention skipped", StringComparison.Ordinal) >= 0))
                .ToList();
            Assert.Single(contentionCalls);
            Assert.Equal("Debug.Log", contentionCalls[0].Expression.ToString());
            var contentionInterpolations = contentionCalls[0].ArgumentList
                .DescendantNodes()
                .OfType<InterpolatedStringExpressionSyntax>()
                .ToList();
            Assert.Contains(contentionInterpolations, expr =>
                HasInterpolatedField(expr, "topic='", "context.Topic", "'"));
            Assert.Contains(contentionInterpolations, expr =>
                HasInterpolatedField(expr, "schema='", "context.SchemaName", "'"));
        }

        private static bool HasInterpolatedField(
            InterpolatedStringExpressionSyntax expr,
            string precedingSuffix,
            string expressionText,
            string followingPrefix)
        {
            var contents = expr.Contents;
            for (var i = 1; i + 1 < contents.Count; i++)
            {
                if (contents[i - 1] is InterpolatedStringTextSyntax before
                    && contents[i] is InterpolationSyntax interp
                    && contents[i + 1] is InterpolatedStringTextSyntax after
                    && before.TextToken.ValueText.EndsWith(precedingSuffix, StringComparison.Ordinal)
                    && interp.Expression.ToString() == expressionText
                    && after.TextToken.ValueText.StartsWith(followingPrefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static List<string> GatherLiterals(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static MethodDeclarationSyntax LocateMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax LocateFieldVar(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static CompilationUnitSyntax ParseCSharpUnit(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath)),
                CSharpParseOptions.Default.WithPreprocessorSymbols(UnityRuntimeSymbols)).GetCompilationUnitRoot();
    }
}
