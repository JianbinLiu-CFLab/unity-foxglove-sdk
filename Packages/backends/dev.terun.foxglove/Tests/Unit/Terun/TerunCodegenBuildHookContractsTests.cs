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
            Assert.Single(codegenRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GenerateManifestFilesOnly" && m.ParameterList.Parameters.Count == 0);

            var buildRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            Assert.True(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "WriteTextIfChanged"));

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
