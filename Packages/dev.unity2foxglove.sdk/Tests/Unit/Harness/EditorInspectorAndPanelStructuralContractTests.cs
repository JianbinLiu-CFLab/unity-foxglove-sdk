// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, XML, and TypeScript structural contracts for Phase 164-25, Phase 85, and Phase 176 editor inspector and panel boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class EditorInspectorAndPanelStructuralContractTests
    {
        private const string ProbeTestPath = "Scripts/smoke/ros2/regression_checks/test_pointcloud_qos_and_publish_panel_contracts.py";
        private const string ProbeTestModule = "Scripts.smoke.ros2.regression_checks.test_pointcloud_qos_and_publish_panel_contracts";
        private const string ProbeTestSha256 = "8e83a414eff2a204e80fa33756f608df1abbbf129281756284d2949ba0c27561";

        [Fact]
        public void Phase164_25EditorCachesAndSelectorOwnershipContracts()
        {
            var managerEditor = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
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

            var diagnostics = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var drawHealth = GetMethod(diagnostics, "DrawTransportHealth");
            AssertLocalInitializedByCall(compactStatus, "stats", "GetTransportStatsForRepaint");
            AssertLocalInitializedByCall(drawHealth, "stats", "GetTransportStatsForRepaint");
            AssertNoInvokedMethod(compactStatus, "GetTransportStatsSnapshot");
            AssertNoInvokedMethod(drawHealth, "GetTransportStatsSnapshot");

            var setupDrawer = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs");
            var providerDrawer = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs");
            var publishData = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            AssertIdentifierToken(setupDrawer, "IFoxRunManagerSetupDrawer");
            Assert.Equal(1, setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "FoxRunManagerSetupDrawerRegistry.Register"));
            var drawExt = GetMethod(publishData, "DrawFoxRunTransportProviderExtensions");
            Assert.Equal(1, drawExt.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "FoxRunManagerSetupDrawerRegistry.Capture"));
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

            var asmdefPath = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.ros2forunity/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef".Replace('/', Path.DirectorySeparatorChar));
            var asmdef = JObject.Parse(File.ReadAllText(asmdefPath));
            Assert.Equal("Unity2Foxglove.Ros2ForUnity.Editor", (string)asmdef["name"]);
            Assert.Contains(asmdef["references"] ?? new JArray(), t => (string)t == "Unity.FoxgloveSDK.Editor");
            Assert.Empty(asmdef["defineConstraints"] ?? new JArray());

            var mcap = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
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

            var pcEditor = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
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

            AssertRegistryHasFlag("--phase164-25");
            AssertCsprojCompiles("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase164_25Validation.cs");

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
            var securityEditor = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Security.cs");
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
        public void Phase85PointCloudInspectorAndSmokeSourceContracts()
        {
            var pcEditor = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            Assert.Contains(pcEditor.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "CustomEditor"
                     && a.ArgumentList?.Arguments.Single().ToString() == "typeof(FoxglovePointCloudPublisher)");
            Assert.NotNull(GetMethod(pcEditor, "DrawGeneralSection"));
            AssertHasStringLiteral(pcEditor, "Point Budget");
            AssertHasStringLiteral(pcEditor, "Publish Rate");
            AssertHasStringLiteral(pcEditor, "Encoding Policy");
            Assert.DoesNotContain(pcEditor.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && (l.Token.ValueText == "Transform Fallback Sources" || l.Token.ValueText == "Point Sources"));
            AssertIdentifierToken(pcEditor, "_voxelSizeMeters");
            var voxelBranch = pcEditor.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(ma => ma.ToString() == "PointCloudSamplingMode.VoxelGrid"));
            AssertHasStringLiteralContaining(voxelBranch.Statement, "Voxel Size Meters");
            AssertHasStringLiteral(pcEditor, "Effective Publish Rate Hz");
            AssertHasStringLiteral(pcEditor, "Supported Encodings");
            AssertHasStringLiteral(pcEditor, "Effective Encoding");
            AssertHasStringLiteralContaining(pcEditor, "first source point");
            AssertHasStringLiteralContaining(pcEditor, "no live subscriber");

            var smoke = ParseCSharp("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var smokeClass = Assert.Single(smoke.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "PointCloudSmokeSource");
            Assert.Contains(smokeClass.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "RequireComponent"
                     && a.ArgumentList?.Arguments.Single().ToString() == "typeof(FoxglovePointCloudPublisher)");
            var pointCountField = Assert.Single(smokeClass.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_pointCount"));
            Assert.Equal("1000", pointCountField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var frameIdField = Assert.Single(smokeClass.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_frameId"));
            Assert.Equal("\"unity_world\"", frameIdField.Declaration.Variables.Single().Initializer?.Value.ToString());
            AssertInvokedMethod(smokeClass, "SetFrame");
            AssertIdentifierToken(smokeClass, "PointCloudFrame");
            AssertIdentifierToken(smokeClass, "PointCloudPoint");
            AssertFieldExists(smokeClass, "_animate");
            AssertFieldExists(smokeClass, "_includeIntensity");

            AssertPythonRegressionPinnedAndRegistered(ProbeTestPath, ProbeTestModule, ProbeTestSha256);
        }

        [Fact]
        public void Phase176SubscribeDataAndPublishPanelContracts()
        {
            var inbound = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            var publishing = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPublishing.cs");
            var migration = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            AssertFieldExists(inbound, "_defaultFoxRunEncoding");
            AssertFieldExists(inbound, "_defaultFoxRunSubscriptionEncoding");
            AssertFieldExists(publishing, "_defaultFoxRunPublishEncoding");
            Assert.Contains(migration.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.BaseList?.Types.Any(t => t.Type.ToString() == "ISerializationCallbackReceiver") == true);
            Assert.NotNull(GetMethod(migration, "OnAfterDeserialize"));

            var catalog = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionCatalog.cs");
            AssertHasStringLiteral(catalog, "/foxrun/subscription-contracts");
            AssertIdentifierToken(catalog, "IsFoxRunInboundAuthorized");
            AssertNoIdentifierToken(catalog, "_sharedToken");

            var server = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = GetMethod(server, "StartServer");
            AssertCallBeforeCall(startServer, "RegisterFoxRunSubscriptionCatalogService", "StartWithSessionSetup");
            var stopServer = server.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            var preTailAssign = stopServer.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "preTailFailure");
            var preTailCall = Assert.IsType<InvocationExpressionSyntax>(preTailAssign.Initializer?.Value);
            Assert.Equal("RunStopPreTailCleanup", preTailCall.Expression.ToString());
            var unregisterArg = Assert.Single(
                preTailCall.ArgumentList.Arguments,
                a => a.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "UnregisterFoxRunSubscriptionCatalogService");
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

            var mainEditor = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorAll = ParseCSharpDirectory("Packages/dev.unity2foxglove.sdk/Editor/Manager", "FoxgloveManagerEditor*.cs");
            var subscribe = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.SubscribeData.cs");
            var publish = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var transportId = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/Transport/FoxRunTransportId.cs");
            var r2fuDrawer = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs");
            var bridgeDrawer = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeProviderDrawer.cs");
            var services = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.FoxServices.cs");

            var secData = FindDrawSectionCall(mainEditor, "Data Transport");
            var secMcap = FindDrawSectionCall(mainEditor, "MCAP Record & Replay");
            var secFox = FindDrawSectionCall(mainEditor, "FoxServices");
            Assert.True(secData.Span.End < secMcap.SpanStart && secMcap.Span.End < secFox.SpanStart);
            Assert.NotNull(GetMethod(editorAll, "DrawDataTransportSubsection"));
            AssertHasStringLiteral(editorAll, "Publish Data");
            AssertHasStringLiteral(editorAll, "Subscribe Data");
            AssertInvokedMethodWithArg(subscribe, "FindCachedProperty", "\"_foxRunSubscribeTransportId\"");
            Assert.Contains(subscribe.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrawSubscribeTransportSelection")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "source", "\"Source\"" }));
            AssertMemberAccess(subscribe, "FoxgloveWebSocketTransport.Id");
            AssertIdentifierToken(subscribe, "ActiveFoxRunSubscriptionSessionPolicy");
            AssertIdentifierToken(subscribe, "SubscriptionsEnabled");
            var defRate = subscribe.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Default Subscribe Rate Hz");
            var maxRate = subscribe.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Maximum Subscribe Rate Hz (per Topic)");
            Assert.True(defRate.Span.End < maxRate.SpanStart);
            var defRateField = Assert.Single(inbound.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_foxRunDefaultSubscribeRateHz"));
            Assert.Equal("10", defRateField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var maxRateField = Assert.Single(inbound.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_foxRunInboundMaxMessagesPerSecondPerTopic"));
            Assert.Equal("60", maxRateField.Declaration.Variables.Single().Initializer?.Value.ToString());

            AssertInvokedMethodWithArg(publish, "FindCachedProperty", "\"_foxRunPublishTransportIds\"");
            AssertHasStringLiteral(publish, "Publish Destinations");
            AssertMemberAccess(publish, "FoxgloveWebSocketTransport.Id");
            AssertHasStringLiteral(publish, "Allow Component Publisher Override");
            Assert.Contains(transportId.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Id" && v.Initializer?.Value.ToString() == "\"foxglove.websocket\""));

            AssertMemberAccess(r2fuDrawer, "FoxRunRos2TransportProvider.IdValue");
            AssertHasStringLiteral(r2fuDrawer, "ROS 2 Native (R2FU)");
            AssertMemberAccess(r2fuDrawer, "FoxRunTransportCapabilities.Publish");
            AssertMemberAccess(r2fuDrawer, "FoxRunTransportCapabilities.Subscribe");
            AssertMemberAccess(bridgeDrawer, "Ros2BridgeTransportProvider.ProviderId");
            AssertHasStringLiteral(bridgeDrawer, "ROS 2 Bridge");
            AssertMemberAccess(bridgeDrawer, "FoxRunTransportCapabilities.Publish");
            AssertMemberAccess(bridgeDrawer, "FoxRunTransportCapabilities.Subscribe");

            AssertHasStringLiteral(services, "FoxRun Runtime Topics");
            Assert.NotNull(GetMethod(services, "DrawFoxRunTopicSummaryHeader"));
            Assert.NotNull(GetMethod(services, "DrawFoxRunTopicSummaryRow"));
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

            var pkgJsonPath = Path.Combine(TestSources.RepoRoot, "Tools/foxglove-extensions/foxrun-publish-panel/package.json".Replace('/', Path.DirectorySeparatorChar));
            var pkgJson = JObject.Parse(File.ReadAllText(pkgJsonPath));
            Assert.Equal("foxrun-publish-panel", (string)pkgJson["name"]);

            AssertTsCodeContainsAll(
                "Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts",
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
                "Tools/foxglove-extensions/foxrun-publish-panel/src/protocol.ts",
                "DirectFoxRunEncoding",
                "encoding !== \"protobuf\" && encoding !== \"msgpack\"",
                "MESSAGE_DATA_OPCODE = 1");
            AssertTsCodeContainsAll(
                "Tools/foxglove-extensions/foxrun-publish-panel/src/protobuf.ts",
                "export function encodeProtobufMessage(");
            AssertTsCodeContainsAll(
                "Tools/foxglove-extensions/foxrun-publish-panel/src/msgpack.ts",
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

            var reg = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(reg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "Ci")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"--phase176\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("ValidationEvidence.Structural", StringComparison.Ordinal)));

            AssertPythonRegressionPinnedAndRegistered(ProbeTestPath, ProbeTestModule, ProbeTestSha256);
        }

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

        private static void AssertRegistryHasFlag(string flag)
        {
            var reg = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(reg.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == flag);
        }

        private static void AssertCsprojCompiles(string relativePath, string include)
        {
            var doc = XDocument.Load(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => e.Attribute("Include")?.Value == include);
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

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName));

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
    }
}
