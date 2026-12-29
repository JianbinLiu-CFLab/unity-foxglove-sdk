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
    public sealed class CodegenAndCompileSurfaceContractsTests
    {
        private static readonly string CodegenSurfaceRepoRoot = CodegenSurfaceFindRepoRoot();

        [Fact]
        public void TerunCodegenBuildHookAndScannerContractsHold()
        {
            var codegenRoot = CodegenSurfaceParse("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunCodeGenerator.cs");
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

            var buildRoot = CodegenSurfaceParse("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunBuildPreprocess.cs");
            Assert.True(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "WriteTextIfChanged"));

            var hookRoot = CodegenSurfaceParse("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunManifestPlayModeHook.cs");
            var hookComments = CodegenSurfaceGatherComments(hookRoot);
            Assert.Contains("artifact set", hookComments, StringComparison.Ordinal);
            Assert.Contains("next Play attempt", hookComments, StringComparison.Ordinal);

            var scannerRoot = CodegenSurfaceParse("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunAssemblyScanner.cs");
            Assert.True(scannerRoot.DescendantNodes().OfType<CatchClauseSyntax>().Any(cc =>
                cc.Declaration != null
                && cc.Declaration.Type.ToString() == "ReflectionTypeLoadException"
                && cc.Declaration.Identifier.ValueText == "ex"));
            Assert.True(scannerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Debug.LogWarning"));
            Assert.True(scannerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.Name.Identifier.ValueText == "LoaderExceptions"));
        }

        [Fact]
        public void MessagePackCompileSurfaceLinksMaintainedFiles()
        {
            var propsIncludes = CodegenSurfaceReadCompileIncludes("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props");
            var runtimeIncludes = CodegenSurfaceReadCompileIncludes("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var unitIncludes = CodegenSurfaceReadCompileIncludes("Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj");

            Assert.Contains(propsIncludes, p => p.EndsWith("Editor/Terun/TerunReflectionTypeShapeBuilder.cs", StringComparison.Ordinal));
            Assert.Contains(runtimeIncludes, p => p.EndsWith("../../Editor/Terun/TerunReflectionTypeShapeBuilder.cs", StringComparison.Ordinal));
            Assert.True(File.Exists(Path.Combine(CodegenSurfaceRepoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Unit/TestHelpers/TerunGenerationDescriptorJsonReader.cs")));

            foreach (var name in new[]
                     {
                         "../Runtime/Schemas/MsgPack/FoxgloveMsgPackWriter.cs",
                         "../Runtime/Schemas/MsgPack/FoxgloveMsgPackReader.cs",
                         "../Runtime/Schemas/MsgPack/FoxgloveMsgPackReadLimits.cs"
                     })
            {
                Assert.Contains("$(MSBuildThisFileDirectory)" + name, propsIncludes);
                Assert.Contains("../" + name, runtimeIncludes);
            }
        }

        [Fact]
        public void TerunEncodingInspectorMapsExplicitEnumValues()
        {
            var root = CodegenSurfaceParse("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunEncodingEditorLabels.cs");
            var draw = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "DrawTerunEncoding");

            var selectedDecl = draw.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "selected");
            var toIndex = Assert.IsType<SwitchExpressionSyntax>(selectedDecl.Initializer?.Value);
            Assert.Equal("rawValue", toIndex.GoverningExpression.ToString());
            Assert.Contains(toIndex.Arms, a => a.Pattern.ToString() == "(int)TerunEncoding.Protobuf" && a.Expression.ToString() == "0");
            Assert.Contains(toIndex.Arms, a => a.Pattern.ToString() == "(int)TerunEncoding.JSON" && a.Expression.ToString() == "1");
            Assert.Contains(toIndex.Arms, a => a.Pattern.ToString() == "(int)TerunEncoding.MessagePack" && a.Expression.ToString() == "2");

            var assign = draw.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == "property.intValue");
            var fromIndex = Assert.IsType<SwitchExpressionSyntax>(assign.Right);
            Assert.Equal("selected", fromIndex.GoverningExpression.ToString());
            Assert.Contains(fromIndex.Arms, a => a.Pattern.ToString() == "0" && a.Expression.ToString() == "(int)TerunEncoding.Protobuf");
            Assert.Contains(fromIndex.Arms, a => a.Pattern.ToString() == "1" && a.Expression.ToString() == "(int)TerunEncoding.JSON");
            Assert.Contains(fromIndex.Arms, a => a.Pattern is DiscardPatternSyntax && a.Expression.ToString() == "(int)TerunEncoding.MessagePack");
        }

        private static string[] CodegenSurfaceReadCompileIncludes(string relativePath)
        {
            var full = Path.Combine(CodegenSurfaceRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            var doc = XDocument.Load(full);
            return doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/'))
                .ToArray();
        }

        private static string CodegenSurfaceGatherComments(SyntaxNode node)
            => string.Join("\n", node.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode CodegenSurfaceParse(string relativePath)
        {
            var full = Path.Combine(CodegenSurfaceRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string CodegenSurfaceFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
