// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Public regression guards for Phase176 Subscribe Data and FoxRun Publish panel contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase176Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 176 Tests ---");
            _passed = 0;

            VerifyDirectionalPolicyMigration();
            VerifySubscriptionCatalogAndLifecycle();
            VerifyInspectorWorkflow();
            VerifyPublishPanelWireDiscipline();
            VerifyRegistryEntry();

            Console.WriteLine("Phase 176: " + _passed + " checks passed.\n");
        }

        private static void VerifyDirectionalPolicyMigration()
        {
            var inbound = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            var publishing = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPublishing.cs");
            var migration = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            Check(inbound.Contains("_defaultFoxRunEncoding", StringComparison.Ordinal)
                  && inbound.Contains("_defaultFoxRunSubscriptionEncoding", StringComparison.Ordinal)
                  && publishing.Contains("_defaultFoxRunPublishEncoding", StringComparison.Ordinal)
                  && migration.Contains("ISerializationCallbackReceiver", StringComparison.Ordinal)
                  && migration.Contains("OnAfterDeserialize", StringComparison.Ordinal),
                "176A-1: Manager keeps legacy and directional defaults wired through deserialization");
            foreach (var (passed, detail) in Phase175CValidation.LegacyDirectionalDefaultsChecks())
                Check(passed, "176A-1: " + detail);
            foreach (var (passed, detail) in Phase175CValidation.DirectionalEncodingResolutionChecks())
                Check(passed, "176A-2: " + detail);
        }

        private static void VerifySubscriptionCatalogAndLifecycle()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionCatalog.cs");
            var server = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startup = MaskCatalogLifecycleNonCode(
                PhaseValidationSourceHelpers.SourceMethod(server, "public void StartServer()"));
            var catalogRegistrationIndex = startup.IndexOf("RegisterFoxRunSubscriptionCatalogService();", StringComparison.Ordinal);
            var runtimeStartIndex = startup.IndexOf("_runtime.StartWithSessionSetup(", StringComparison.Ordinal);
            var shutdown = MaskCatalogLifecycleNonCode(
                PhaseValidationSourceHelpers.SourceMethod(server, "private void StopServer(bool restoreLivePublishers)"));
            var cleanupStartIndex = shutdown.IndexOf("var preTailFailure = RunStopPreTailCleanup(", StringComparison.Ordinal);
            var unregisterIndex = shutdown.IndexOf("UnregisterFoxRunSubscriptionCatalogService,", StringComparison.Ordinal);
            var cleanupEndIndex = shutdown.IndexOf("firstFailure ??= preTailFailure;", StringComparison.Ordinal);
            var runtimeStopIndex = shutdown.IndexOf("FoxgloveManagerTeardownState.RunStopServer(", StringComparison.Ordinal);

            Check(CatalogResponseHonorsEnvelopeAndDescriptorPolicy()
                  && CatalogProjectsUnambiguousWebSocketProvider(),
                "176B-1: catalog returns a versioned disabled response, advertises neutral Provider IDs, and emits Protobuf descriptors only on demand");
            Check(manager.Contains("/foxrun/subscription-contracts", StringComparison.Ordinal)
                  && manager.Contains("IsFoxRunInboundAuthorized", StringComparison.Ordinal)
                  && !manager.Contains("_sharedToken", StringComparison.Ordinal)
                  && catalogRegistrationIndex >= 0
                  && runtimeStartIndex > catalogRegistrationIndex
                  && cleanupStartIndex >= 0
                  && unregisterIndex > cleanupStartIndex
                  && cleanupEndIndex > unregisterIndex
                  && runtimeStopIndex > cleanupEndIndex,
                "176B-2: Manager registers the catalog before opening the listener, keeps the existing authorization boundary, and clears it on shutdown without exposing tokens");
        }

        private static bool CatalogResponseHonorsEnvelopeAndDescriptorPolicy()
        {
            const string declaringType = "Demo.CatalogInput";
            const string memberName = "_value";
            const string topic = "/phase176/catalog/input";
            var descriptor = new byte[] { 4, 5, 6 };
            var fields = new[]
            {
                new FoxRunSchemaFieldInfo("value", memberName, "field", "int32", nullable: false, array: false)
            };
            var contract = new FoxRunSchemaContractInfo(
                declaringType, topic, "catalog-input", "protobuf", "contract", "binding", "policy",
                "FixedRate", 10f, 0f, fields, flow: "Subscribe", protobufDescriptorSet: descriptor,
                subscribeTransportId: FoxgloveWebSocketTransport.Id);
            var manifest = new FoxRunSchemaManifestInfo(
                manifestVersion: 5,
                packageName: "Unity2Foxglove",
                generatorName: "FoxRun",
                generatorMajorVersion: 5,
                globalManifestHash: "global",
                foxRunManifestHash: "foxrun",
                types: new[] { new FoxRunSchemaTypeInfo(declaringType, new[] { contract }) },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    new FoxRunSchemaSubscriptionBindingInfo(
                        declaringType, memberName, topic, "Subscribe", null, FoxgloveWebSocketTransport.Id,
                        "inherit", "inherit", "inherit", 0, supportsWebSocket: true)
                });

            return CatalogEnvelopeMatches(BuildCatalog(manifest, enabled: false), enabled: false)
                   && CatalogEnvelopeMatches(BuildCatalog(null, enabled: true), enabled: true)
                   && CatalogDescriptorMatches(BuildCatalog(manifest, enabled: true, includeDescriptor: true), null)
                   && CatalogDescriptorMatches(BuildCatalog(manifest, enabled: true, requestedTopic: topic), null)
                   && CatalogDescriptorMatches(
                       BuildCatalog(manifest, enabled: true, requestedTopic: topic, includeDescriptor: true),
                       Convert.ToBase64String(descriptor));

            static JObject BuildCatalog(
                FoxRunSchemaManifestInfo input,
                bool enabled,
                string requestedTopic = null,
                bool includeDescriptor = false)
                => FoxRunSubscriptionCatalog.BuildResponse(
                    input, enabled, FoxRunEncoding.Protobuf, FoxRunEncoding.Protobuf,
                    subscriptionRateLimitHz: 12, requestedTopic, includeDescriptor);
        }

        private static bool CatalogEnvelopeMatches(JObject response, bool enabled)
            => response.Value<int?>("version") == 2
               && response.Value<bool?>("subscriptionsEnabled") == enabled
               && response["contracts"] is JArray { Count: 0 };

        private static bool CatalogDescriptorMatches(JObject response, string expectedDescriptor)
        {
            return response["contracts"] is JArray { Count: 1 } contracts
                   && contracts[0] is JObject contract
                   && contract.Value<string>("encoding") == "protobuf"
                   && (expectedDescriptor == null
                       ? contract["protobufDescriptorBase64"] == null
                       : contract.Value<string>("protobufDescriptorBase64") == expectedDescriptor);
        }

        internal static bool CatalogProjectsUnambiguousWebSocketProvider()
        {
            const string archiveProviderId = "demo.archive";
            const string declaringType = "Demo.ProviderInput";
            const string memberName = "_value";
            const string topic = "/phase176/provider-input";
            const string flow = "PublishAndSubscribe";
            var webSocketProviderId = FoxgloveWebSocketTransport.Id;
            var publishProviderIds = new[] { archiveProviderId, webSocketProviderId };
            var fields = new[]
            {
                new FoxRunSchemaFieldInfo("value", memberName, "field", "int32", false, false, false, 1)
            };

            var inherited = ProjectCliProviderCatalog(webSocketProviderId, ("json", null));
            var explicitWebSocket = ProjectCliProviderCatalog(archiveProviderId, ("json", webSocketProviderId));
            if (inherited is not { Count: 1 }
                || inherited[0]["subscribeTransportId"]?.Type != JTokenType.Null
                || explicitWebSocket is not { Count: 1 }
                || explicitWebSocket[0].Value<string>("subscribeTransportId") != webSocketProviderId
                || explicitWebSocket[0]["publishTransportIds"] is not JArray published
                || !published.Values<string>().SequenceEqual(publishProviderIds)
                || ProjectCliProviderCatalog(archiveProviderId, ("json", null)) is not { Count: 0 }
                || ProjectCliProviderCatalog(webSocketProviderId, ("json", archiveProviderId)) is not { Count: 0 }
                || ProjectCliProviderCatalog(webSocketProviderId, ("json", webSocketProviderId), ("protobuf", null)) is not { Count: 1 }
                || ProjectCliProviderCatalog(webSocketProviderId, ("json", webSocketProviderId), ("protobuf", archiveProviderId)) is not { Count: 0 }
                || ProjectCliProviderCatalog(webSocketProviderId, ("json", archiveProviderId), ("protobuf", webSocketProviderId)) is not { Count: 0 })
            {
                return false;
            }

            try
            {
                ProjectCliProviderCatalog("invalid provider", ("json", null));
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }

            JArray ProjectCliProviderCatalog(string defaultProviderId, params (string Encoding, string ProviderId)[] variants)
            {
                var contracts = variants.Select(variant => new FoxRunSchemaContractInfo(
                    declaringType, topic, "provider-input", variant.Encoding, "contract", "binding", "policy",
                    "FixedRate", 10f, 0f, fields, flow: flow, publishTransportIds: publishProviderIds,
                    subscribeTransportId: variant.ProviderId)).ToArray();
                var manifest = new FoxRunSchemaManifestInfo(
                    manifestVersion: 5, packageName: "Unity2Foxglove", generatorName: "FoxRun",
                    generatorMajorVersion: 5, globalManifestHash: "global", foxRunManifestHash: "foxrun",
                    types: new[] { new FoxRunSchemaTypeInfo(declaringType, contracts) },
                    subscriptionManifestHash: "subscriptions",
                    subscriptionBindings: new[]
                    {
                        new FoxRunSchemaSubscriptionBindingInfo(
                            declaringType, memberName, topic, flow, null, webSocketProviderId,
                            "inherit", "inherit", "inherit", 0, supportsWebSocket: true)
                    });
                return FoxRunSubscriptionCatalog.BuildResponse(
                    manifest, subscriptionsEnabled: true, FoxRunEncoding.JSON, FoxRunEncoding.JSON,
                    defaultProviderId, subscriptionRateLimitHz: 60, requestedTopic: topic,
                    includeDescriptor: false)["contracts"] as JArray;
            }
        }

        private static string MaskCatalogLifecycleNonCode(string methodSource)
        {
            var method = SyntaxFactory.ParseMemberDeclaration(methodSource) as MethodDeclarationSyntax;
            if (method == null)
                return string.Empty;

            var code = methodSource.ToCharArray();
            foreach (var trivia in method.DescendantTrivia())
            {
                if (!trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia))
                    Array.Fill(code, ' ', trivia.SpanStart, trivia.Span.Length);
            }

            foreach (var expression in method.DescendantNodes()
                         .Where(node => node is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax))
            {
                Array.Fill(code, ' ', expression.SpanStart, expression.Span.Length);
            }

            return new string(code);
        }

        private static void VerifyInspectorWorkflow()
        {
            var main = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorSources = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources();
            var subscribe = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.SubscribeData.cs");
            var publish = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var transportId = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/Transport/FoxRunTransportId.cs");
            var r2fuDrawer = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs");
            var bridgeDrawer = ReadRepoText("Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeProviderDrawer.cs");
            var services = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.FoxServices.cs");
            var inbound = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");

            var editorRoot = CSharpSyntaxTree.ParseText(editorSources).GetRoot();
            var editorHasDataTransportSubsection = editorRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => string.Equals(m.Identifier.ValueText, "DrawDataTransportSubsection", StringComparison.Ordinal));
            var editorLiterals = new HashSet<string>(
                editorRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText),
                StringComparer.Ordinal);
            var editorTokens = new HashSet<string>(
                editorRoot.DescendantTokens().Select(t => t.ValueText),
                StringComparer.Ordinal);

            Check(main.Contains("DrawSection(\"Data Transport\"", StringComparison.Ordinal)
                  && !main.Contains("DrawSection(\"Subscribe Data\"", StringComparison.Ordinal)
                  && main.IndexOf("DrawSection(\"Data Transport\"", StringComparison.Ordinal)
                     < main.IndexOf("DrawSection(\"MCAP Record & Replay\"", StringComparison.Ordinal)
                  && main.IndexOf("DrawSection(\"MCAP Record & Replay\"", StringComparison.Ordinal)
                     < main.IndexOf("DrawSection(\"FoxServices\"", StringComparison.Ordinal)
                  && editorHasDataTransportSubsection
                  && editorLiterals.Any(s => string.Equals(s, "Publish Data", StringComparison.Ordinal))
                  && editorLiterals.Any(s => string.Equals(s, "Subscribe Data", StringComparison.Ordinal))
                  && !main.Contains("DrawSection(\"FoxRun\"", StringComparison.Ordinal)
                  && subscribe.Contains("\"_foxRunSubscribeTransportId\"", StringComparison.Ordinal)
                  && subscribe.Contains("DrawSubscribeTransportSelection(source, \"Source\")", StringComparison.Ordinal)
                  && subscribe.Contains("FoxgloveWebSocketTransport.Id", StringComparison.Ordinal)
                  && subscribe.Contains("ActiveFoxRunSubscriptionSessionPolicy", StringComparison.Ordinal)
                  && subscribe.Contains(".SubscriptionsEnabled", StringComparison.Ordinal)
                  && subscribe.Contains("Default Subscribe Rate Hz", StringComparison.Ordinal)
                  && subscribe.IndexOf("Default Subscribe Rate Hz", StringComparison.Ordinal)
                     < subscribe.IndexOf("Maximum Subscribe Rate Hz (per Topic)", StringComparison.Ordinal)
                  && inbound.Contains("_foxRunDefaultSubscribeRateHz = 10", StringComparison.Ordinal)
                  && inbound.Contains("_foxRunInboundMaxMessagesPerSecondPerTopic", StringComparison.Ordinal)
                  && inbound.Contains("60;", StringComparison.Ordinal)
                  && !inbound.Contains("[Header(\"FoxRun Subscription Control\")]", StringComparison.Ordinal)
                  && publish.Contains("\"_foxRunPublishTransportIds\"", StringComparison.Ordinal)
                  && publish.Contains("\"Publish Destinations\"", StringComparison.Ordinal)
                  && publish.Contains("FoxgloveWebSocketTransport.Id", StringComparison.Ordinal)
                  && publish.Contains("Allow Component Publisher Override", StringComparison.Ordinal)
                  && transportId.Contains("public const string Id = \"foxglove.websocket\"", StringComparison.Ordinal)
                  && r2fuDrawer.Contains("FoxRunRos2TransportProvider.IdValue", StringComparison.Ordinal)
                  && r2fuDrawer.Contains("\"ROS 2 Native (R2FU)\"", StringComparison.Ordinal)
                  && r2fuDrawer.Contains("FoxRunTransportCapabilities.Publish", StringComparison.Ordinal)
                  && r2fuDrawer.Contains("FoxRunTransportCapabilities.Subscribe", StringComparison.Ordinal)
                  && bridgeDrawer.Contains("Ros2BridgeTransportProvider.ProviderId", StringComparison.Ordinal)
                  && bridgeDrawer.Contains("\"ROS 2 Bridge\"", StringComparison.Ordinal)
                  && bridgeDrawer.Contains("FoxRunTransportCapabilities.Publish", StringComparison.Ordinal)
                  && bridgeDrawer.Contains("FoxRunTransportCapabilities.Subscribe", StringComparison.Ordinal)
                  && !editorTokens.Any(s => string.Equals(s, "FoxRunEndpointEditorLabels", StringComparison.Ordinal))
                  && !editorTokens.Any(s => string.Equals(s, "_ros2NativeEnabled", StringComparison.Ordinal))
                  && !editorTokens.Any(s => string.Equals(s, "_ros2BridgeEnabled", StringComparison.Ordinal)),
                "176C-1: Inspector exposes one neutral publish-ID collection and one neutral subscribe-ID source while Provider drawers own display names and directional capabilities");
            Check(services.Contains("FoxRun Runtime Topics", StringComparison.Ordinal)
                  && services.Contains("DrawFoxRunTopicSummaryHeader", StringComparison.Ordinal)
                  && services.Contains("DrawFoxRunTopicSummaryRow", StringComparison.Ordinal)
                  && services.Contains("Publish Topics", StringComparison.Ordinal)
                  && services.Contains("Subscribe Topics", StringComparison.Ordinal)
                  && !services.Contains("Publish And Subscribe Topics", StringComparison.Ordinal)
                  && services.Contains("Wire schema: ", StringComparison.Ordinal)
                  && services.Contains("Logical schema: ", StringComparison.Ordinal)
                  && services.Contains("TopicSchemaStyle", StringComparison.Ordinal)
                  && services.Contains("wordWrap = true", StringComparison.Ordinal)
                  && services.Contains("GetTopicSchemaStyle", StringComparison.Ordinal)
                  && services.Contains("GetTopicSummaryColumns", StringComparison.Ordinal)
                  && services.Contains("GetTopicSchemaLayoutWidth", StringComparison.Ordinal)
                  && services.Contains("EditorGUILayout.GetControlRect", StringComparison.Ordinal)
                  && services.Contains("GUI.Button(copy, \"Copy\")", StringComparison.Ordinal)
                  && services.Contains("if (!summary.Available)", StringComparison.Ordinal),
                "176C-2: FoxServices groups full-duplex runtime topics into both directional views and places wire/logical schema plus availability beneath each topic");
        }

        private static void VerifyPublishPanelWireDiscipline()
        {
            var package = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/package.json");
            var panel = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts");
            var protocol = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/protocol.ts");
            var protobuf = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/protobuf.ts");
            var messagePack = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/msgpack.ts");
            var probe = ReadRepoText("Scripts/smoke/websocket/phase176_foxrun_publish_panel_probe.py");
            var manualProtobuf = ReadRepoText("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase175ProtobufManualAcceptance.cs");
            var manualJson = ReadRepoText("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase175JsonManualAcceptance.cs");
            var saveState = Slice(panel, "function saveState()", "function selectedContract()");

            Check(package.Contains("\"name\": \"foxrun-publish-panel\"", StringComparison.Ordinal)
                  && panel.Contains("context.callService(CATALOG_SERVICE, {})", StringComparison.Ordinal)
                  && panel.Contains("if (contract.encoding === \"json\")", StringComparison.Ordinal)
                  && panel.Contains("renderFieldForm", StringComparison.Ordinal)
                  && panel.Contains("readFieldMessage", StringComparison.Ordinal)
                  && !panel.Contains("<textarea id=\"payload\"", StringComparison.Ordinal)
                  && panel.Contains("await directClient.publish", StringComparison.Ordinal)
                  && protocol.Contains("DirectFoxRunEncoding", StringComparison.Ordinal)
                  && protocol.Contains("encoding !== \"protobuf\" && encoding !== \"msgpack\"", StringComparison.Ordinal)
                  && protocol.Contains("MESSAGE_DATA_OPCODE = 1", StringComparison.Ordinal)
                  && protobuf.Contains("encodeProtobufMessage", StringComparison.Ordinal)
                  && messagePack.Contains("encodeMessagePackMessage", StringComparison.Ordinal)
                  && panel.Contains("encodeMessagePackMessage(contract.fields, message)", StringComparison.Ordinal)
                  && probe.Contains("phase175_main", StringComparison.Ordinal),
                "176D-1: FoxRun Publish loads Unity contracts and keeps JSON, Protobuf, and MessagePack wire paths explicit and separate");
            Check(!saveState.Contains("token:", StringComparison.Ordinal)
                  && panel.Contains("if (inFlight)", StringComparison.Ordinal)
                  && panel.Contains("Skipped repeat tick", StringComparison.Ordinal)
                  && panel.Contains("Fire-and-forget", StringComparison.Ordinal),
                "176D-2: panel keeps tokens out of persisted state and reports no-queue repeat behavior honestly");
            Check(panel.Contains("JsonTopicAdvertisementTracker", StringComparison.Ordinal)
                  && panel.Contains("ensureJsonAdvertisement", StringComparison.Ordinal)
                  && panel.Contains("releaseJsonAdvertisement", StringComparison.Ordinal)
                  && manualProtobuf.Contains("receivedTargetMessageCount", StringComparison.Ordinal)
                  && manualProtobuf.Contains("observedTargetRateHz", StringComparison.Ordinal)
                  && manualProtobuf.Contains("OnClientMessageWithEncoding", StringComparison.Ordinal)
                  && manualJson.Contains("receivedJsonMessageCount", StringComparison.Ordinal)
                  && manualJson.Contains("observedJsonRateHz", StringComparison.Ordinal)
                  && manualJson.Contains("LegacyJsonTopic", StringComparison.Ordinal)
                  && manualJson.Contains("OnClientMessageWithEncoding", StringComparison.Ordinal),
                "176D-3: repeated JSON reuses one advertised channel and both manual probes expose per-message receive rate");
        }

        private static void VerifyRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase176"
                                                           && item.Name == "Phase 176: FoxRun Subscribe Data and Publish panel"
                                                           && item.Evidence == ValidationEvidence.Structural),
                "176E-1: validation registry classifies the Subscribe Data and Publish panel source inspection as structural evidence");
        }

        private static string Slice(string source, string start, string end)
        {
            var startIndex = source.IndexOf(start, StringComparison.Ordinal);
            var endIndex = startIndex < 0 ? -1 : source.IndexOf(end, startIndex, StringComparison.Ordinal);
            return startIndex < 0 || endIndex < 0 ? string.Empty : source.Substring(startIndex, endIndex - startIndex);
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");
            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
