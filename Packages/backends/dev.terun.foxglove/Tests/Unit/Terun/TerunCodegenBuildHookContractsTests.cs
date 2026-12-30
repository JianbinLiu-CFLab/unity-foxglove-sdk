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
    public sealed class TerunCodegenBuildHookContractsTests
    {
        [Fact]
        public void TerunCodegenBuildHookContractsHold()
        {
            var codegenRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.True(codegenRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "WriteSourceFileIfChanged"));
            var genManifest = codegenRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GenerateManifestFilesOnly" && m.ParameterList.Parameters.Count == 0);
            var genManifestDoc = string.Join("\n", genManifest.GetLeadingTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToString()));
            Assert.Contains("schema info", genManifestDoc, StringComparison.Ordinal);
            Assert.Contains("generation descriptor", genManifestDoc, StringComparison.Ordinal);

            var buildRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            Assert.True(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "WriteTextIfChanged"));

            var hookRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs");
            var hookComments = string.Join("\n", hookRoot.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));
            Assert.Contains("artifact set", hookComments, StringComparison.Ordinal);
            Assert.Contains("next Play attempt", hookComments, StringComparison.Ordinal);

            var scannerRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunAssemblyScanner.cs");
            Assert.True(scannerRoot.DescendantNodes().OfType<CatchClauseSyntax>().Any(cc =>
                cc.Declaration != null
                && cc.Declaration.Type.ToString() == "ReflectionTypeLoadException"
                && cc.Declaration.Identifier.ValueText == "ex"));
            Assert.True(scannerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Debug.LogWarning"));
            Assert.True(scannerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.Name.Identifier.ValueText == "LoaderExceptions"));
        }

        private static SyntaxNode Parse(string relativePath)
        {
            var full = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }
    }
}
