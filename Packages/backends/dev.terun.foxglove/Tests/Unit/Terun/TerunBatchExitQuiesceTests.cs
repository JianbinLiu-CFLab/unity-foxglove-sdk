// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Roslyn AST contracts for batch exit quiescing, stream declaration validation, and transport marker probe.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

using static Unity.FoxgloveSDK.UnitTests.TestHelpers.TerunGeneratorTestHarness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunBatchExitQuiesceTests
    {
        [Fact]
        [Trait("Phase", "184-G")]
        public void BatchExitQuiescesTerunSourcesBeforePlayModeShutdown()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/"
                + "Phase184BatchModeProfileProbe.cs");
            var root = CSharpSyntaxTree.ParseText(
                source,
                new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY_EDITOR" })).GetRoot();
            var scheduleExit = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => string.Equals(m.Identifier.ValueText, "SchedulePlayModeExit", StringComparison.Ordinal));

            Assert.True(root.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText.StartsWith("PHASE184G_BATCH_SOURCES_QUIESCED", StringComparison.Ordinal)));
            Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("route.isActiveAndEnabled"))));
            var exitSchedule = scheduleExit.DescendantNodes().OfType<AssignmentExpressionSyntax>().FirstOrDefault(a =>
                a.IsKind(SyntaxKind.AddAssignmentExpression)
                && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("EditorApplication.delayCall"))
                && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("ExitPlayModeNow")));
            var quiesceCall = scheduleExit.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("QuiesceAcceptanceSources()")));
            Assert.NotNull(exitSchedule);
            Assert.NotNull(quiesceCall);
            Assert.True(exitSchedule!.SpanStart < quiesceCall!.SpanStart);
            Assert.True(scheduleExit.DescendantNodes().OfType<CatchClauseSyntax>().Any(c =>
                c.Declaration != null
                && string.Equals(c.Declaration.Type.ToString(), "Exception", StringComparison.Ordinal)
                && string.Equals(c.Declaration.Identifier.ValueText, "exception", StringComparison.Ordinal)));
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void BatchProbeRestoresDeadlinesAndKeepsExitIdempotentAcrossReload()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/"
                + "Phase184BatchModeProfileProbe.cs");
            var root = CSharpSyntaxTree.ParseText(
                source,
                new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY_EDITOR" })).GetRoot();
            var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            var attach = methods.Single(m => string.Equals(m.Identifier.ValueText, "AttachHandlers", StringComparison.Ordinal));
            var open = methods.Single(m => string.Equals(m.Identifier.ValueText, "OpenSceneAndEnterPlayMode", StringComparison.Ordinal));
            var retry = methods.Single(m => string.Equals(m.Identifier.ValueText, "RetryCanceledPlayEntry", StringComparison.Ordinal));
            var requestEditorExit = methods.Single(m => string.Equals(m.Identifier.ValueText, "RequestEditorExit", StringComparison.Ordinal));
            var queueRetry = methods.Single(m => string.Equals(m.Identifier.ValueText, "QueuePlayEntryRetry", StringComparison.Ordinal));
            var workerResults = methods.Single(m => string.Equals(m.Identifier.ValueText, "AllRequiredWorkerResultsReady", StringComparison.Ordinal));

            Assert.True(attach.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("RestoreRunState()"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("PersistTime(\"started-at\", value)"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("SessionState.SetBool"))
                && inv.ArgumentList.Arguments.Count >= 1
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("SessionKey(\"terminal-pass-observed\")"))));
            Assert.True(open.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SessionState.GetBool(SessionKey(\"exit-requested\"), false)"))));
            Assert.True(open.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("StartupDeadlineExpired()"))));
            Assert.True(retry.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("StartupDeadlineExpired()"))));
            Assert.True(requestEditorExit.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                string.Equals(id.Identifier.ValueText, "_editorExitQueued", StringComparison.Ordinal)));
            Assert.True(requestEditorExit.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SessionKey(\"exit-code\")"))));
            Assert.False(queueRetry.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SessionState.SetBool(SessionKey(\"play-entry-retry-queued\"), true)"))));
            Assert.True(queueRetry.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SchedulePlayEntryAttempt()"))));
            Assert.True(workerResults.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("_requiredWorkerResultPaths.Length == 0"))));
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void BatchProbeRequiresTokenBoundariesOnBothSides()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/"
                + "Phase184BatchModeProfileProbe.cs");
            var root = CSharpSyntaxTree.ParseText(
                source,
                new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY_EDITOR" })).GetRoot();
            var matcher = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => string.Equals(m.Identifier.ValueText, "HasExactRunToken", StringComparison.Ordinal));

            Assert.True(matcher.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("index > 0 && !char.IsWhiteSpace(condition[index - 1])"))));
            Assert.True(matcher.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("end == condition.Length || char.IsWhiteSpace(condition[end])"))));
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void BatchNativeAcceptanceRetriesPlayCanceledBeforeEditModeTransition()
        {
            foreach (var path in new[]
                     {
                         "Unity2Foxglove/Assets/Editor/ManualAcceptance/"
                         + "Phase181BatchModeCustomRos2InteropProbe.cs",
                         "Unity2Foxglove/Assets/Editor/ManualAcceptance/"
                         + "Phase184BatchModeProfileProbe.cs",
                     })
            {
                var root = CSharpSyntaxTree.ParseText(
                    Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(path),
                    new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY_EDITOR" })).GetRoot();
                Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SessionState.SetBool(SessionKey(\"play-entry-pending\"), true)"))));
                Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                    string.Equals(m.Identifier.ValueText, "RetryCanceledPlayEntry", StringComparison.Ordinal)));
                Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SessionState.GetBool(SessionKey(\"play-entry-pending\"), false)"))));
            }
        }

        [Theory]
        [Trait("Phase", "184-E")]
        [InlineData(1, "field", false, 0L)]
        [InlineData(3, "field", false, 0L)]
        [InlineData(2, "property", false, 0L)]
        [InlineData(2, "field", true, 0L)]
        [InlineData(2, "field", false, (long)TerunNamedArgumentPresence.PublishTransportIds)]
        [InlineData(2, "field", false, (long)TerunNamedArgumentPresence.Policy)]
        [InlineData(2, "field", false, (long)TerunNamedArgumentPresence.Hz)]
        [InlineData(2, "field", false, (long)TerunNamedArgumentPresence.Tolerance)]
        [InlineData(2, "field", false, (long)TerunNamedArgumentPresence.OnlyIf)]
        public void ReflectionLowererRejectsIllegalStreamDeclarationShapes(
            int mode,
            string memberKind,
            bool isAggregateMember,
            long namedArgumentPresence)
        {
            var model = TerunReflectionGenerationModelLowerer.Lower(new[]
            {
                new TerunReflectionGenerationMember(
                    "Demo",
                    "Streams",
                    "_stream",
                    memberKind,
                    "System.Int32",
                    "int",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/stream",
                    schemaName: "",
                    hz: -1f,
                    policy: 0,
                    tolerance: 0f,
                    rawMemberOrder: 0,
                    conditionalSymbols: "",
                    isAggregateMember: isAggregateMember,
                    mode: mode,
                    namedArgumentPresence:
                        (TerunNamedArgumentPresence)namedArgumentPresence,
                    isStream: true)
            });

            Assert.True(TerunGenerationModelValidator.Validate(model).Any(diagnostic => diagnostic.Id == "TERUN215"));
        }

        [Fact]
        [Trait("Phase", "184-E")]
        public void ReflectionLowererAcceptsValidSubscribeStreamFieldShape()
        {
            var model = TerunReflectionGenerationModelLowerer.Lower(new[]
            {
                new TerunReflectionGenerationMember(
                    "Demo",
                    "Streams",
                    "_stream",
                    "field",
                    "System.Int32",
                    "int",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/stream",
                    schemaName: "",
                    hz: -1f,
                    policy: 0,
                    tolerance: 0f,
                    rawMemberOrder: 0,
                    conditionalSymbols: "",
                    mode: (int)TerunFlow.Subscribe,
                    isStream: true)
            });

            Assert.False(TerunGenerationModelValidator.Validate(model).Any(diagnostic => diagnostic.Id == "TERUN215"));
        }

        [Fact]
        [Trait("Phase", "184-F")]
        public void TestLogFixtureMatchesRoslynEmitter()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs");
            var messagePackSource = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.MessagePack.cs");
            var result = RunGenerator(source, messagePackSource);
            var core = result.Results
                .Single()
                .GeneratedSources
                .Single(generated => generated.HintName == "TestLog_Terun.g.cs")
                .SourceText
                .ToString();
            var expected = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/Fixtures/Phase189A_PreExtraction_Terun.g.cs.txt");

            Assert.Equal(NormalizeGeneratedSource(expected).TrimEnd(), NormalizeGeneratedSource(core).TrimEnd());
        }

        [Theory]
        [Trait("Phase", "184-E")]
        [InlineData("private TerunStream<int> _stream;")]
        [InlineData("private TerunStream<int> _stream = null;")]
        [InlineData("private TerunStream<int> _stream = default;")]
        public void RoslynRejectsStreamWithoutNonNullFieldInitializer(string declaration)
        {
            var result = RunGenerator($@"
using Terun;
namespace Demo
{{
    public partial class Streams
    {{
        [Terun(""/stream"", Mode = TerunFlow.Subscribe)]
        {declaration}
    }}
}}");

            Assert.True(result.Diagnostics.Any(diagnostic => diagnostic.Id == "TERUN216"));
        }

        [Fact]
        [Trait("Phase", "184-E")]
        public void RoslynRejectsMultipleTerunAttributesOnOneStream()
        {
            var result = RunGenerator(@"
using Terun;
namespace Demo
{
    public partial class Streams
    {
        [Terun(""/one"", Mode = TerunFlow.Subscribe)]
        [Terun(""/two"", Mode = TerunFlow.Subscribe)]
        private TerunStream<int> _stream = new TerunStream<int>();
    }
}");

            Assert.True(result.Diagnostics.Any(diagnostic => diagnostic.Id == "TERUN215"));
        }
    }
}
