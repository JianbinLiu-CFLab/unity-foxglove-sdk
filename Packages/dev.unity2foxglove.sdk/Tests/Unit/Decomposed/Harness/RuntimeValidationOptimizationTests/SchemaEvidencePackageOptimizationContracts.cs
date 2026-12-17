// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-91 Roslyn AST contracts for schema evidence package validation optimizations.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-91")]
    [Trait("Domain", "Harness")]
    public sealed class SchemaEvidencePackageOptimizationTests
    {
        [Fact]
        public void Phase110CachesRepoRootAndForbiddenTokenArrays()
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase110Validation.cs")).GetRoot();

            Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("string"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_repoRoot", StringComparison.Ordinal))));
            Assert.True(root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_repoRoot = root"))));
            foreach (var fieldName in new[] { "OptionalRuntimeForbiddenTokenList", "CoreProductionForbiddenTokenList", "R2fuReferenceTokens" })
            {
                Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("string[]"))
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, fieldName, StringComparison.Ordinal))),
                    "Missing cached readonly string[] field: " + fieldName);
            }
            Assert.False(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "OptionalRuntimeForbiddenTokens", StringComparison.Ordinal)
                && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("IEnumerable<string>"))));
        }

        [Fact]
        public void FixtureManifestAndReflectionLookupsAreCached()
        {
            foreach (var file in new[] { "Phase113Validation.cs", "Phase114Validation.cs" })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Runtime(file)).GetRoot();
                Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("Lazy<FoxRunCanonicalManifest>"))
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "FixtureManifestCache", StringComparison.Ordinal))));
                Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                    string.Equals(m.Identifier.ValueText, "FixtureManifest", StringComparison.Ordinal)
                    && m.ExpressionBody != null
                    && SyntaxFactory.AreEquivalent(m.ExpressionBody.Expression, SyntaxFactory.ParseExpression("FixtureManifestCache.Value"))));
            }

            var phase116Root = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase116Validation.cs")).GetRoot();
            Assert.True(phase116Root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("Dictionary<string, MethodInfo>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "MethodCache", StringComparison.Ordinal))));
            Assert.True(phase116Root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("Dictionary<string, MemberInfo>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "MemberCache", StringComparison.Ordinal))));
            Assert.True(phase116Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("MethodCache.TryGetValue"))));
            Assert.True(phase116Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("MemberCache.TryGetValue"))));
            var getMethodsWhereCalls = phase116Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(inv =>
                inv.Expression is MemberAccessExpressionSyntax whereAccess
                && string.Equals(whereAccess.Name.Identifier.ValueText, "Where", StringComparison.Ordinal)
                && whereAccess.Expression is InvocationExpressionSyntax getMethodsInv
                && getMethodsInv.Expression is MemberAccessExpressionSyntax gmAccess
                && string.Equals(gmAccess.Name.Identifier.ValueText, "GetMethods", StringComparison.Ordinal)).ToArray();
            Assert.All(getMethodsWhereCalls, inv =>
                Assert.True(inv.Ancestors().OfType<IfStatementSyntax>().Any(ifStmt =>
                    ifStmt.Condition.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                        SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("MethodCache.TryGetValue")))),
                    "GetMethods().Where() must only run inside a MethodCache miss guard."));
        }

        [Fact]
        public void Phase122ReusesOpcodeCountsPerRecordArray()
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase122Validation.cs")).GetRoot();

            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "OpcodeCounts", StringComparison.Ordinal)
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("Dictionary<byte, int>"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("counts.TryGetValue(opcode, out var count)"))));
            Assert.False(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                m.ExpressionBody != null
                && SyntaxFactory.AreEquivalent(m.ExpressionBody.Expression, SyntaxFactory.ParseExpression("records.Count(r => r.Opcode == opcode)"))));
        }

        [Fact]
        public void Phase14091MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_91Validation.cs", "--phase140-91", "Phase140_91Validation.Validate");
    }
}
