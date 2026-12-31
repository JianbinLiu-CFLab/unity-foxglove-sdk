// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Source emitter, fixture, MSBuild descriptor wiring, build preprocess, and FoxgloveLogHub structural contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunEmitterContractTests
    {
        [Fact]
        public void TerunSinkEmitterAndLogHubWiringContractsHold()
        {
            var hubRoot = ParseStructural("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs");
            Assert.Contains(hubRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "TopicSinkRouter"
                     && p.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && p.ExpressionBody?.Expression.ToString() == "_sinkRouter");
            Assert.Contains(hubRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => NormalizeWs(f.Declaration.Type.ToString()) == "Dictionary<IFoxgloveLogSource, SourceState>");

            var hubLifecycle = ParseStructural("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Lifecycle.cs");
            var hubRegistration = ParseStructural("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Registration.cs");
            Assert.Contains(hubRegistration.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryGetTopicSinkRouter"
                     && m.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && m.ParameterList.Parameters.Any(p => p.Modifiers.Any(SyntaxKind.OutKeyword) && p.Type?.ToString() == "TerunTopicSinkRouter"));
            Assert.Contains(hubLifecycle.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression) && a.Left.ToString() == "_sinkRouter.SinkFaulted" && a.Right.ToString() == "OnSinkFaulted");
            Assert.Contains(hubLifecycle.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_sinkRouter.Dispose");

            var update = Assert.Single(hubLifecycle.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            var monoChecks = update.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Count(b => b.IsKind(SyntaxKind.IsExpression) && b.Right.ToString() == "MonoBehaviour")
                + update.DescendantNodes().OfType<IsPatternExpressionSyntax>()
                    .Count(p => p.Pattern.ToString().StartsWith("MonoBehaviour", StringComparison.Ordinal));
            Assert.True(monoChecks <= 1, "FoxgloveLogHub.Update must perform at most one direct MonoBehaviour type-test.");

            var hubScan = ParseStructural("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Scanning.cs");
            Assert.Contains(hubScan.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_sinkRouter.Unregister" && i.ArgumentList.Arguments[0].ToString() == "contract.Topic");
            var onSinkFaulted = Assert.Single(hubScan.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnSinkFaulted");
            Assert.Contains(onSinkFaulted.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogException" && i.ArgumentList.Arguments[0].ToString() == "fault.Exception");
            Assert.Contains(hubScan.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "Topics" && p.Type.ToString() == "FoxgloveLogTopicInfo[]");
            Assert.Contains(hubScan.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "Timers" && p.Type.ToString() == "FixedRatePublishState[]");

            var hubAdd = ParseStructural("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.DeferredSources.cs");
            var addSourceNow = Assert.Single(hubAdd.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "AddSourceNow");
            var arrayCreates = addSourceNow.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Select(a => NormalizeWs(a.Type.ToString())).ToArray();
            Assert.Contains("FoxgloveLogTopicInfo[count]", arrayCreates);
            Assert.Contains("bool[count]", arrayCreates);
            Assert.Contains("FixedRatePublishState[count]", arrayCreates);

            var hubPub = ParseStructural("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Publishing.cs");
            var tryScheduled = Assert.Single(hubPub.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryPublishScheduled");
            Assert.Contains(tryScheduled.ParameterList.Parameters,
                p => p.Type?.ToString() == "FoxgloveLogTopicInfo" && p.Identifier.ValueText == "info");
            Assert.Contains(tryScheduled.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "explicitTrigger" && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(tryScheduled.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => InvokedName(i) == "FoxgloveLog_MarkPublished");

            var tryPublish = Assert.Single(hubPub.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryPublish" && m.Modifiers.Any(SyntaxKind.PrivateKeyword));
            var condPattern = tryPublish.DescendantNodes().OfType<DeclarationPatternSyntax>()
                .First(p => p.Type.ToString() == "IFoxgloveLogConditionSource" && p.Designation.ToString() == "condition");
            var originPattern = tryPublish.DescendantNodes().OfType<DeclarationPatternSyntax>()
                .First(p => p.Type.ToString() == "IFoxglovePublishOriginSource" && p.Designation.ToString() == "origin");
            var publishWsVar = tryPublish.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "publishWebSocket");
            Assert.True(condPattern.SpanStart < originPattern.SpanStart);
            Assert.True(condPattern.SpanStart < publishWsVar.SpanStart);

            var frameEmitter = ParseStructural("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/ClassFrameEmitter.cs");
            Assert.Contains(frameEmitter.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "interfaces.Add"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.StringLiteralExpression)
                     && lit.Token.ValueText == "IFoxgloveTopicSinkSource");

            var pubEmitter = ParseStructural("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/PublishDispatchEmitter/PublishDispatchEmitter.Dispatch.cs");
            var pubEmitterTexts = pubEmitter.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>().Select(s => s.ToString()).ToArray();
            Assert.Contains(pubEmitterTexts, s => s.Contains("IFoxgloveTopicSinkSource.FoxgloveLog_PublishToSinks(int topicIndex, TerunTopicSinkRouter router, ulong nowNs)", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("if (router == null || !router.HasSinks)", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(", StringComparison.Ordinal));
            Assert.DoesNotContain(pubEmitterTexts, s => s.Contains("router.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("TerunEncoding.JSON", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("TerunEncoding.MessagePack", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("__terunLastJson_", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("var __sink_", StringComparison.Ordinal));
        }

        [Fact]
        public void TerunDescriptorWiringGoldenFixturesAndBuildPreprocessContractsHold()
        {
            var genCsproj = XDocument.Load(RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.Contains(
                genCsproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => ((string)e.Attribute("Include") ?? string.Empty).Contains("TerunDescriptor", StringComparison.Ordinal));

            var propsDoc = XDocument.Load(RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props"));
            var compiled = propsDoc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include") ?? string.Empty)
                .ToList();
            Assert.Contains(compiled, c => c.Contains("TerunDescriptor", StringComparison.Ordinal));

            var codeGen = ParseStructural("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.Contains(
                codeGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunReflectionGenerationModelLowerer.Lower");
            var writeIfChanged = Assert.Single(codeGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "WriteSourceFileIfChanged");
            Assert.Contains(writeIfChanged.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "existing"
                     && v.Initializer?.Value is ObjectCreationExpressionSyntax fileInfoCreate
                     && fileInfoCreate.Type.ToString() == "FileInfo"
                     && fileInfoCreate.ArgumentList?.Arguments.Count == 1
                     && fileInfoCreate.ArgumentList.Arguments[0].Expression.ToString() == "path");
            Assert.Single(writeIfChanged.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is BinaryExpressionSyntax b
                       && b.IsKind(SyntaxKind.LogicalAndExpression)
                       && b.Left.ToString() == "existing.Length == bytes.Length"
                       && b.Right.ToString() == "FileContentEquals(path, bytes)");

            var srcEmitter = ParseStructural("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs");
            Assert.Contains(
                srcEmitter.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EmitClass"
                     && m.ParameterList.Parameters.Count == 1
                     && m.ParameterList.Parameters[0].Type?.ToString() == "TerunGenerationType"
                     && m.ParameterList.Parameters[0].Identifier.ValueText == "type");

            var validatorTrees = ParseWithPartials("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs");
            var valLiterals = validatorTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>())
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("TERUN015", valLiterals);
            Assert.Contains("TERUN016", valLiterals);
            Assert.Contains("TERUN017", valLiterals);
            Assert.Contains("Terun OnlyIf condition member name is invalid or missing.", valLiterals);
            Assert.Contains("Terun OnlyIf must name a bool field, bool property, or zero-argument bool method.", valLiterals);

            var pubEmitTrees = ParseWithPartials("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var pubEmitStrings = string.Concat(
                pubEmitTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>())
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText))
                + string.Concat(pubEmitTrees.SelectMany(t => t.DescendantNodes().OfType<InterpolatedStringTextSyntax>())
                    .Select(t => t.TextToken.ValueText));
            Assert.Contains("PublishTerunJsonBytes", pubEmitStrings, StringComparison.Ordinal);

            var testLogGen = ParseStructural("Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/Fixtures/Phase189A_PreExtraction_Terun.g.cs.txt");
            Assert.Contains(testLogGen.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "/phase185/messagepack/full-duplex");
            Assert.Contains(testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FoxgloveInput_TryStageTransaction");
            Assert.Contains(testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "__TerunFlushMessagePackTransactions");
            Assert.Contains(testLogGen.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "FoxgloveMsgPackReader");

            var golden = ParseStructural("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Fixtures/TerunGenerationModelFixture_Terun.golden.g.cs.txt");
            Assert.Contains(golden.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "__terunCapture_3_0.Value.ToString"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression.ToString() == "global::System.Globalization.CultureInfo.InvariantCulture");

            var buildRoot = ParseStructural("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            Assert.Contains(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemoveStaleLinkXml"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].ToString() == "linkPath");
            Assert.Contains(buildRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.Contains("Failed at: delete-stale-link", StringComparison.Ordinal));
            Assert.Contains(buildRoot.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "BuildFailedException");
        }

        private static CompilationUnitSyntax ParseStructural(string relativePath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static List<CompilationUnitSyntax> ParseWithPartials(string relativePath)
        {
            var full = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var list = new List<CompilationUnitSyntax> { ParseStructural(relativePath) };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(ParseStructural(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/')));
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                        list.Add(ParseStructural(Path.GetRelativePath(repoRoot, part).Replace('\\', '/')));
                }
            }

            return list;
        }

        private static string InvokedName(InvocationExpressionSyntax call)
            => call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };

        private static string NormalizeWs(string value)
            => Regex.Replace(value ?? string.Empty, @"\s+", " ").Trim();
    }
}
