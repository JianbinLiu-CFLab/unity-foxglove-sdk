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
    public sealed class TerunArtifactWriteContractsTests
    {
        [Fact]
        public void TerunArtifactWriteContractsHold()
        {
            var codeGen = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.Contains(
                codeGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles");

            var schemaWriter = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunSchemaInfoWriter.cs");
            var replaceFile = SingleMethod(schemaWriter, "ReplaceFile");
            Assert.Contains(
                replaceFile.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "File.Replace"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].ToString() == "tempPath"
                    && inv.ArgumentList.Arguments[1].ToString() == "path"
                    && inv.ArgumentList.Arguments[2].ToString() == "null");
            Assert.Contains(
                replaceFile.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CopyTempOverDestination"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].ToString() == "tempPath"
                    && inv.ArgumentList.Arguments[1].ToString() == "path");
            var writerComments = string.Join(
                "\n",
                schemaWriter.DescendantTrivia()
                    .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                        || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                        || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                        || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                    .Select(t => t.ToFullString()));
            Assert.Contains("Stable Unity GUID", writerComments, StringComparison.Ordinal);
            var writeResult = SingleMethod(schemaWriter, "WriteGeneratedInfoFilesWithResult");
            var verifyDecl = writeResult.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "verification"
                    && v.Initializer?.Value.ToString() == "VerifyGeneratedInfo(manifest, source)");
            var writeDecl = writeResult.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "sourceChanged"
                    && v.Initializer?.Value.ToString() == "WriteIfChanged(sourcePath, source)");
            Assert.True(verifyDecl.SpanStart < writeDecl.SpanStart);

            var buildPreprocess = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            Assert.Contains(
                buildPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.Refresh"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "ImportAssetOptions.ForceSynchronousImport");
            Assert.Contains(
                buildPreprocess.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("Failed at: asset-refresh", StringComparison.Ordinal));
        }

        private static CompilationUnitSyntax Parse(string relativePath)
        {
            var full = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(full));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);
    }
}
