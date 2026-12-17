// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-90 Roslyn AST contracts for optional ROS2 validation optimizations.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-90")]
    [Trait("Domain", "Harness")]
    public sealed class OptionalRos2ValidationOptimizationTests
    {
        [Fact]
        public void Phase115RoslynValidationsCacheMetadataReferences()
        {
            foreach (var file in new[] { "Phase115EValidation.cs", "Phase115FValidation.cs" })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Runtime(file)).GetRoot();
                VerifyCachedMetadataReferencesField(root);
                Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                    string.Equals(m.Identifier.ValueText, "References", StringComparison.Ordinal)
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ExpressionBody != null
                    && SyntaxFactory.AreEquivalent(m.ExpressionBody.Expression, SyntaxFactory.ParseExpression("CachedReferences.Value"))));
            }

            var phase115GRoot = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase115GValidation.cs")).GetRoot();
            VerifyCachedMetadataReferencesField(phase115GRoot);
            Assert.True(phase115GRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("CachedReferences.Value"))));
        }

        [Fact]
        public void Phase105ReusesNormalizedSummaryLines()
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase105Validation.cs")).GetRoot();

            Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("Dictionary<string, string[]>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "SummaryLineCache", StringComparison.Ordinal))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SummaryLineCache.Clear()"))));
            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "ReadRepoLines", StringComparison.Ordinal)
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("string[]"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is IdentifierNameSyntax id
                && string.Equals(id.Identifier.ValueText, "WindowBefore", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count >= 2
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("lines"))
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[1].Expression, SyntaxFactory.ParseExpression("declaration"))));
        }

        [Fact]
        public void OptionalEditorAndRuntimeScansAvoidRepeatedEnumeration()
        {
            var phase107Source = TestSources.Runtime("Phase107Validation.cs");
            var phase107Root = CSharpSyntaxTree.ParseText(phase107Source).GetRoot();
            var phase108Root = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase108Validation.cs")).GetRoot();

            Assert.Equal(1, TestSources.Count(phase107Source, "Directory.GetFiles(editorRoot, \"*.*\", SearchOption.AllDirectories)"));
            Assert.True(phase107Root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                string.Equals(v.Identifier.ValueText, "editorFiles", StringComparison.Ordinal)
                && v.Initializer != null
                && v.Initializer.Value is InvocationExpressionSyntax inv
                && SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("Directory.GetFiles"))
                && inv.ArgumentList.Arguments.Count >= 1
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("editorRoot"))));
            Assert.True(phase107Root.DescendantNodes().OfType<ForEachStatementSyntax>().Any(fe =>
                string.Equals(fe.Identifier.ValueText, "path", StringComparison.Ordinal)
                && SyntaxFactory.AreEquivalent(fe.Expression, SyntaxFactory.ParseExpression("editorFiles.Where(HasTextExtension)"))));

            Assert.True(phase108Root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("IReadOnlyList<string>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_runtimeTextFiles", StringComparison.Ordinal))));
            Assert.True(phase108Root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_runtimeTextFiles = null"))));
            var runtimeFilesMethod = phase108Root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => string.Equals(m.Identifier.ValueText, "RuntimeTextFiles", StringComparison.Ordinal)
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("IReadOnlyList<string>")));
            Assert.True(runtimeFilesMethod.DescendantNodes().OfType<ReturnStatementSyntax>().Any(r =>
                r.Expression != null && SyntaxFactory.AreEquivalent(r.Expression, SyntaxFactory.ParseExpression("_runtimeTextFiles"))));
        }

        [Fact]
        public void HashSidecarsAreDecodedFromSingleByteRead()
        {
            foreach (var file in new[] { "Phase112Validation.cs", "Phase115Validation.cs" })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Runtime(file)).GetRoot();
                Assert.False(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("File.ReadAllText(hashPath)"))));
                Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Encoding.ASCII.GetString(hashBytes)"))));
            }
        }

        [Fact]
        public void Phase14090MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_90Validation.cs", "--phase140-90", "Phase140_90Validation.Validate");

        private static void VerifyCachedMetadataReferencesField(SyntaxNode root)
        {
            Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("Lazy<MetadataReference[]>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "CachedReferences", StringComparison.Ordinal))));
        }
    }
}
