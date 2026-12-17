// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-92 Roslyn AST contracts for RViz/Standard ROS2 validation optimizations.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-92")]
    [Trait("Domain", "Harness")]
    public sealed class RvizStandardRos2ValidationOptimizationTests
    {
        [Fact]
        public void BoundaryScansReadEachFileOncePerTokenGroup()
        {
            foreach (var file in new[] { "Phase128Validation.cs", "Phase129Validation.cs", "Phase130Validation.cs", "Phase132Validation.cs", "Phase143Validation.cs" })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Runtime(file)).GetRoot();
                Assert.False(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Name.Identifier.ValueText, "Contains", StringComparison.Ordinal)
                    && SyntaxFactory.AreEquivalent(ma.Expression, SyntaxFactory.ParseExpression("File.ReadAllText(path)"))));
                Assert.True(root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                    string.Equals(v.Identifier.ValueText, "text", StringComparison.Ordinal)
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("File.ReadAllText(path)"))));
            }
        }

        [Fact]
        public void Phase13AvoidsRepeatedSnapshotWork()
        {
            var phase13Source = TestSources.Runtime("Phase13Validation.cs");
            var root = CSharpSyntaxTree.ParseText(phase13Source).GetRoot();

            Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("byte[]"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "PlaybackControlRequestIdBytes", StringComparison.Ordinal))));
            Assert.Equal(1, TestSources.Count(phase13Source, "Encoding.UTF8.GetBytes(\"phase13-paused-seek\")"));
            Assert.True(root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                string.Equals(v.Identifier.ValueText, "requestIdBytes", StringComparison.Ordinal)
                && v.Initializer != null
                && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("PlaybackControlRequestIdBytes"))));
            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "SentBinaryFrameCount", StringComparison.Ordinal)
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("int"))
                && m.ParameterList.Parameters.Count == 1
                && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "uint", StringComparison.Ordinal)));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("transport.SentBinaryFrameCount(7)"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && string.Equals(ma.Name.Identifier.ValueText, "Contains", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                && string.Equals(lit.Token.ValueText, "\"serverInfo\"", StringComparison.Ordinal)
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[1].Expression, SyntaxFactory.ParseExpression("StringComparison.Ordinal"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && string.Equals(ma.Name.Identifier.ValueText, "Contains", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                && string.Equals(lit.Token.ValueText, "\"advertise\"", StringComparison.Ordinal)
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[1].Expression, SyntaxFactory.ParseExpression("StringComparison.Ordinal"))));
        }

        [Fact]
        public void SecretScanAvoidsSplitArray()
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase134_1Validation.cs")).GetRoot();

            Assert.True(root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(local =>
                local.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)
                && local.Declaration.Variables.Any(v =>
                    string.Equals(v.Identifier.ValueText, "reader", StringComparison.Ordinal)
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("new StringReader(text)")))));
            Assert.False(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("text.Split('\\n')"))));
        }

        [Fact]
        public void Phase14092MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_92Validation.cs", "--phase140-92", "Phase140_92Validation.Validate");
    }
}
