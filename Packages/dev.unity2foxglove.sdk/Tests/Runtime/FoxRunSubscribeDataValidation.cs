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
            foreach (var (passed, detail) in Phase175CValidation.LegacyDirectionalDefaultsChecks())
                Check(passed, "176A-1: " + detail);
            foreach (var (passed, detail) in Phase175CValidation.DirectionalEncodingResolutionChecks())
                Check(passed, "176A-2: " + detail);
        }

        private static void VerifySubscriptionCatalogAndLifecycle()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionCatalog.cs");

            Check(CatalogResponseHonorsEnvelopeAndDescriptorPolicy()
                  && CatalogProjectsUnambiguousWebSocketProvider(),
                "176B-1: catalog returns a versioned disabled response, advertises neutral Provider IDs, and emits Protobuf descriptors only on demand");
            Check(manager.Length > 0 && !manager.Contains("_sharedToken", StringComparison.Ordinal),
                "176B-2: Manager catalog endpoint does not expose tokens");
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
            var services = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.FoxServices.cs");
            var inbound = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");

            var editorRoot = CSharpSyntaxTree.ParseText(editorSources).GetRoot();
            var editorTokens = new HashSet<string>(
                editorRoot.DescendantTokens().Select(t => t.ValueText),
                StringComparer.Ordinal);

            Check(main.Length > 0
                  && !main.Contains("DrawSection(\"Subscribe Data\"", StringComparison.Ordinal)
                  && !main.Contains("DrawSection(\"FoxRun\"", StringComparison.Ordinal)
                  && inbound.Length > 0
                  && !inbound.Contains("[Header(\"FoxRun Subscription Control\")]", StringComparison.Ordinal)
                  && !editorTokens.Any(s => string.Equals(s, "FoxRunEndpointEditorLabels", StringComparison.Ordinal))
                  && !editorTokens.Any(s => string.Equals(s, "_ros2NativeEnabled", StringComparison.Ordinal))
                  && !editorTokens.Any(s => string.Equals(s, "_ros2BridgeEnabled", StringComparison.Ordinal)),
                "176C-1: Inspector removes retired directional section and provider field labels");
            Check(services.Length > 0
                  && !services.Contains("Publish And Subscribe Topics", StringComparison.Ordinal),
                "176C-2: FoxServices keeps publish and subscribe topic views separate");
        }

        private static void VerifyPublishPanelWireDiscipline()
        {
            var package = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/package.json");
            var panel = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts");
            var protocol = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/protocol.ts");
            var protobuf = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/protobuf.ts");
            var messagePack = ReadRepoText("Tools/foxglove-extensions/foxrun-publish-panel/src/msgpack.ts");
            var probe = ReadRepoText("Scripts/smoke/websocket/phase176_foxrun_publish_panel_probe.py");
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
            Check(saveState.Length > 0
                  && !saveState.Contains("token:", StringComparison.Ordinal),
                "176D-2: panel keeps tokens out of persisted state");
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
