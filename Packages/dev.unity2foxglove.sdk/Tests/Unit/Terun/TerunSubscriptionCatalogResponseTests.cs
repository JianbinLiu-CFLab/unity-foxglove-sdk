// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunSubscriptionCatalogTests
    {
        [Fact]
        public void DisabledCatalogPublishesVersionTwoAndExplicitFalseWithoutContracts()
        {
            var response = TerunSubscriptionCatalog.BuildResponse(
                CreateManifest(), subscriptionsEnabled: false, TerunEncoding.Protobuf, TerunEncoding.JSON,
                subscriptionRateLimitHz: 1, requestedTopic: null, includeDescriptor: false);

            Assert.Equal(2, response.Value<int?>("version"));
            Assert.False(response.Value<bool?>("subscriptionsEnabled"));
            Assert.Empty(Assert.IsType<JArray>(response["contracts"]));
        }

        [Fact]
        public void CatalogWithoutManifestReturnsEnabledResponseAndNoContracts()
        {
            var response = TerunSubscriptionCatalog.BuildResponse(
                manifest: null, subscriptionsEnabled: true, TerunEncoding.Protobuf, TerunEncoding.JSON,
                subscriptionRateLimitHz: 12, requestedTopic: null, includeDescriptor: false);

            Assert.Equal(2, response.Value<int?>("version"));
            Assert.True(response.Value<bool?>("subscriptionsEnabled"));
            Assert.Empty(Assert.IsType<JArray>(response["contracts"]));
        }

        [Fact]
        public void ProtobufCatalogDescriptorRequiresRequestedTopicAndOptIn()
        {
            const string inputTopic = "/phase176/input";
            var manifest = CreateManifest();

            Assert.Null(ReadProtobufResponseContract(requestedTopic: null, includeDescriptor: true)["protobufDescriptorBase64"]);
            Assert.Null(ReadProtobufResponseContract(inputTopic, includeDescriptor: false)["protobufDescriptorBase64"]);
            var detail = ReadProtobufResponseContract(inputTopic, includeDescriptor: true);
            Assert.Equal(Convert.ToBase64String(new byte[] { 4, 5, 6 }), detail.Value<string>("protobufDescriptorBase64"));

            JToken ReadProtobufResponseContract(string requestedTopic, bool includeDescriptor)
            {
                var response = TerunSubscriptionCatalog.BuildResponse(
                    manifest, subscriptionsEnabled: true, TerunEncoding.Protobuf, TerunEncoding.Protobuf,
                    subscriptionRateLimitHz: 12, requestedTopic, includeDescriptor);
                return Assert.Single(Assert.IsType<JArray>(response["contracts"]));
            }
        }

        [Fact]
        public void CatalogProjectsOnlyOneEffectiveWebSocketProviderAndPreservesWireIds()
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

            var inherited = Assert.Single(ProjectProviderCatalog(webSocketProviderId, ("json", null)));
            Assert.Equal(JTokenType.Null, inherited["subscribeTransportId"]?.Type);

            var explicitWebSocket = Assert.Single(
                ProjectProviderCatalog(archiveProviderId, ("json", webSocketProviderId)));
            Assert.Equal(webSocketProviderId, explicitWebSocket.Value<string>("subscribeTransportId"));
            Assert.Equal(
                publishProviderIds,
                Assert.IsType<JArray>(explicitWebSocket["publishTransportIds"]).Values<string>().ToArray());

            Assert.Empty(ProjectProviderCatalog(archiveProviderId, ("json", null)));
            Assert.Empty(ProjectProviderCatalog(webSocketProviderId, ("json", archiveProviderId)));
            Assert.Single(ProjectProviderCatalog(webSocketProviderId, ("json", webSocketProviderId), ("protobuf", null)));
            Assert.Empty(ProjectProviderCatalog(webSocketProviderId, ("json", webSocketProviderId), ("protobuf", archiveProviderId)));
            Assert.Empty(ProjectProviderCatalog(webSocketProviderId, ("json", archiveProviderId), ("protobuf", webSocketProviderId)));
            Assert.Throws<ArgumentException>(() => ProjectProviderCatalog("invalid provider", ("json", null)));

            JArray ProjectProviderCatalog(string defaultProviderId, params (string Encoding, string ProviderId)[] variants)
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
                    subscriptionBindings: new[] { WebSocketBinding(declaringType, memberName, topic) });
                var response = TerunSubscriptionCatalog.BuildResponse(
                    manifest, subscriptionsEnabled: true, TerunEncoding.JSON, TerunEncoding.JSON,
                    defaultProviderId, subscriptionRateLimitHz: 60, requestedTopic: topic, includeDescriptor: false);
                return Assert.IsType<JArray>(response["contracts"]);
            }
        }

        [Fact]
        public void TerunEncodingProviderAxesAndCatalogProjectionWithNativeBindingHold()
        {
            Assert.Equal(new[] { "Protobuf", "JSON", "MessagePack" }, Enum.GetNames(typeof(TerunEncoding)));
            Assert.Equal(0, (int)(TerunEncoding)0);
            Assert.Equal(1, (int)TerunEncoding.Protobuf);
            Assert.Equal(2, (int)TerunEncoding.JSON);
            Assert.Equal(3, (int)TerunEncoding.MessagePack);
            Assert.Equal(typeof(string[]), typeof(TerunAttribute).GetProperty(nameof(TerunAttribute.PublishTransportIds))?.PropertyType);
            Assert.Equal(typeof(string), typeof(TerunAttribute).GetProperty(nameof(TerunAttribute.SubscribeTransportId))?.PropertyType);
            Assert.Equal("foxglove.websocket", FoxgloveWebSocketTransport.Id);
            Assert.True(typeof(TerunDeliveryReliability).IsEnum);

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
            var projected = Assert.Single(Assert.IsType<JArray>(response["contracts"]));
            Assert.Equal("protobuf", projected.Value<string>("encoding"));
            Assert.True(projected.Value<bool>("subscribeAvailable"));
        }
    }
}
