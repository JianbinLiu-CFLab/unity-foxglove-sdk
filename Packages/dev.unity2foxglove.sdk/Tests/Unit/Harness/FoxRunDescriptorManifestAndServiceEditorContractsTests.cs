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
    public sealed class FoxRunDescriptorManifestAndServiceEditorContractsTests
    {
        private static readonly string P44FrRepoRoot = P44FrFindRepoRoot();

        [Fact]
        public void FoxRunConditionGateDiagnosticsAndMessagePackContractsHold()
        {
            var hubTrees = P44FrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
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
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModelValidator.cs");
            var valLiterals = validatorTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>())
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("FOXRUN015", valLiterals);
            Assert.Contains("FOXRUN016", valLiterals);
            Assert.Contains("FOXRUN017", valLiterals);
            Assert.Contains("FoxRun OnlyIf condition member name is invalid or missing.", valLiterals);
            Assert.Contains("FoxRun OnlyIf must name a bool field, bool property, or zero-argument bool method.", valLiterals);

            var testLogGen = P44FrParse("Unity2Foxglove/Assets/Scripts/Generated/TestLog_FoxRun.g.cs");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "/phase185/messagepack/full-duplex");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FoxgloveInput_TryStageTransaction");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "__FoxRunFlushMessagePackTransactions");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "FoxgloveMsgPackReader");

            var foxAttr = P44FrParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Attributes/FoxRunAttribute.cs");
            Assert.Contains(
                foxAttr.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Type.ToString() == "FoxRunEncoding" && p.Identifier.ValueText == "Encoding");
            Assert.Contains(
                foxAttr.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "ProtobufFieldNumber");

            var inputHubTrees = P44FrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveInputHub.cs");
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
            Assert.Contains("PublishFoxRunJsonBytes", pubEmitStrings, StringComparison.Ordinal);

            var golden = P44FrParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Fixtures/FoxRunGenerationModelFixture_FoxRun.golden.cs");
            Assert.Contains(
                golden.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "__foxRunCapture_3_0.Value.ToString"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "global::System.Globalization.CultureInfo.InvariantCulture");

            var csproj = XDocument.Load(P44FrPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase163_23Validation.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void FoxRunDescriptorManifestAndServiceInspectorContractsHold()
        {
            var genCsproj = XDocument.Load(P44FrPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.Contains(
                genCsproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => ((string)e.Attribute("Include") ?? string.Empty).Contains("FoxRunDescriptor", StringComparison.Ordinal));
            var testsCsproj = XDocument.Load(P44FrPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = testsCsproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include") ?? string.Empty)
                .ToList();
            Assert.Contains(compiled, c => c.Contains("FoxRunDescriptor", StringComparison.Ordinal));
            Assert.Contains(compiled, c => string.Equals(c, "FoxServiceEditorSchemaPolishValidation.cs", StringComparison.Ordinal));

            var codeGen = P44FrParse("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            Assert.Contains(
                codeGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxRunReflectionGenerationModelLowerer.Lower");

            var srcEmitter = P44FrParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs");
            Assert.Contains(
                srcEmitter.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EmitClass"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "FoxRunGenerationType"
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
                m => m.Identifier.ValueText == "DrawFoxServicesSection");
            var onInspectorGui = mgrEditorTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "OnInspectorGUI");
            var drawCalls = onInspectorGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "DrawSection"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax)
                .ToList();
            var mcapDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "MCAP Record & Replay");
            var svcDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "FoxServices");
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
