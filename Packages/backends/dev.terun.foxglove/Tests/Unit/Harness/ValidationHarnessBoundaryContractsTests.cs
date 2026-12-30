// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ValidationHarnessBoundaryContractsTests
    {
        [Fact]
        public void ValidationHarnessBoundaryContractsHold()
        {
            var sampleAssets = Parse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs");
            Assert.Contains(
                sampleAssets.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => HasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "Lazy<string>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "RepoRoot"));
            Assert.Contains(
                sampleAssets.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "RepoRoot.Value");

            var repoReaders = Parse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Decomposed/PhaseValidationSourceHelpers/RepositoryReaders.cs");
            var splitReaders = Parse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Decomposed/PhaseValidationSourceHelpers/SplitReaders.cs");
            Assert.Contains(
                splitReaders.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                u => u.Name?.ToString() == "System.Text");
            var readCam = splitReaders.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReadCameraPublisherSources");
            Assert.Contains(
                readCam.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "StringBuilder");
            Assert.Contains(
                readCam.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "source.Append"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "File.ReadAllText(file)");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FindRequiredRepoRoot");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadRequiredRepoText");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Missing repository file", StringComparison.Ordinal));
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
    }
}
