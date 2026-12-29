// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Temporary catalog projection helper shared with TerunRos2NativeSubscriptionValidation until W4e retires it.

using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Temporary catalog projection helper retained for W4e legacy ROS2 native validation.</summary>
    internal static class TerunCatalogProjectionFixture
    {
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
                new TerunSchemaFieldInfo("value", memberName, "field", "int32", false, false, false, 1)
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
                var contracts = variants.Select(variant => new TerunSchemaContractInfo(
                    declaringType, topic, "provider-input", variant.Encoding, "contract", "binding", "policy",
                    "FixedRate", 10f, 0f, fields, flow: flow, publishTransportIds: publishProviderIds,
                    subscribeTransportId: variant.ProviderId)).ToArray();
                var manifest = new TerunSchemaManifestInfo(
                    manifestVersion: 5, packageName: "Unity2Foxglove", generatorName: "Terun",
                    generatorMajorVersion: 5, globalManifestHash: "global", terunManifestHash: "terun",
                    types: new[] { new TerunSchemaTypeInfo(declaringType, contracts) },
                    subscriptionManifestHash: "subscriptions",
                    subscriptionBindings: new[]
                    {
                        new TerunSchemaSubscriptionBindingInfo(
                            declaringType, memberName, topic, flow, null, webSocketProviderId,
                            "inherit", "inherit", "inherit", 0, supportsWebSocket: true)
                    });
                return TerunSubscriptionCatalog.BuildResponse(
                    manifest, subscriptionsEnabled: true, TerunEncoding.JSON, TerunEncoding.JSON,
                    defaultProviderId, subscriptionRateLimitHz: 60, requestedTopic: topic,
                    includeDescriptor: false)["contracts"] as JArray;
            }
        }

        internal static bool CatalogProjectsWebSocketWithNativeOnlyBinding()
        {
            const string declaringType = "Demo.CatalogComponent";
            const string memberName = "_value";
            const string topic = "/phase219/catalog-projection";
            const string logicalSchema = "Demo.CatalogInput";
            var fields = new[]
            {
                new TerunSchemaFieldInfo("value", memberName, "field", "int32", nullable: false, array: false)
            };
            var contract = new TerunSchemaContractInfo(
                declaringType, topic, schemaName: logicalSchema, encoding: "protobuf",
                contractHash: "contract", bindingHash: "binding", policyHash: "policy",
                mode: "FixedRate", hz: 10f, tolerance: 0f, fields: fields, flow: "Subscribe",
                protobufDescriptorSet: new byte[] { 1 }, logicalSchemaName: logicalSchema,
                subscribeTransportId: FoxgloveWebSocketTransport.Id);
            var bindings = new[]
            {
                new TerunSchemaSubscriptionBindingInfo(
                    declaringType, memberName, topic, "Subscribe", null, FoxgloveWebSocketTransport.Id,
                    "inherit", "inherit", "inherit", 0, supportsWebSocket: true),
                new TerunSchemaSubscriptionBindingInfo(
                    declaringType, "_nativeValue", topic, "Subscribe", null, "unity2foxglove.r2fu",
                    "inherit", "inherit", "inherit", 0, supportsWebSocket: false)
            };
            var manifest = new TerunSchemaManifestInfo(
                manifestVersion: 5, packageName: "Unity2Foxglove", generatorName: "Terun",
                generatorMajorVersion: 5, globalManifestHash: "global", terunManifestHash: "terun",
                types: new[] { new TerunSchemaTypeInfo(declaringType, new[] { contract }) },
                subscriptionManifestHash: "subscriptions", subscriptionBindings: bindings);
            var response = TerunSubscriptionCatalog.BuildResponse(
                manifest, subscriptionsEnabled: true, TerunEncoding.Protobuf, TerunEncoding.Protobuf,
                subscriptionRateLimitHz: 60, requestedTopic: topic, includeDescriptor: true);
            var contracts = (JArray)response["contracts"];
            return contracts.Count == 1
                   && contracts[0].Value<string>("encoding") == "protobuf"
                   && contracts[0].Value<bool>("subscribeAvailable");
        }
    }
}
