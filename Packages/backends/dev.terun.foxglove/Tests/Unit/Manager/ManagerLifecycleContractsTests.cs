// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Consolidated Manager contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerLifecycleContractsTests
    {
        [Fact]
        public void ManagerClientDispatchAndStopTailContractsHold()
        {
            var clientEventsRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            var drain = ClientDispatchFindMethod(clientEventsRoot, "DrainClientEventQueue");
            Assert.True(ClientDispatchHasInvocation(drain, "Volatile.Read", "ref _connectionState.ChannelSessionGeneration"));
            Assert.True(ClientDispatchHasInvocation(drain, "ClientEventGenerationGate.IsCurrent", "evt.Generation", "generation"));
            Assert.True(drain.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_clientEventDispatchState.InvokeMessage"));
            Assert.True(ClientDispatchHasInvocation(drain, "WarnClientEventRetirementDrop", "discardedEvents", "discardedBytes", "generation"));
            Assert.True(drain.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "drainIndex"
                && a.Right.ToString() == "_clientEventDrainScratch.Count"));

            var forwardersRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.RuntimeForwarders.cs");
            var attach = ClientDispatchFindMethod(forwardersRoot, "AttachRuntimeForwarders");
            Assert.True(attach.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_runtimeForwarderSession"
                && a.Right.ToString() == "session"));
            Assert.True(attach.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.AddAssignmentExpression)
                && a.Left.ToString() == "session.OnClientMessageWithEncoding"
                && a.Right.ToString() == "_clientMessageForwarder"));

            var serverRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var detach = ClientDispatchFindMethod(serverRoot, "DetachRuntimeForwarders");
            Assert.True(detach.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                && a.Left.ToString() == "session"
                && a.Right.ToString() == "_runtimeForwarderSession ?? _runtime?.CleanupSession"));

            var clearCall = detach.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "ClearRuntimeForwarderSessionIfDetached"
                    && inv.ArgumentList.Arguments.Count == 0);
            var throwCall = detach.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                .FirstOrDefault(ca => ca.Expression.ToString() == "firstFailure"
                    && ca.WhenNotNull.ToString() == ".Throw()");
            Assert.NotNull(clearCall);
            Assert.NotNull(throwCall);
            Assert.True(clearCall.SpanStart < throwCall.SpanStart);

            var clearMethod = ClientDispatchFindMethod(serverRoot, "ClearRuntimeForwarderSessionIfDetached");
            Assert.True(clearMethod.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("void", clearMethod.ReturnType.ToString());
            Assert.Empty(clearMethod.ParameterList.Parameters);

            var startupCleanup = ClientDispatchFindMethod(serverRoot, "CleanupStartupAfterFailure");
            Assert.True(startupCleanup.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.NotNull(startupCleanup.Body);
            var firstStmt = startupCleanup.Body.Statements.FirstOrDefault();
            Assert.IsType<ExpressionStatementSyntax>(firstStmt);
            Assert.Equal("RetireClientEventIngress()", ((ExpressionStatementSyntax)firstStmt).Expression.ToString());

            var stopMethod = serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "FoxgloveManagerTeardownState.RunStopServer"));
            var runStop = stopMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "FoxgloveManagerTeardownState.RunStopServer");
            var args = runStop.ArgumentList.Arguments;
            Assert.Equal(9, args.Count);
            Assert.Equal("ClearClientEvents", args[6].Expression.ToString());

            var resetLambda = Assert.IsType<ParenthesizedLambdaExpressionSyntax>(args[7].Expression);
            Assert.Empty(resetLambda.ParameterList.Parameters);
            Assert.Equal("_connectionState.ResetChannelIds(FirstAutoChannelId)", resetLambda.Body.ToString());

            var tailLambda = Assert.IsType<ParenthesizedLambdaExpressionSyntax>(args[8].Expression);
            Assert.Empty(tailLambda.ParameterList.Parameters);
            var tailBlock = Assert.IsType<BlockSyntax>(tailLambda.Body);
            var tailStmt = Assert.IsType<ExpressionStatementSyntax>(Assert.Single(tailBlock.Statements));
            var tailCall = Assert.IsType<InvocationExpressionSyntax>(tailStmt.Expression);
            Assert.Equal("RunComponentPublisherSessionStopTail", tailCall.Expression.ToString());
            Assert.Equal(2, tailCall.ArgumentList.Arguments.Count);
            Assert.Equal("restoreLivePublishers", tailCall.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("RestoreLivePublishers", tailCall.ArgumentList.Arguments[1].Expression.ToString());

            var flushCall = stopMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "FlushClientEventRetirementDrops"
                    && inv.SpanStart > runStop.SpanStart);
            Assert.NotNull(flushCall);
        }

        [Fact]
        public void EditorCachesAndSelectorOwnershipContracts()
        {
            var managerEditor = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var onEnable = GetMethod(managerEditor, "OnEnable");
            AssertInvokedMethod(onEnable, "CacheSerializedProperties");
            AssertInvokedMethod(onEnable, "InvalidateUrlCaches");

            var cache = GetMethod(managerEditor, "CacheSerializedProperties");
            foreach (var pair in new[]
            {
                ("_hostProperty", "\"_host\""),
                ("_portProperty", "\"_port\""),
                ("_sharedTokenProperty", "\"_sharedToken\""),
                ("_schemaEvidenceRootProperty", "\"_schemaEvidenceRoot\"")
            })
            {
                Assert.Contains(cache.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && a.Left.ToString() == pair.Item1
                         && a.Right is InvocationExpressionSyntax inv
                         && inv.Expression.ToString() == "serializedObject.FindProperty"
                         && inv.ArgumentList.Arguments.Single().ToString() == pair.Item2);
            }

            var findCached = GetMethod(managerEditor, "FindCachedProperty");
            AssertSwitchCaseReturns(findCached, "\"_host\"", "_hostProperty");
            AssertSwitchCaseReturns(findCached, "\"_remoteMcapFileServerSourceId\"", "_remoteMcapFileServerSourceIdProperty");
            Assert.Contains(findCached.DescendantNodes().OfType<SwitchSectionSyntax>(),
                sec => sec.Labels.Any(l => l is DefaultSwitchLabelSyntax)
                       && sec.Statements.OfType<ReturnStatementSyntax>().Any(r =>
                           r.Expression is InvocationExpressionSyntax inv
                           && inv.Expression.ToString() == "serializedObject.FindProperty"
                           && inv.ArgumentList.Arguments.Single().ToString() == "propertyName"));

            var compactStatus = GetMethod(managerEditor, "DrawCompactStatus");
            Assert.Contains(compactStatus.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "RefreshWebUrlCache")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "host", "port", "isSecure", "token" }));
            AssertIdentifierToken(compactStatus, "_cachedEndpoint");
            AssertIdentifierToken(compactStatus, "_cachedRedactedFoxgloveWebUrl");
            AssertIdentifierToken(compactStatus, "_cachedFoxgloveWebUrl");
            AssertNoInvokedMethod(compactStatus, "BuildWebSocketEndpoint");
            AssertNoInvokedMethod(compactStatus, "BuildHostedWebSocketUrl");

            var webUrlCache = GetMethod(managerEditor, "RefreshWebUrlCache");
            AssertInvokedMethod(webUrlCache, "BuildWebSocketEndpoint");
            AssertInvokedMethod(webUrlCache, "BuildHostedWebSocketUrl");
            AssertIdentifierToken(webUrlCache, "_cachedEndpointHost");
            AssertIdentifierToken(webUrlCache, "_cachedEndpointToken");

            var diagnostics = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var drawHealth = GetMethod(diagnostics, "DrawTransportHealth");
            AssertLocalInitializedByCall(compactStatus, "stats", "GetTransportStatsForRepaint");
            AssertLocalInitializedByCall(drawHealth, "stats", "GetTransportStatsForRepaint");
            AssertNoInvokedMethod(compactStatus, "GetTransportStatsSnapshot");
            AssertNoInvokedMethod(drawHealth, "GetTransportStatsSnapshot");

            var setupDrawer = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityManagerSetupDrawer.cs");
            var providerDrawer = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Editor/Native/TerunR2fuProviderDrawer.cs");
            var publishData = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            AssertIdentifierToken(setupDrawer, "ITerunManagerSetupDrawer");
            Assert.Equal(1, setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "TerunManagerSetupDrawerRegistry.Register"));
            var drawExt = GetMethod(publishData, "DrawTerunTransportProviderExtensions");
            Assert.Equal(1, drawExt.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "TerunManagerSetupDrawerRegistry.Capture"));
            Assert.Equal(1, drawExt.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "setupDrawer.Draw"));
            Assert.Equal(1, GetMethod(setupDrawer, "Draw").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector")));
            Assert.Equal(1, setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector")));
            AssertNoInvokedMethod(providerDrawer, "DrawActiveRuntimeSelector");
            Assert.DoesNotContain(setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Type.GetType");
            AssertNoInvokedMethod(setupDrawer, "GetMethod");

            var asmdefPath = Path.Combine(TestSources.RepoRoot, "Packages/ros2/dev.terun.ros2.native/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef".Replace('/', Path.DirectorySeparatorChar));
            var asmdef = JObject.Parse(File.ReadAllText(asmdefPath));
            Assert.Equal("Unity2Foxglove.Ros2ForUnity.Editor", (string)asmdef["name"]);
            Assert.Contains(asmdef["references"] ?? new JArray(), t => (string)t == "Unity.FoxgloveSDK.Editor");
            Assert.Empty(asmdef["defineConstraints"] ?? new JArray());

            var mcap = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var mcapSection = GetMethod(mcap, "DrawMcapSection");
            AssertInvokedMethodWithArg(mcapSection, "FindCachedProperty", "\"_recordingDirectory\"");
            AssertInvokedMethodWithArg(mcapSection, "FindCachedProperty", "\"_replayFilePath\"");
            AssertInvokedMethodWithArg(GetMethod(mcap, "DrawReplayAutoPlayControl"), "FindCachedProperty", "\"_replayAutoPlay\"");
            var directUrl = GetMethod(mcap, "BuildRemoteMcapDirectFileUrl");
            AssertInvokedMethod(directUrl, "RefreshRemoteMcapUrlCache");
            Assert.Contains(directUrl.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "_cachedRemoteDirectFileUrl");
            Assert.Contains(GetMethod(managerEditor, "RefreshRemoteMcapUrlCache").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "System.Uri.EscapeDataString"
                     && i.ArgumentList.Arguments.Single().ToString() == "sourceId");
            var schemaSection = GetMethod(mcap, "DrawSchemaEvidenceSection");
            foreach (var prop in new[] { "\"_identityModeSource\"", "\"_identityModeOverride\"", "\"_projectSettingsIdentityMode\"", "\"_schemaEvidenceRoot\"" })
                AssertInvokedMethodWithArg(schemaSection, "FindCachedProperty", prop);

            var pcEditor = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            var pcEnable = GetMethod(pcEditor, "OnEnable");
            foreach (var pair in new[]
            {
                ("_topic", "\"_topic\""),
                ("_publishRateSource", "\"_publishRateSource\""),
                ("_encodingOverride", "\"_encodingOverride\"")
            })
            {
                Assert.Contains(pcEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && a.Left.ToString() == pair.Item1
                         && a.Right is InvocationExpressionSyntax inv
                         && inv.Expression.ToString() == "serializedObject.FindProperty"
                         && inv.ArgumentList.Arguments.Single().ToString() == pair.Item2);
            }
            AssertNoIdentifierToken(pcEditor, "_ros2BridgeOutput");
            Assert.Contains(GetMethod(pcEditor, "OnInspectorGUI").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrawOutputModeSection")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "_outputMode", "_topic" }));
            Assert.Contains(GetMethod(pcEditor, "DrawGeneralSection").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrawProperty")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "_manager", "\"Manager\"" }));
            var drawProp = pcEditor.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "DrawProperty" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(drawProp.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "property != null");
            Assert.Contains(GetMethod(pcEditor, "DrawScriptField").DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "_script != null");
            var totalFindProp = pcEditor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "serializedObject.FindProperty");
            var onEnableFindProp = pcEnable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "serializedObject.FindProperty");
            Assert.Equal(onEnableFindProp, totalFindProp);


            // Restores Phase 163-26J-1 and 163-26J-2 token/secret disclosure checks.
            Assert.Contains(managerEditor.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "GUIContent"
                      && oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Count == 2
                      && oc.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax label
                      && label.IsKind(SyntaxKind.StringLiteralExpression)
                      && label.Token.ValueText == "Copy Web URL (with token)"
                      && oc.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax tip
                      && tip.IsKind(SyntaxKind.StringLiteralExpression)
                      && tip.Token.ValueText.Contains("shared token query parameter", StringComparison.Ordinal));
            var securityEditor = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Security.cs");
            Assert.Contains(securityEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "EditorGUILayout.HelpBox"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax msg
                     && msg.IsKind(SyntaxKind.StringLiteralExpression)
                     && msg.Token.ValueText.Contains("Certificate passwords and shared tokens entered here are serialized", StringComparison.Ordinal)
                     && msg.Token.ValueText.Contains("credentials that must not be committed", StringComparison.Ordinal)
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "MessageType.Warning");
        }

        [Fact]
        public void ManagerBoundaryEncodingAssetAndMcapReaderContractsHold()
        {
            var jpegPipe = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");
            Assert.True(jpegPipe.DescendantNodes().OfType<LockStatementSyntax>()
                .Count(l => l.Expression.ToString() == "_queueGate") >= 4);

            var clientEvts = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            Assert.Contains(
                clientEvts.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "evt.Encoding");

            var inputHub = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var onClientMsg = inputHub.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnClientMessage");
            var onClientParams = onClientMsg.ParameterList.Parameters;
            Assert.Contains(onClientParams, p => p.Type?.ToString() == "string" && p.Identifier.ValueText == "encoding");
            Assert.Contains(onClientParams, p => p.Type?.ToString() == "byte[]" && p.Identifier.ValueText == "payload");
            Assert.Contains(
                onClientMsg.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.Expression.ToString() == "encoding");

            var testLogGen = P45McParse("Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/Fixtures/PreExtractionMessagePack_Terun.g.cs.txt");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "/phase185/messagepack/full-duplex");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText.StartsWith("__BuildTerunMessagePack_", StringComparison.Ordinal));
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "TerunEncoding.MessagePack");

            var paramStore = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/FoxgloveParameterStore.cs");
            var getWireEnum = paramStore.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetWireParameters"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "IEnumerable<string>");
            Assert.Contains(
                getWireEnum.DescendantNodes().OfType<ForEachStatementSyntax>(),
                f => f.Identifier.ValueText == "name" && f.Expression.ToString() == "names");
            Assert.Empty(getWireEnum.DescendantNodes().OfType<LockStatementSyntax>());
            var getWireList = paramStore.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetWireParameters"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "IReadOnlyList<string>");
            Assert.Contains(
                getWireList.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_lock");

            var recDecoder = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapRecordDecoder.cs");
            Assert.Contains(
                recDecoder.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "ArraySegment<byte>"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 3
                    && o.ArgumentList.Arguments[0].Expression.ToString() == "content"
                    && o.ArgumentList.Arguments[1].Expression.ToString() == "off"
                    && o.ArgumentList.Arguments[2].Expression.ToString() == "(int)compSize");

            var streaming = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapStreamingReader.cs");
            Assert.Contains(
                streaming.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "byte[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_recordHeaderBuffer"));

            var indexed = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapIndexedReader.cs");
            Assert.Contains(
                indexed.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("VisitSequentialMessages", StringComparison.Ordinal));

            var dataLoader = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var getBackfill = dataLoader.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetBackfill");
            Assert.Contains(
                getBackfill.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("ReadLatestBefore", StringComparison.Ordinal));
            Assert.DoesNotContain(
                getBackfill.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "StartTimeNs" && a.Right.ToString() == "0");

            var assetReg = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            Assert.Contains(
                assetReg.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "FileSystemPathComparison");
            Assert.Contains(
                assetReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".StartsWith", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "rootPrefix"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "comparison");
            Assert.Contains(
                assetReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Equals"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "resolved"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "normalizedRoot"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "comparison");

            var mgrEditorTrees = P45McParseWithPartials("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var longFieldCalls = mgrEditorTrees.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(i => i.Expression.ToString() == "EditorGUILayout.LongField" && i.ArgumentList.Arguments.Count == 2)
                .ToList();
            Assert.Contains(longFieldCalls, i =>
                i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l && l.Token.ValueText == "Queued Frames"
                && i.ArgumentList.Arguments[1].Expression.ToString() == "stats.TotalQueuedFrames");
            Assert.Contains(longFieldCalls, i =>
                i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l && l.Token.ValueText == "Dropped Data Frames"
                && i.ArgumentList.Arguments[1].Expression.ToString() == "stats.TotalDroppedDataFrames");

            var mgrServerText = File.ReadAllText(P45McPath("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs"));
            var mgrServerCheck = P45McCheckEnableMessageEncodingCalls(mgrServerText);
            Assert.True(mgrServerCheck.MinCallsPerProfile > 0);
            Assert.Empty(mgrServerCheck.DisallowedCalls);
            Assert.NotEmpty(P45McCheckEnableMessageEncodingCalls(
                "#if UNITY_5_3_OR_NEWER\nclass C { void M() { _runtime.EnableMessageEncoding(\"custom\"); } }\n#endif").DisallowedCalls);
            Assert.NotEmpty(P45McCheckEnableMessageEncodingCalls(
                "#if UNITY_5_3_OR_NEWER && UNITY_STANDALONE_WIN && !UNITY_EDITOR\nclass C { void M() { _runtime.EnableMessageEncoding(\"custom\"); } }\n#endif").DisallowedCalls);

            var bridgeCodecs = P45McParse(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
            Assert.Contains(
                bridgeCodecs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "runtime.EnableMessageEncoding"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "MessageEncoding");

            var mgrProviders = P45McParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var demandProp = mgrProviders.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "HasOrdinaryTransportDemand");
            Assert.DoesNotContain(
                demandProp.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "IsRunning");

            var mgrMain = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            Assert.Contains(
                mgrMain.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_defaultPublisherEncoding"
                    && v.Initializer?.Value.ToString() == "GlobalEncoding.Protobuf"));

            var pubBase = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            Assert.Contains(
                pubBase.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "_manager != null"
                    && c.WhenTrue.ToString() == "_manager.DefaultPublisherEncoding"
                    && c.WhenFalse.ToString() == "GlobalEncoding.Json");
        }

        private static readonly string ClientDispatchRepoRoot = ClientDispatchFindRepoRoot();

        private static MethodDeclarationSyntax ClientDispatchFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool ClientDispatchHasInvocation(SyntaxNode scope, string target, params string[] expectedArgs)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == target
                && inv.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((e, i) => inv.ArgumentList.Arguments[i].ToString() == e).All(x => x));

        private static SyntaxNode ClientDispatchParse(string relativePath)
        {
            var full = Path.Combine(ClientDispatchRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string ClientDispatchFindRepoRoot()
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

        private static void AssertSwitchCaseReturns(SyntaxNode method, string caseLiteral, string expectedReturn)
            => Assert.Contains(method.DescendantNodes().OfType<SwitchSectionSyntax>(),
                sec => sec.Labels.OfType<CaseSwitchLabelSyntax>().Any(l => l.Value.ToString() == caseLiteral)
                       && sec.Statements.OfType<ReturnStatementSyntax>().Any(r => r.Expression?.ToString() == expectedReturn));

        private static void AssertLocalInitializedByCall(SyntaxNode method, string localName, string callName)
            => Assert.Contains(method.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == localName
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && IsInvokedMethodName(inv.Expression, callName));

        private static CompilationUnitSyntax ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing C# file: " + relativePath);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertInvokedMethodWithArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == argText));

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertNoIdentifierToken(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

        private static readonly string P45McRepoRoot = P45McFindRepoRoot();

        private static string P45McPath(string relativePath)
            => Path.Combine(P45McRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P45McParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P45McPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P45McParseWithPartials(string relativePath)
        {
            var full = P45McPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
                }
            }
            return list;
        }

        private static readonly string[][] P45McUnitySymbolProfiles =
        {
            Array.Empty<string>(),
            new[] { "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_OSX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_LINUX", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_OSX", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_LINUX", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
        };

        private static (int MinCallsPerProfile, List<string> DisallowedCalls) P45McCheckEnableMessageEncodingCalls(string source)
        {
            var seenProfiles = new HashSet<string>(StringComparer.Ordinal);
            var profiles = new List<string[]>();
            foreach (var preset in P45McUnitySymbolProfiles)
            {
                var key = string.Join("|", preset.OrderBy(s => s, StringComparer.Ordinal));
                if (seenProfiles.Add(key))
                    profiles.Add(preset);
            }

            foreach (var dynamicSet in P45McEnumeratePreprocessorSymbolCombinations(source))
            {
                var key = string.Join("|", dynamicSet.OrderBy(s => s, StringComparer.Ordinal));
                if (seenProfiles.Add(key))
                    profiles.Add(dynamicSet);
            }

            var minCalls = int.MaxValue;
            var disallowed = new List<string>();
            foreach (var symbols in profiles)
            {
                var parseOptions = symbols.Length == 0
                    ? CSharpParseOptions.Default
                    : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
                var treeRoot = CSharpSyntaxTree.ParseText(source, parseOptions).GetCompilationUnitRoot();
                var enableCalls = treeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(i => i.Expression.ToString().EndsWith("EnableMessageEncoding", StringComparison.Ordinal))
                    .ToList();
                if (enableCalls.Count < minCalls)
                    minCalls = enableCalls.Count;
                foreach (var call in enableCalls)
                {
                    if (call.ArgumentList.Arguments.Count != 1
                        || call.ArgumentList.Arguments[0].Expression.ToString() != "MsgPackEncoding")
                    {
                        disallowed.Add(call.ToString());
                    }
                }
            }

            return (profiles.Count == 0 ? 0 : minCalls, disallowed);
        }

        private static List<string[]> P45McEnumeratePreprocessorSymbolCombinations(string source)
        {
            const int maxExactSymbols = 8;
            const int maxComponentSymbols = 12;

            var initialRoot = CSharpSyntaxTree.ParseText(source).GetRoot();
            var blocks = new List<HashSet<string>>();
            HashSet<string> currentBlock = null;
            var depth = 0;

            static void CollectSymbols(ExpressionSyntax condition, HashSet<string> target)
            {
                if (condition == null)
                    return;
                foreach (var id in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                {
                    var name = id.Identifier.ValueText;
                    if (!string.Equals(name, "true", StringComparison.Ordinal)
                        && !string.Equals(name, "false", StringComparison.Ordinal))
                        target.Add(name);
                }
            }

            foreach (var trivia in initialRoot.DescendantTrivia(descendIntoTrivia: true))
            {
                var structure = trivia.GetStructure();
                if (structure is IfDirectiveTriviaSyntax ifDir)
                {
                    if (depth == 0)
                        currentBlock = new HashSet<string>(StringComparer.Ordinal);
                    depth++;
                    CollectSymbols(ifDir.Condition, currentBlock);
                }
                else if (structure is ElifDirectiveTriviaSyntax elifDir)
                {
                    currentBlock ??= new HashSet<string>(StringComparer.Ordinal);
                    CollectSymbols(elifDir.Condition, currentBlock);
                }
                else if (structure is EndIfDirectiveTriviaSyntax)
                {
                    if (depth > 0)
                        depth--;
                    if (depth == 0 && currentBlock != null)
                    {
                        if (currentBlock.Count > 0)
                            blocks.Add(currentBlock);
                        currentBlock = null;
                    }
                }
            }

            if (currentBlock != null && currentBlock.Count > 0)
                blocks.Add(currentBlock);

            var allSymbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var block in blocks)
                allSymbols.UnionWith(block);

            if (allSymbols.Count == 0)
                return new List<string[]> { Array.Empty<string>() };

            var components = new List<string[]>();
            if (allSymbols.Count <= maxExactSymbols)
            {
                components.Add(allSymbols.OrderBy(s => s, StringComparer.Ordinal).ToArray());
            }
            else
            {
                var merged = new List<HashSet<string>>();
                foreach (var block in blocks)
                {
                    var combined = new HashSet<string>(block, StringComparer.Ordinal);
                    for (var i = merged.Count - 1; i >= 0; i--)
                    {
                        if (merged[i].Overlaps(combined))
                        {
                            combined.UnionWith(merged[i]);
                            merged.RemoveAt(i);
                        }
                    }
                    merged.Add(combined);
                }

                foreach (var comp in merged)
                {
                    if (comp.Count > maxComponentSymbols)
                    {
                        throw new InvalidOperationException(
                            "Preprocessor directive block exceeds fail-closed symbol enumeration cap ("
                            + comp.Count + " > " + maxComponentSymbols + ").");
                    }
                    components.Add(comp.OrderBy(s => s, StringComparer.Ordinal).ToArray());
                }
            }

            var maxCombinations = components.Max(c => 1 << c.Length);
            var result = new List<string[]>(maxCombinations);
            var active = new List<string>();
            for (var index = 0; index < maxCombinations; index++)
            {
                active.Clear();
                foreach (var comp in components)
                {
                    var mask = index & ((1 << comp.Length) - 1);
                    for (var bit = 0; bit < comp.Length; bit++)
                    {
                        if ((mask & (1 << bit)) != 0)
                            active.Add(comp[bit]);
                    }
                }
                result.Add(active.Count == 0 ? Array.Empty<string>() : active.ToArray());
            }

            return result;
        }

        private static string P45McFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
