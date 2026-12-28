// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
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
    public sealed class TerunDescriptorManifestAndServiceEditorContractsTests
    {
        private static readonly string P44FrRepoRoot = P44FrFindRepoRoot();

        [Fact]
        public void TerunConditionGateDiagnosticsAndMessagePackContractsHold()
        {
            var hubTrees = P44FrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/FoxgloveLogHub.cs");
            var tryPublish = hubTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "TryPublish" && m.Modifiers.Any(SyntaxKind.PrivateKeyword));
            var condPattern = tryPublish.DescendantNodes().OfType<DeclarationPatternSyntax>()
                .First(p => p.Type.ToString() == "IFoxgloveLogConditionSource" && p.Designation.ToString() == "condition");
            var originPattern = tryPublish.DescendantNodes().OfType<DeclarationPatternSyntax>()
                .First(p => p.Type.ToString() == "IFoxglovePublishOriginSource" && p.Designation.ToString() == "origin");
            var publishWsVar = tryPublish.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "publishWebSocket");
            Assert.True(condPattern.SpanStart < originPattern.SpanStart);
            Assert.True(condPattern.SpanStart < publishWsVar.SpanStart);

            var validatorTrees = P44FrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs");
            var valLiterals = validatorTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>())
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("TERUN015", valLiterals);
            Assert.Contains("TERUN016", valLiterals);
            Assert.Contains("TERUN017", valLiterals);
            Assert.Contains("Terun OnlyIf condition member name is invalid or missing.", valLiterals);
            Assert.Contains("Terun OnlyIf must name a bool field, bool property, or zero-argument bool method.", valLiterals);

            var testLogGen = P44FrParse("Packages/dev.unity2foxglove.sdk/Tests/Unit/Terun/Fixtures/Phase189A_PreExtraction_Terun.g.cs.txt");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "/phase185/messagepack/full-duplex");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FoxgloveInput_TryStageTransaction");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "__TerunFlushMessagePackTransactions");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "FoxgloveMsgPackReader");

            var terunAttr = P44FrParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Attributes/TerunAttribute.cs");
            Assert.Contains(
                terunAttr.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Type.ToString() == "TerunEncoding" && p.Identifier.ValueText == "Encoding");
            Assert.Contains(
                terunAttr.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "ProtobufFieldNumber");

            var inputHubTrees = P44FrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/FoxgloveInputHub.cs");
            Assert.Contains(
                inputHubTrees.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => i.Expression.ToString() == "_router.Dispatch");

            var pubEmitTrees = P44FrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var pubEmitStrings = string.Concat(
                pubEmitTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>())
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText))
                + string.Concat(pubEmitTrees.SelectMany(t => t.DescendantNodes().OfType<InterpolatedStringTextSyntax>())
                    .Select(t => t.TextToken.ValueText));
            Assert.Contains("PublishTerunJsonBytes", pubEmitStrings, StringComparison.Ordinal);

            var golden = P44FrParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Fixtures/TerunGenerationModelFixture_Terun.golden.cs");
            Assert.Contains(
                golden.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "__terunCapture_3_0.Value.ToString"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "global::System.Globalization.CultureInfo.InvariantCulture");

            var csproj = XDocument.Load(P44FrPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase163_23Validation.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void TerunDescriptorManifestAndServiceInspectorContractsHold()
        {
            var genCsproj = XDocument.Load(P44FrPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.Contains(
                genCsproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => ((string)e.Attribute("Include") ?? string.Empty).Contains("TerunDescriptor", StringComparison.Ordinal));
            var testsCsproj = XDocument.Load(P44FrPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = testsCsproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include") ?? string.Empty)
                .ToList();
            Assert.Contains(compiled, c => c.Contains("TerunDescriptor", StringComparison.Ordinal));
            Assert.Contains(compiled, c => string.Equals(c, "TerunServiceEditorSchemaPolishValidation.cs", StringComparison.Ordinal));

            var codeGen = P44FrParse("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunCodeGenerator.cs");
            Assert.Contains(
                codeGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunReflectionGenerationModelLowerer.Lower");

            var srcEmitter = P44FrParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs");
            Assert.Contains(
                srcEmitter.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EmitClass"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "TerunGenerationType"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "type");

            var manifestBuilder = P44FrParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            Assert.Contains(
                manifestBuilder.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LogicalOrExpression)
                    && b.ToString() == "entry.SupportsJson || entry.SupportsProtobuf");
            Assert.Contains(
                manifestBuilder.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "entry.FoxgloveSchemaName");

            var manifestWriter = P44FrParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs");
            Assert.Contains(
                manifestWriter.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FileContentEqualsOnce");
            Assert.Contains(
                manifestWriter.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "AggregateException");

            var mgrEditorTrees = P44FrParseWithPartials("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            Assert.Contains(
                mgrEditorTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "DrawTerunServicesSection");
            var onInspectorGui = mgrEditorTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "OnInspectorGUI");
            var drawCalls = onInspectorGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "DrawSection"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax)
                .ToList();
            var mcapDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "MCAP Record & Replay");
            var svcDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "TerunServices");
            var diagDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "Diagnostics");
            Assert.True(mcapDraw.SpanStart < svcDraw.SpanStart && svcDraw.SpanStart < diagDraw.SpanStart);
        }

        private static string P44FrPath(string relativePath)
            => Path.Combine(P44FrRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P44FrParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P44FrPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P44FrParseWithPartials(string relativePath)
        {
            var full = P44FrPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                {
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                }
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                    {
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
                    }
                }
            }
            return list;
        }

        private static string P44FrFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
