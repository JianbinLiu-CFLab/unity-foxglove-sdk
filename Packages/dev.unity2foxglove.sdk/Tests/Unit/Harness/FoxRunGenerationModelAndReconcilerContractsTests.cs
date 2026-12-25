// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class FoxRunGenerationModelAndReconcilerContractsTests
    {
        private static readonly string P41GenRepoRoot = P41GenFindRepoRoot();

        [Fact]
        public void FoxRunTypeIdentityProjectAndFixtureContractsHold()
        {
            var memberRoot = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/Decomposed/FoxRunGenerationModel/GenerationMember.cs");
            foreach (var fieldName in new[] { "EmissionTypeName", "RawObservedTypeName" })
            {
                var field = memberRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.True(P41GenHasExactMods(field, SyntaxKind.PublicKeyword, SyntaxKind.ReadOnlyKeyword), fieldName);
                Assert.Equal("string", field.Declaration.Type.ToString());
            }
            var toTopicMember = P41GenSingleMethod(memberRoot, "ToTopicMember");
            var topicMemberCreation = toTopicMember.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Single(oc => oc.Type.ToString() == "FoxgloveSourceEmitter.TopicMember");
            Assert.Equal("MemberName", topicMemberCreation.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("EmissionTypeName", topicMemberCreation.ArgumentList.Arguments[1].Expression.ToString());

            var comparerRoot = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationDescriptorComparer.cs");
            Assert.Contains(
                comparerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CompareSemantic"
                    && inv.ArgumentList.Arguments.Count == 5
                    && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "emissionTypeName"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "left.EmissionTypeName"
                    && inv.ArgumentList.Arguments[3].Expression.ToString() == "right.EmissionTypeName");

            var csproj = XDocument.Load(P41GenPath(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "FoxRunGenerationDescriptorJsonReader.cs", StringComparison.Ordinal));

            var fixtureRoot = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Fixtures/FoxRunGenerationModelFixture.cs",
                "FOXRUN_FIXTURE_EXTRA");
            var fixtureClass = fixtureRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxRunGenerationModelFixture");
            Assert.Contains(fixtureClass.Members.OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Nested");
            foreach (var (fieldName, fieldType) in new[]
            {
                ("_samples", "float[]"),
                ("_sampleList", "List<float>"),
                ("_optionalCount", "int?"),
                ("_nested", "Nested"),
                ("_position", "UnityEngine.Vector3")
            })
            {
                var field = fixtureClass.Members.OfType<FieldDeclarationSyntax>()
                    .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.Equal(fieldType, field.Declaration.Type.ToString());
            }
        }

        [Fact]
        public void FoxRunValidatorWriterAndDocCommentContractsHold()
        {
            var codeGen = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            var validateModel = P41GenSingleMethod(codeGen, "ValidateGenerationModel");
            var callValidate = validateModel.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "FoxRunGenerationModelValidator.Validate"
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

            var rulesRoot = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/Decomposed/FoxRunGenerationModelValidator/ValidationRules.cs");
            foreach (var expectedMessage in new[]
            {
                "FoxRun topic is required.",
                "FoxRun topic must be absolute and start with '/'."
            })
            {
                Assert.Contains(
                    rulesRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "AddError"
                        && inv.ArgumentList.Arguments.Count == 4
                        && inv.ArgumentList.Arguments[0].ToString() == "diagnostics"
                        && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax idLit
                        && idLit.Token.ValueText == "FOXRUN008"
                        && inv.ArgumentList.Arguments[2].ToString() == "member"
                        && inv.ArgumentList.Arguments[3].Expression is LiteralExpressionSyntax msgLit
                        && msgLit.Token.ValueText == expectedMessage);
            }

            var writerRoot = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationDescriptorJsonWriter.cs");
            var writeFloat = P41GenSingleMethod(writerRoot, "WriteFloat");
            Assert.Contains(
                writeFloat.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "InvalidOperationException");

            var constantsComments = P41GenComments(P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationDescriptorConstants.cs"));
            Assert.Contains("format version", constantsComments, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not the package", constantsComments, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("backward-incompatible", constantsComments, StringComparison.OrdinalIgnoreCase);

            var idRoot = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/IdentifierUtils.cs");
            var sanitizeFileStem = idRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => P41GenComments(m).Contains("File stems are not C# identifiers", StringComparison.Ordinal));
            Assert.Contains(
                sanitizeFileStem.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "sb.ToString()");

            var normalizerComments = P41GenComments(P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunCanonicalTypeNormalizer.cs"));
            Assert.Contains("first comma separates the inner type name", normalizerComments, StringComparison.Ordinal);
            Assert.Contains("without an assembly-qualified inner type", normalizerComments, StringComparison.Ordinal);
        }

        [Fact]
        public void FoxRunReconcilerSchemaInfoAndBuildPreprocessContractsHold()
        {
            var codeGen = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            Assert.Contains(
                codeGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxRunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles");
            foreach (var emitName in new[] { "EmitSourceFile", "EmitServiceSourceFile" })
            {
                var emitMethod = codeGen.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == emitName
                        && m.ParameterList.Parameters.Count >= 1
                        && (m.ParameterList.Parameters[0].Type?.ToString() == "FoxRunGenerationType"
                            || emitName == "EmitServiceSourceFile"));
                Assert.Contains(
                    emitMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    ma => ma.ToString() == "FoxRunGeneratedSourceReconciler.GeneratedSourceSentinel");
            }
            var emitMembers = codeGen.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "EmitSourceFile"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "MemberData[]");
            Assert.Contains(
                emitMembers.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "ArgumentNullException"
                    && oc.ArgumentList.Arguments.Count == 1
                    && oc.ArgumentList.Arguments[0].ToString() == "nameof(members)");
            Assert.Contains(
                emitMembers.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "ArgumentException"
                    && oc.ArgumentList.Arguments.Any(a => a.ToString().Contains("At least one FoxRun member is required", StringComparison.Ordinal)));
            Assert.Contains(
                emitMembers.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "model.Types.Count != 1");

            var schemaWriter = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            var replaceFile = P41GenSingleMethod(schemaWriter, "ReplaceFile");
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
            Assert.Contains("Stable Unity GUID", P41GenComments(schemaWriter), StringComparison.Ordinal);
            var writeResult = P41GenSingleMethod(schemaWriter, "WriteGeneratedInfoFilesWithResult");
            var verifyDecl = writeResult.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "verification"
                    && v.Initializer?.Value.ToString() == "VerifyGeneratedInfo(manifest, source)");
            var writeDecl = writeResult.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "sourceChanged"
                    && v.Initializer?.Value.ToString() == "WriteIfChanged(sourcePath, source)");
            Assert.True(verifyDecl.SpanStart < writeDecl.SpanStart);

            var buildPreprocess = P41GenParse(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunBuildPreprocess.cs");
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

        private static CompilationUnitSyntax P41GenParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(P41GenPath(relativePath)), options);
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static string P41GenComments(SyntaxNode node)
            => string.Join(
                "\n",
                node.DescendantTrivia()
                    .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                        || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                        || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                        || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                    .Select(t => t.ToFullString()));

        private static MethodDeclarationSyntax P41GenSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static bool P41GenHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static string P41GenPath(string relativePath)
            => Path.Combine(P41GenRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string P41GenFindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
