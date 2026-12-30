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
    public sealed class TerunDescriptorWriterContractsTests
    {
        [Fact]
        public void TerunDescriptorWriterContractsHold()
        {
            var codeGen = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            var validateModel = SingleMethod(codeGen, "ValidateGenerationModel");
            var callValidate = validateModel.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "TerunGenerationModelValidator.Validate"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "model");
            var errorCheck = validateModel.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "string.Equals"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].ToString() == "diagnostic.Severity"
                    && inv.ArgumentList.Arguments[1].ToString() == "\"Error\"");
            var throwError = validateModel.DescendantNodes().OfType<ThrowStatementSyntax>()
                .Single(t => t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "InvalidOperationException");
            Assert.True(callValidate.SpanStart < errorCheck.SpanStart);
            Assert.True(errorCheck.SpanStart < throwError.SpanStart);

            var rulesRoot = Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModelValidator/ValidationRules.cs");
            foreach (var expectedMessage in new[]
            {
                "Terun topic is required.",
                "Terun topic must be absolute and start with '/'."
            })
            {
                Assert.Contains(
                    rulesRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "AddError"
                        && inv.ArgumentList.Arguments.Count == 4
                        && inv.ArgumentList.Arguments[0].ToString() == "diagnostics"
                        && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax idLit
                        && idLit.Token.ValueText == "TERUN008"
                        && inv.ArgumentList.Arguments[2].ToString() == "member"
                        && inv.ArgumentList.Arguments[3].Expression is LiteralExpressionSyntax msgLit
                        && msgLit.Token.ValueText == expectedMessage);
            }

            var writerRoot = Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorJsonWriter.cs");
            var writeFloat = SingleMethod(writerRoot, "WriteFloat");
            Assert.Contains(
                writeFloat.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "InvalidOperationException");

            var constantsComments = Comments(Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorConstants.cs"));
            Assert.Contains("format version", constantsComments, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not the package", constantsComments, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("backward-incompatible", constantsComments, StringComparison.OrdinalIgnoreCase);

            var idRoot = Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/IdentifierUtils.cs");
            var sanitizeFileStem = idRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => Comments(m).Contains("File stems are not C# identifiers", StringComparison.Ordinal));
            Assert.Contains(
                sanitizeFileStem.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "sb.ToString()");

            var normalizerComments = Comments(Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunCanonicalTypeNormalizer.cs"));
            Assert.Contains("first comma separates the inner type name", normalizerComments, StringComparison.Ordinal);
            Assert.Contains("without an assembly-qualified inner type", normalizerComments, StringComparison.Ordinal);
        }

        private static CompilationUnitSyntax Parse(string relativePath)
        {
            var full = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(full));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static string Comments(SyntaxNode node)
            => string.Join(
                "\n",
                node.DescendantTrivia()
                    .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                        || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                        || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                        || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                    .Select(t => t.ToFullString()));

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);
    }
}
