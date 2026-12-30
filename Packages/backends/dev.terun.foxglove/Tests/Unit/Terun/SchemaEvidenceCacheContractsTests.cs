// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class SchemaEvidenceCacheContractsTests
    {
        [Fact]
        public void SchemaEvidenceCachingContractsHold()
        {
            var pathsRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            var cachedRootField = FindField(pathsRoot, "CachedProjectRoot");
            Assert.NotNull(cachedRootField);
            AssertMods(cachedRootField.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.Equal("Lazy<string>", cachedRootField.Declaration.Type.ToString());
            var cachedRootVar = cachedRootField.Declaration.Variables.Single(v => v.Identifier.ValueText == "CachedProjectRoot");
            Assert.NotNull(cachedRootVar.Initializer);
            Assert.Equal("new Lazy<string>(ResolveProjectRoot)", cachedRootVar.Initializer.Value.ToString());

            var projectRootProp = pathsRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "ProjectRoot");
            AssertMods(projectRootProp.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("string", projectRootProp.Type.ToString());
            Assert.NotNull(projectRootProp.ExpressionBody);
            Assert.Equal("CachedProjectRoot.Value", projectRootProp.ExpressionBody.Expression.ToString());

            var settingsRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            var cacheKeyField = FindField(settingsRoot, "s_resolvedRootCacheKey");
            Assert.NotNull(cacheKeyField);
            AssertMods(cacheKeyField.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("string", cacheKeyField.Declaration.Type.ToString());
            var cacheKeyVar = cacheKeyField.Declaration.Variables.Single(v => v.Identifier.ValueText == "s_resolvedRootCacheKey");
            Assert.Null(cacheKeyVar.Initializer);

            var tryNorm = FindMethod(settingsRoot, "TryNormalizeAssetsRootCached");
            AssertMods(tryNorm.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("bool", tryNorm.ReturnType.ToString());
            Assert.Equal(3, tryNorm.ParameterList.Parameters.Count);

            var drawSettings = FindMethod(settingsRoot, "DrawSettings");
            Assert.True(drawSettings.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                l.Declaration.Variables.Any(v =>
                    v.Identifier.ValueText == "resolvedRoot"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "ResolveCurrentEvidenceRootCached"
                    && inv.ArgumentList.Arguments.Count == 0)));
            Assert.True(HasCall(drawSettings, "TryNormalizeAssetsRootCached", firstArg: "root"));
            Assert.True(
                HasCall(drawSettings, "System.IO.Directory.CreateDirectory", exactArgs: new[] { "resolvedRoot" })
                || HasCall(drawSettings, "Directory.CreateDirectory", exactArgs: new[] { "resolvedRoot" }));
            Assert.True(HasCall(drawSettings, "EditorUtility.RevealInFinder", exactArgs: new[] { "resolvedRoot" }));

            var directResolveCalls = settingsRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "Unity2FoxgloveSchemaEvidencePaths.ResolveCurrentEvidenceRoot")
                .ToArray();
            var onlyResolveCall = Assert.Single(directResolveCalls);
            var enclosingMethod = onlyResolveCall.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            Assert.NotNull(enclosingMethod);
            Assert.Equal("ResolveCurrentEvidenceRootCached", enclosingMethod.Identifier.ValueText);

            var builderRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            var buildTerun = FindMethod(builderRoot, "BuildTerunSection");
            var typeLoop = buildTerun.DescendantNodes().OfType<ForEachStatementSyntax>()
                .Single(f => f.Identifier.ValueText == "type" && f.Expression.ToString() == "types");
            Assert.True(typeLoop.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.AddAssignmentExpression)
                && a.Left.ToString() == "contracts"
                && a.Right.ToString() == "type.Contracts.Count"));
            Assert.True(typeLoop.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.AddAssignmentExpression)
                && a.Left.ToString() == "fields"
                && a.Right.ToString() == "contract.Fields.Count"));

            Assert.True(builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "TerunManifestHasher.Sha256Hex"));

            var sortedField = FindField(builderRoot, "SortedSdkTypedPublisherEntries");
            Assert.NotNull(sortedField);
            AssertMods(sortedField.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.Equal("Lazy<IReadOnlyList<Unity2FoxgloveSdkTypedPublisherEntry>>", sortedField.Declaration.Type.ToString());

            var buildSdk = FindMethod(builderRoot, "BuildSdkTypedPublishersSection");
            Assert.True(buildSdk.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                l.Declaration.Variables.Any(v =>
                    v.Identifier.ValueText == "entries"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "GetSortedSdkTypedPublisherEntries"
                    && inv.ArgumentList.Arguments.Count == 0)));
            Assert.True(buildSdk.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(m => m.ToString() == "entries.Count"));

            var getSorted = FindMethod(builderRoot, "GetSortedSdkTypedPublisherEntries");
            Assert.True(getSorted.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Any(r => r.Expression != null && r.Expression.ToString() == "SortedSdkTypedPublisherEntries.Value"));

            var buildSorted = FindMethod(builderRoot, "BuildSortedSdkTypedPublisherEntries");
            Assert.True(HasCall(buildSorted, "ValidatePublisherCatalog", exactArgs: new[] { "entries" }));

            var hasherRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunManifest/TerunManifestHasher.cs");
            var sha256Hex = FindMethod(hasherRoot, "Sha256Hex");
            Assert.True(sha256Hex.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                !l.UsingKeyword.IsKind(SyntaxKind.None)
                && l.Declaration.Variables.Any(v =>
                    v.Identifier.ValueText == "sha"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "SHA256.Create()")));
        }

        private static void AssertMods(SyntaxTokenList mods, params SyntaxKind[] expected)
        {
            foreach (var kind in expected)
                Assert.True(mods.Any(m => m.IsKind(kind)), $"Missing modifier {kind} in [{mods}]");
        }

        private static FieldDeclarationSyntax FindField(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool HasCall(SyntaxNode scope, string expr, string[] exactArgs = null, string firstArg = null)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
            {
                if (inv.Expression.ToString() != expr)
                    return false;
                var args = inv.ArgumentList.Arguments;
                if (exactArgs != null)
                    return args.Count == exactArgs.Length && args.Select(a => a.ToString()).SequenceEqual(exactArgs);
                if (firstArg != null)
                    return args.Count >= 1 && args[0].ToString() == firstArg;
                return true;
            });

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
    }
}
