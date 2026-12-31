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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerInspectorContractsTests
    {
        /// <summary>
        /// Verifies Data Transport Inspector foldout neutrality and Terun transport provider
        /// direct serialization without WebSocket fallback or legacy serialized field aliases.
        /// </summary>
        [Fact]
        public void DataTransportInspectorDrawerAndSerializationContractsHold()
        {
            var managerEditorRoots = R2CrdParseWithPartials(CoreRoot_S07 + "/Editor/Manager/FoxgloveManagerEditor.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(
                managerEditorRoots, "_dataTransportNativeRuntimeExpanded");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(
                managerEditorRoots, "_dataTransportRos2BridgeExpanded");

            var providersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S07 + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            Assert.NotEmpty(providersRoots);
            foreach (var root in providersRoots)
            {
                var publishProps = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "ConfiguredTerunPublishTransportIds", StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(publishProps);
                foreach (var prop in publishProps)
                {
                    Assert.DoesNotContain(
                        prop.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                        ma => string.Equals(ma.Expression.ToString(), "FoxgloveWebSocketTransport", StringComparison.Ordinal)
                              && string.Equals(ma.Name.Identifier.ValueText, "Id", StringComparison.Ordinal));
                }

                var subscribeProps = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "ConfiguredTerunSubscribeTransportId", StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(subscribeProps);
                foreach (var prop in subscribeProps)
                {
                    Assert.DoesNotContain(
                        prop.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                        c => c.WhenTrue is MemberAccessExpressionSyntax ma
                             && string.Equals(ma.Expression.ToString(), "FoxgloveWebSocketTransport", StringComparison.Ordinal)
                             && string.Equals(ma.Name.Identifier.ValueText, "Id", StringComparison.Ordinal));
                }
            }

            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providersRoots, "FormerlySerializedAs");
            R2CrdAssertNoTokenOrLiteral(providersRoots, "FormerlySerializedAs", StringComparison.Ordinal);
            R2CrdAssertNoTokenOrLiteral(providersRoots, "_ros2Native", StringComparison.Ordinal);
            R2CrdAssertNoTokenOrLiteral(providersRoots, "_ros2Bridge", StringComparison.Ordinal);
        }

        [Fact]
        public void ubscribeDataAndPublishPanelContracts()
        {
            var inbound = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            var publishing = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunPublishing.cs");
            var migration = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            AssertFieldExists(inbound, "_defaultTerunEncoding");
            AssertFieldExists(inbound, "_defaultTerunSubscriptionEncoding");
            AssertFieldExists(publishing, "_defaultTerunPublishEncoding");
            Assert.Contains(migration.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.BaseList?.Types.Any(t => t.Type.ToString() == "ISerializationCallbackReceiver") == true);
            Assert.NotNull(GetMethod(migration, "OnAfterDeserialize"));

            var catalog = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionCatalog.cs");
            AssertHasStringLiteral(catalog, "/terun/subscription-contracts");
            AssertIdentifierToken(catalog, "IsTerunInboundAuthorized");
            AssertNoIdentifierToken(catalog, "_sharedToken");

            var server = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = GetMethod(server, "StartServer");
            AssertCallBeforeCall(startServer, "RegisterTerunSubscriptionCatalogService", "StartWithSessionSetup");
            var stopServer = server.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            var preTailAssign = stopServer.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "preTailFailure");
            var preTailCall = Assert.IsType<InvocationExpressionSyntax>(preTailAssign.Initializer?.Value);
            Assert.Equal("RunStopPreTailCleanup", preTailCall.Expression.ToString());
            var unregisterArg = Assert.Single(
                preTailCall.ArgumentList.Arguments,
                a => a.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "UnregisterTerunSubscriptionCatalogService");
            var firstFailureAssign = stopServer.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                    && a.Left.ToString() == "firstFailure"
                    && a.Right.ToString() == "preTailFailure");
            var runStopCall = stopServer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "FoxgloveManagerTeardownState.RunStopServer");
            Assert.True(preTailAssign.Identifier.Span.End < unregisterArg.SpanStart);
            Assert.True(preTailAssign.Span.Contains(unregisterArg.Span));
            Assert.True(unregisterArg.Span.End < firstFailureAssign.SpanStart);
            Assert.True(firstFailureAssign.Span.End < runStopCall.SpanStart);

            var mainEditor = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorAll = ParseCSharpDirectory("Packages/backends/dev.terun.foxglove/Editor/Manager", "FoxgloveManagerEditor*.cs");
            var subscribe = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.SubscribeData.cs");
            var publish = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var transportId = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Transport/TerunTransportId.cs");
            var r2fuDrawer = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Editor/Native/TerunR2fuProviderDrawer.cs");
            var bridgeDrawer = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2BridgeProviderDrawer.cs");
            var services = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.TerunServices.cs");

            var secData = FindDrawSectionCall(mainEditor, "Data Transport");
            var secMcap = FindDrawSectionCall(mainEditor, "MCAP Record & Replay");
            var secFox = FindDrawSectionCall(mainEditor, "TerunServices");
            Assert.True(secData.Span.End < secMcap.SpanStart && secMcap.Span.End < secFox.SpanStart);
            Assert.NotNull(GetMethod(editorAll, "DrawDataTransportSubsection"));
            AssertHasStringLiteral(editorAll, "Publish Data");
            AssertHasStringLiteral(editorAll, "Subscribe Data");
            AssertInvokedMethodWithArg(subscribe, "FindCachedProperty", "\"_terunSubscribeTransportId\"");
            Assert.Contains(subscribe.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrawSubscribeTransportSelection")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "source", "\"Source\"" }));
            AssertMemberAccess(subscribe, "FoxgloveWebSocketTransport.Id");
            AssertIdentifierToken(subscribe, "ActiveTerunSubscriptionSessionPolicy");
            AssertIdentifierToken(subscribe, "SubscriptionsEnabled");
            var defRate = subscribe.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Default Subscribe Rate Hz");
            var maxRate = subscribe.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Maximum Subscribe Rate Hz (per Topic)");
            Assert.True(defRate.Span.End < maxRate.SpanStart);
            var defRateField = Assert.Single(inbound.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_terunDefaultSubscribeRateHz"));
            Assert.Equal("10", defRateField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var maxRateField = Assert.Single(inbound.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_terunInboundMaxMessagesPerSecondPerTopic"));
            Assert.Equal("60", maxRateField.Declaration.Variables.Single().Initializer?.Value.ToString());

            AssertInvokedMethodWithArg(publish, "FindCachedProperty", "\"_terunPublishTransportIds\"");
            AssertHasStringLiteral(publish, "Publish Destinations");
            AssertMemberAccess(publish, "FoxgloveWebSocketTransport.Id");
            AssertHasStringLiteral(publish, "Allow Component Publisher Override");
            Assert.Contains(transportId.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Id" && v.Initializer?.Value.ToString() == "\"foxglove.websocket\""));

            AssertMemberAccess(r2fuDrawer, "TerunRos2TransportProvider.IdValue");
            AssertHasStringLiteral(r2fuDrawer, "ROS 2 Native (R2FU)");
            AssertMemberAccess(r2fuDrawer, "TerunTransportCapabilities.Publish");
            AssertMemberAccess(r2fuDrawer, "TerunTransportCapabilities.Subscribe");
            AssertMemberAccess(bridgeDrawer, "Ros2BridgeTransportProvider.ProviderId");
            AssertHasStringLiteral(bridgeDrawer, "ROS 2 Bridge");
            AssertMemberAccess(bridgeDrawer, "TerunTransportCapabilities.Publish");
            AssertMemberAccess(bridgeDrawer, "TerunTransportCapabilities.Subscribe");

            AssertHasStringLiteral(services, "Terun Runtime Topics");
            Assert.NotNull(GetMethod(services, "DrawTerunTopicSummaryHeader"));
            Assert.NotNull(GetMethod(services, "DrawTerunTopicSummaryRow"));
            AssertHasStringLiteral(services, "Publish Topics");
            AssertHasStringLiteral(services, "Subscribe Topics");
            AssertHasStringLiteralContaining(services, "Wire schema: ");
            AssertHasStringLiteralContaining(services, "Logical schema: ");
            AssertFieldExists(services, "_topicSchemaStyle");
            AssertAssignment(GetMethod(services, "GetTopicSchemaStyle"), "wordWrap", "true");
            Assert.NotNull(GetMethod(services, "GetTopicSchemaStyle"));
            Assert.NotNull(GetMethod(services, "GetTopicSummaryColumns"));
            Assert.NotNull(GetMethod(services, "GetTopicSchemaLayoutWidth"));
            AssertInvokedMethod(services, "GetControlRect", receiver: "EditorGUILayout");
            Assert.Contains(services.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GUI.Button"
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "copy", "\"Copy\"" }));
            Assert.Contains(services.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "!summary.Available");

            var pkgJsonPath = Path.Combine(TestSources.RepoRoot, "Tools/foxglove-extensions/terun-publish-panel/package.json".Replace('/', Path.DirectorySeparatorChar));
            var pkgJson = JObject.Parse(File.ReadAllText(pkgJsonPath));
            Assert.Equal("terun-publish-panel", (string)pkgJson["name"]);

            AssertTsCodeContainsAll(
                "Tools/foxglove-extensions/terun-publish-panel/src/index.ts",
                "context.callService(CATALOG_SERVICE,",
                "contract.encoding === \"json\"",
                "renderFieldForm",
                "readFieldMessage",
                "await directClient.publish",
                "encodeMessagePackMessage(contract.fields, message)",
                "if (inFlight)",
                "Skipped repeat tick",
                "Fire-and-forget",
                "JsonTopicAdvertisementTracker",
                "ensureJsonAdvertisement",
                "releaseJsonAdvertisement");
            AssertTsCodeContainsAll(
                "Tools/foxglove-extensions/terun-publish-panel/src/protocol.ts",
                "DirectTerunEncoding",
                "encoding !== \"protobuf\" && encoding !== \"msgpack\"",
                "MESSAGE_DATA_OPCODE = 1");
            AssertTsCodeContainsAll(
                "Tools/foxglove-extensions/terun-publish-panel/src/protobuf.ts",
                "export function encodeProtobufMessage(");
            AssertTsCodeContainsAll(
                "Tools/foxglove-extensions/terun-publish-panel/src/msgpack.ts",
                "export function encodeMessagePackMessage(");

            var manualPb = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase175ProtobufManualAcceptance.cs");
            AssertIdentifierToken(manualPb, "receivedTargetMessageCount");
            AssertIdentifierToken(manualPb, "observedTargetRateHz");
            AssertIdentifierToken(manualPb, "OnClientMessageWithEncoding");
            var manualJson = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase175JsonManualAcceptance.cs");
            AssertIdentifierToken(manualJson, "receivedJsonMessageCount");
            AssertIdentifierToken(manualJson, "observedJsonRateHz");
            AssertIdentifierToken(manualJson, "LegacyJsonTopic");
            AssertIdentifierToken(manualJson, "OnClientMessageWithEncoding");

            AssertPythonRegressionPinnedAndRegistered(ProbeTestPath, ProbeTestModule, ProbeTestSha256);
        }

        /// <summary>
        /// Verifies top-level Inspector sections, Publish Data headings, transport mode,
        /// WSS auto-expand, MCAP workflow order, playback guards, preflight boundary, and layout helper.
        /// </summary>
        [Fact]
        public void ManagerInspectorWorkflowsAndPlaybackBoundsHold()
        {
            var editorRoot = ParseTree(CoreRoot_S19 + "/Editor/Manager/FoxgloveManagerEditor.cs");
            var onGui = FindMethod(editorRoot, "OnInspectorGUI");
            var drawSectionTitles = onGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "DrawSection" && inv.ArgumentList.Arguments.Count == 4)
                .Select(inv => (Node: inv, Title: StringLiteralValue(inv.ArgumentList.Arguments[0].Expression)))
                .ToList();
            var expectedOrder = new[]
            {
                "Connection & Security",
                "Data Transport",
                "MCAP Record & Replay",
                "TerunServices",
                "Diagnostics",
            };
            Assert.Equal(expectedOrder, drawSectionTitles.Select(item => item.Title).ToArray());

            var forbiddenSections = new[]
            {
                "Publish Data", "Subscribe Data", "Server", "Publisher Encoding", "ROS2 Bridge",
                "Coordinate System", "Assets", "Playback Control", "MCAP Recording", "MCAP Replay",
                "Security", "Transport Health",
            };
            foreach (var forbidden in forbiddenSections)
                Assert.DoesNotContain(drawSectionTitles, item => item.Title == forbidden);

            var allSubheaders = editorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "Subheader" && inv.ArgumentList.Arguments.Count == 1)
                .Select(inv => StringLiteralValue(inv.ArgumentList.Arguments[0].Expression))
                .ToList();
            foreach (var forbidden in new[] { "Coordinates", "Recording", "Replay", "Replay Preflight" })
                Assert.DoesNotContain(forbidden, allSubheaders);

            var publishDataRoot = ParseTree(CoreRoot_S19 + "/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var drawPublishData = FindMethod(publishDataRoot, "DrawPublishDataSection");
            var publishSubheaders = drawPublishData.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString().EndsWith("Subheader", StringComparison.Ordinal))
                .Select(inv => (Pos: inv.SpanStart, Title: StringLiteralValue(inv.ArgumentList.Arguments[0].Expression)))
                .ToList();
            Assert.Contains(publishSubheaders, item => item.Title == "Publish Destinations");
            Assert.Contains(publishSubheaders, item => item.Title == "Component Publishers");
            Assert.DoesNotContain(publishSubheaders, item => item.Title == "Rate" || item.Title == "Encoding");
            Assert.Contains(drawPublishData.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawFloatProperty"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == "_defaultPublishRateHz"
                    && StringLiteralValue(inv.ArgumentList.Arguments[1].Expression) == "Default Publish Rate Hz");
            Assert.Contains(drawPublishData.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawGlobalEncodingProperty"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == "_defaultPublisherEncoding"
                    && StringLiteralValue(inv.ArgumentList.Arguments[1].Expression) == "WebSocket Encoding");

            var connSec = FindMethod(editorRoot, "DrawConnectionSecuritySection");
            var transportUsing = connSec.DescendantNodes().OfType<UsingStatementSyntax>()
                .FirstOrDefault(u => u.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "DrawTransportModeProperty"));
            Assert.NotNull(transportUsing);
            var scopeCreation = transportUsing.Expression as ObjectCreationExpressionSyntax;
            Assert.NotNull(scopeCreation);
            Assert.Equal("EditorGUI.DisabledScope", scopeCreation.Type.ToString());
            Assert.Equal("!GetBool(\"_foxgloveOutputEnabled\")", scopeCreation.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Contains(connSec.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawProperty"
                    && inv.ArgumentList.Arguments.Count == 1
                    && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == "_allowedBrowserOrigins");
            Assert.Contains(connSec.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawSecureWebSocketSection"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "isSecure");

            var labelsField = FindFieldDeclarator(editorRoot, "TransportModeLabels");
            var labelStrings = labelsField.Initializer.Value.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
            Assert.Equal(new[] { "Web Socket", "Secure Web Socket" }, labelStrings);
            var transportDrawer = FindMethod(editorRoot, "DrawTransportModeProperty");
            Assert.Contains(transportDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUILayout.Popup"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "TransportModeLabels");
            Assert.DoesNotContain("None", CollectStringLiterals(transportDrawer));

            var ensureSecure = FindMethod(editorRoot, "EnsureSecureSettingsVisible");
            Assert.Contains(ensureSecure.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                assign => assign.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && assign.Left.ToString() == "_connectionSecurityExpanded"
                    && assign.Right.ToString() == "true");
            Assert.Contains(onGui.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EnsureSecureSettingsVisible"
                    && inv.ArgumentList.Arguments.Count == 0);

            var mcapRoot = ParseTree(CoreRoot_S19 + "/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var drawMcap = FindMethod(mcapRoot, "DrawMcapSection");
            var mcapCalls = drawMcap.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
            var playbackPos = mcapCalls.First(i => IsDrawProperty(i, "_enablePlaybackControl")).SpanStart;
            var recordingPos = mcapCalls.First(i => IsDrawProperty(i, "_enableRecording")).SpanStart;
            var replayPos = mcapCalls.First(i => IsDrawProperty(i, "_enableReplay")).SpanStart;
            var autoPlayPos = mcapCalls.First(i => i.Expression.ToString() == "DrawReplayAutoPlayControl").SpanStart;
            var disablePubsPos = mcapCalls.First(i => IsDrawProperty(i, "_disableLivePublishers")).SpanStart;
            var replayPathBrowse = mcapCalls.First(i => i.Expression.ToString() == "DrawStackedPathBrowse"
                && i.ArgumentList.Arguments.Count >= 1
                && i.ArgumentList.Arguments[0].Expression.ToString() == "replayPath");
            var preflightCall = mcapCalls.First(i => i.Expression.ToString() == "_mcapReplayPreflight.Draw"
                && i.ArgumentList.Arguments.Count == 3
                && i.ArgumentList.Arguments[0].Expression.ToString() == "serializedObject"
                && i.ArgumentList.Arguments[1].Expression.ToString() == "target"
                && i.ArgumentList.Arguments[2].Expression.ToString() == "replayPath");
            Assert.True(playbackPos < recordingPos && recordingPos < replayPos);
            Assert.True(replayPos < autoPlayPos && autoPlayPos < disablePubsPos
                && disablePubsPos < replayPathBrowse.SpanStart && replayPathBrowse.SpanStart < preflightCall.SpanStart);

            var managerRoot = ParseTree(CoreRoot_S19 + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var durationField = managerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .First(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_playbackDurationSeconds"));
            Assert.Contains(durationField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("float", durationField.Declaration.Type.ToString());
            var durationAttrs = durationField.AttributeLists.SelectMany(l => l.Attributes).ToList();
            Assert.Contains(durationAttrs, a => a.Name.ToString() == "SerializeField");
            Assert.Contains(durationAttrs, a => a.Name.ToString() == "Min"
                && a.ArgumentList != null
                && a.ArgumentList.Arguments.Count == 1
                && a.ArgumentList.Arguments[0].Expression.ToString() == "0f");

            var setupRoot = ParseTree(CoreRoot_S19 + "/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var setupPlayback = FindMethod(setupRoot, "SetupPlaybackControl");
            var ifs = setupPlayback.DescendantNodes().OfType<IfStatementSyntax>().ToList();
            var positiveGuard = ifs.FirstOrDefault(s =>
                s.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>()
                    .Any(b => b.IsKind(SyntaxKind.LessThanOrEqualExpression)
                        && b.Left.ToString() == "_playbackDurationSeconds"
                        && b.Right.ToString() == "0f")
                && s.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.ToString() == "float.IsNaN(_playbackDurationSeconds)")
                && s.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.ToString() == "float.IsInfinity(_playbackDurationSeconds)")
                && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            Assert.NotNull(positiveGuard);
            Assert.Contains(CollectStringLiterals(positiveGuard),
                lit => lit.Contains("Playback control disabled because Playback Duration Seconds must be positive", StringComparison.Ordinal));
            var overflowGuard = ifs.FirstOrDefault(s =>
                s.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>()
                    .Any(b => b.IsKind(SyntaxKind.GreaterThanExpression)
                        && b.Left.ToString() == "durationNsDouble"
                        && b.Right.ToString() == "ulong.MaxValue - startNs")
                && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            Assert.NotNull(overflowGuard);
            Assert.Contains(CollectStringLiterals(overflowGuard),
                lit => lit.Contains("Playback control disabled because the computed playback window is too large", StringComparison.Ordinal));

            var preflightRoot = ParseTree(CoreRoot_S19 + "/Editor/Manager/McapReplayPreflightDrawer.cs");
            var preflightClass = preflightRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "McapReplayPreflightDrawer");
            Assert.Contains(preflightClass.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(preflightClass.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));

            var layoutRoot = ParseTree(CoreRoot_S19 + "/Editor/Manager/FoxgloveManagerInspectorLayout.cs");
            var layoutClass = layoutRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveManagerInspectorLayout");
            Assert.Contains(layoutClass.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));

            var editorDir = Path.Combine(RepoRoot, CoreRoot_S19.Replace('/', Path.DirectorySeparatorChar), "Editor", "Manager");
            var editorFiles = Directory.GetFiles(editorDir, "FoxgloveManagerEditor*.cs")
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(editorFiles);
            var editorFieldLiterals = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in editorFiles)
            {
                var relPath = Path.GetRelativePath(RepoRoot, file).Replace('\\', '/');
                editorFieldLiterals.UnionWith(CollectStringLiterals(ParseTree(relPath)));
            }
            var requiredInspectorFields = new[]
            {
                "_serverName", "_transportMode", "_host", "_port", "_startOnEnable", "_runInBackground",
                "_defaultTerunPublishEncoding", "_defaultTerunSubscriptionEncoding", "_defaultPublisherEncoding",
                "_allowPublisherOverride", "_outputCoordinateMode", "_inputCoordinateMode", "_assetRoots",
                "_enablePlaybackControl", "_playbackStartOffsetSeconds", "_playbackDurationSeconds",
                "_enableRecording", "_recordingPrefix", "_recordingDirectory", "_recordingChunkSizeKB",
                "_recordingCompression", "_enableReplay", "_replayFilePath", "_replayAutoPlay",
                "_disableLivePublishers", "_allowHostedFoxgloveWeb", "_allowedBrowserOrigins",
                "_certificatePfxPath", "_certificatePassword", "_rootCaDistributorEnabled",
                "_rootCaDistributorHost", "_rootCaDistributorPort", "_rootCaFilePath", "_sharedToken",
            };
            foreach (var field in requiredInspectorFields)
                Assert.Contains(field, editorFieldLiterals);
            Assert.Contains(layoutClass.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var layoutMethods = layoutClass.Members.OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("WorkflowSection", layoutMethods);
            Assert.Contains("Subheader", layoutMethods);
        }

        /// <summary>
        /// Verifies Phase54/56 Chinese docs contracts and Phase70 Manager Inspector workflow AST and docs contracts.
        /// </summary>
        [Fact]
        public void o70DocsAndManagerInspectorWorkflowContractsHold()
        {
            var zhArch = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/10_架构说明.md");
            var zhArchLines = B3R2AllDocLines(zhArch);
            Assert.DoesNotContain(zhArchLines, l => l.IndexOf("Push broadcast deferred to Phase 7", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(zhArchLines, l => l.IndexOf("No `time` capability declared", StringComparison.Ordinal) >= 0);
            B3R2AssertContainsLine(zhArchLines, "parametersSubscribe", StringComparison.Ordinal);
            B3R2AssertContainsLine(zhArchLines, "connectionGraph", StringComparison.Ordinal);
            B3R2AssertContainsLine(zhArchLines, "clientPublish", StringComparison.Ordinal);

            var zhTerun = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/07_Terun自动发布.md");
            var zhTerunLines = B3R2AllDocLines(zhTerun);
            Assert.DoesNotContain(zhTerunLines, l => l.IndexOf("RateHz =", StringComparison.Ordinal) >= 0);
            B3R2AssertContainsLine(zhTerunLines, "省略 `Hz`", StringComparison.Ordinal);
            B3R2AssertContainsLine(zhTerunLines, "Default Subscribe Rate Hz", StringComparison.Ordinal);
            foreach (var token in new[] { "Policy", "Trigger", "Tolerance", "OnlyIf", "TERUN005" })
                B3R2AssertContainsLine(zhTerunLines, token, StringComparison.Ordinal);

            var editorRoots = B3R2ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs",
                B3R2ManagerEditorSiblings);
            var forbiddenSections = new HashSet<string>(StringComparer.Ordinal)
            {
                "Publish Data",
                "Subscribe Data",
                "Server",
                "Publisher Encoding",
                "ROS2 Bridge",
                "Coordinate System",
                "Assets",
                "Playback Control",
                "MCAP Recording",
                "MCAP Replay",
                "Security",
                "Transport Health",
            };
            var forbiddenSubheaders = new HashSet<string>(StringComparer.Ordinal)
            {
                "Coordinates",
                "Recording",
                "Replay",
                "Replay Preflight",
            };
            RoslynNegativeContractAssert.AssertNoInvocation(editorRoots, "DrawSection",
                call => call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && forbiddenSections.Contains(lit.Token.ValueText));
            RoslynNegativeContractAssert.AssertNoInvocation(editorRoots, "Subheader",
                call => call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && forbiddenSubheaders.Contains(lit.Token.ValueText));

            var publishDataRoots = B3R2ParseSingleAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var drawPublishMethods = publishDataRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "DrawPublishDataSection", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(drawPublishMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(drawPublishMethods, "Subheader",
                call => call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && (string.Equals(lit.Token.ValueText, "Rate", StringComparison.Ordinal)
                            || string.Equals(lit.Token.ValueText, "Encoding", StringComparison.Ordinal)));

            var mainEditorRoots = B3R2ParseSingleAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var connSecMethods = mainEditorRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "DrawConnectionSecuritySection", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(connSecMethods);
            foreach (var method in connSecMethods)
            {
                var disabledTransportMode = method.DescendantNodes()
                    .OfType<UsingStatementSyntax>()
                    .Where(u => u.Expression is ObjectCreationExpressionSyntax creation
                                && creation.Type.ToString().EndsWith("DisabledScope", StringComparison.Ordinal)
                                && creation.ArgumentList != null
                                && creation.ArgumentList.Arguments.Count == 1
                                && creation.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.TrueLiteralExpression)
                                && u.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                                    inv.Expression.ToString().EndsWith("DrawProperty", StringComparison.Ordinal)
                                    && inv.ArgumentList.Arguments.Any(a =>
                                        a.Expression is LiteralExpressionSyntax lit
                                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                        && string.Equals(lit.Token.ValueText, "_transportMode", StringComparison.Ordinal))))
                    .ToArray();
                Assert.Empty(disabledTransportMode);
            }

            var transportDrawerMethods = mainEditorRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "DrawTransportModeProperty", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(transportDrawerMethods);
            foreach (var method in transportDrawerMethods)
            {
                var noneLiterals = method.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                && string.Equals(l.Token.ValueText, "None", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(noneLiterals);
            }

            var inspectorDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/12_Inspector_Reference.md");
            B3R2AssertContainsLine(B3R2AllDocLines(inspectorDoc),
                "Zero, negative, non-finite, or overflowing values disable playback control with a warning.",
                StringComparison.Ordinal);

            var mcapEditorRoots = B3R2ParseSingleAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            foreach (var root in mcapEditorRoots)
            {
                var forbiddenPreflightMethods = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "AnalyzeReplayMcap", StringComparison.Ordinal)
                                || string.Equals(m.Identifier.ValueText, "FindLatestReadableRecording", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(forbiddenPreflightMethods);
            }
        }

        private const string CoreRoot_S07 = "Packages/backends/dev.terun.foxglove";

        private static IReadOnlyList<CompilationUnitSyntax> R2CrdParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void R2CrdAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private const string ProbeTestPath = "Scripts/smoke/ros2/regression_checks/test_pointcloud_qos_and_publish_panel_contracts.py";

        private const string ProbeTestModule = "Scripts.smoke.ros2.regression_checks.test_pointcloud_qos_and_publish_panel_contracts";

        private const string ProbeTestSha256 = "58e82618917b41cc3fc43c7503f6e1f0e9f5dff21f017f8cf257d2a92c2d8908";

        private static void AssertTsCodeContainsAll(string relativePath, params string[] requiredSnippets)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath);
            var stripped = new StringBuilder(text.Length);
            var inLineComment = false;
            var inBlockComment = false;
            var inString = '\0';
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                var next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (inLineComment)
                {
                    if (ch == '\n') { inLineComment = false; stripped.Append(ch); }
                    continue;
                }
                if (inBlockComment)
                {
                    if (ch == '*' && next == '/') { inBlockComment = false; i++; }
                    continue;
                }
                if (inString != '\0')
                {
                    stripped.Append(ch);
                    if (ch == '\\' && i + 1 < text.Length) { stripped.Append(text[++i]); continue; }
                    if (ch == inString) inString = '\0';
                    continue;
                }
                if (ch == '/' && next == '/') { inLineComment = true; i++; continue; }
                if (ch == '/' && next == '*') { inBlockComment = true; i++; continue; }
                if (ch is '"' or '\'' or '`') inString = ch;
                stripped.Append(ch);
            }
            var code = stripped.ToString();
            foreach (var snippet in requiredSnippets)
                Assert.Contains(snippet, code, StringComparison.Ordinal);
        }

        private static InvocationExpressionSyntax FindDrawSectionCall(SyntaxNode root, string title)
            => Assert.Single(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrawSection")
                     && i.ArgumentList.Arguments.Count >= 1
                     && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.StringLiteralExpression)
                     && lit.Token.ValueText == title);

        private static CompilationUnitSyntax ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing C# file: " + relativePath);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetCompilationUnitRoot();
        }

        private static CompilationUnitSyntax ParseCSharpDirectory(string relativeDir, string searchPattern)
        {
            var fullDir = Path.Combine(TestSources.RepoRoot, relativeDir.Replace('/', Path.DirectorySeparatorChar));
            var roots = Directory.GetFiles(fullDir, searchPattern)
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p)).GetCompilationUnitRoot())
                .ToArray();
            var usings = SyntaxFactory.List(roots.SelectMany(r => r.Usings));
            var members = SyntaxFactory.List(roots.SelectMany(r => r.Members));
            return SyntaxFactory.CompilationUnit(SyntaxFactory.List<ExternAliasDirectiveSyntax>(), usings, SyntaxFactory.List<AttributeListSyntax>(), members);
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n') continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var inPortable = false;
            var found = false;
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (") { inPortable = true; continue; }
                if (!inPortable) continue;
                if (trimmed == "),") break;
                if (trimmed == "\"" + moduleName + "\",") found = true;
            }
            Assert.True(found, $"Module {moduleName} must be registered in portable-regression-tooling lane.");
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertAssignment(SyntaxNode root, string left, string right)
            => Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == left && a.Right.ToString() == right);

        private static void AssertCallBeforeCall(SyntaxNode root, string firstMethod, string secondMethod)
        {
            var first = root.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => IsInvokedMethodName(i.Expression, firstMethod));
            var second = root.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => IsInvokedMethodName(i.Expression, secondMethod));
            Assert.True(first.Span.End < second.SpanStart, $"{firstMethod} must precede {secondMethod}");
        }

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertInvokedMethodWithArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == argText));

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertNoIdentifierToken(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteral(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == expected);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

        private const string CoreRoot_S19 = "Packages/backends/dev.terun.foxglove";

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static SyntaxNode ParseTree(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath, Encoding.UTF8);
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(
                "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
            return CSharpSyntaxTree.ParseText(text, options).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static bool IsDrawProperty(InvocationExpressionSyntax inv, string propName)
            => inv.Expression.ToString() == "DrawProperty"
                && inv.ArgumentList.Arguments.Count >= 1
                && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == propName;

        private static string StringLiteralValue(ExpressionSyntax expr)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : string.Empty;

        private static HashSet<string> CollectStringLiterals(SyntaxNode scope)
            => scope.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static readonly string[] B3R2ManagerEditorSiblings =
        {
            "FoxgloveManagerEditor.DataTransport.cs",
            "FoxgloveManagerEditor.Diagnostics.cs",
            "FoxgloveManagerEditor.TerunServices.cs",
            "FoxgloveManagerEditor.Helpers.cs",
            "FoxgloveManagerEditor.Mcap.cs",
            "FoxgloveManagerEditor.PublishData.cs",
            "FoxgloveManagerEditor.Security.cs",
            "FoxgloveManagerEditor.SubscribeData.cs",
        };

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseSingleAcrossProfiles(string relativePath)
        {
            return RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativePath);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSet(
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames = null)
        {
            return B3R2ParseRequiredSourceSetFromRoot(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                primaryRelativePath,
                expectedSiblingFileNames);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSetFromRoot(
            string rootDir,
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames)
        {
            var primaryFull = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(primaryFull))
                throw new FileNotFoundException("Expected source file was not found: " + primaryRelativePath, primaryFull);

            var dir = Path.GetDirectoryName(primaryFull)
                      ?? throw new DirectoryNotFoundException("Missing directory for: " + primaryRelativePath);
            var primaryName = Path.GetFileName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            var expectedNames = new HashSet<string>(StringComparer.Ordinal) { primaryName };
            if (expectedSiblingFileNames != null)
            {
                foreach (var sibling in expectedSiblingFileNames)
                    expectedNames.Add(sibling);
            }

            var missingExpected = expectedNames
                .Where(n => !File.Exists(Path.Combine(dir, n)))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var actualStemSiblings = Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .Append(primaryName)
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedStemSiblings = actualStemSiblings
                .Except(expectedNames)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            if (missingExpected.Length > 0 || unexpectedStemSiblings.Length > 0)
            {
                throw new InvalidDataException(
                    "Partial source set mismatch for " + primaryRelativePath
                    + ". Missing: " + string.Join(", ", missingExpected)
                    + "; unexpected: " + string.Join(", ", unexpectedStemSiblings));
            }

            var roots = new List<CompilationUnitSyntax>();
            var primaryRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, primaryRelativePath);
            roots.AddRange(primaryRoots);

            var primaryPartialTypes = primaryRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                .Select(t => B3R2GetQualifiedTypeKey(t))
                .ToHashSet(StringComparer.Ordinal);

            var dirRel = Path.GetRelativePath(rootDir, dir).Replace('\\', '/');
            foreach (var siblingName in expectedNames.Where(n => !string.Equals(n, primaryName, StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var siblingRel = string.IsNullOrEmpty(dirRel) || dirRel == "."
                    ? siblingName
                    : dirRel + "/" + siblingName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, siblingRel));
            }

            if (primaryPartialTypes.Count > 0)
            {
                foreach (var otherFile in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(otherFile);
                    if (expectedNames.Contains(fileName))
                        continue;

                    var otherRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(File.ReadAllText(otherFile), fileName);
                    var unexpectedPartial = otherRoots
                        .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                        .FirstOrDefault(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
                                             && primaryPartialTypes.Contains(B3R2GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R2GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R2GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
        {
            var typeParts = typeDecl.AncestorsAndSelf()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(t => t.Identifier.ValueText + (t.Arity > 0 ? "`" + t.Arity : string.Empty));
            var nsParts = typeDecl.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(ns => ns.Name.ToString());
            var nsPrefix = string.Join(".", nsParts);
            var typeChain = string.Join("+", typeParts);
            return string.IsNullOrEmpty(nsPrefix) ? typeChain : nsPrefix + "." + typeChain;
        }

        private static IReadOnlyList<string> B3R2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B3R2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }
    }
}
