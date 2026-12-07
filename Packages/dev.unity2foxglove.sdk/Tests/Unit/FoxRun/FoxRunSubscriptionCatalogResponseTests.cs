// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.FoxRun
{
    public sealed partial class FoxRunSubscriptionCatalogTests
    {
        [Fact]
        public void DisabledCatalogPublishesVersionTwoAndExplicitFalseWithoutContracts()
        {
            var response = FoxRunSubscriptionCatalog.BuildResponse(
                CreateManifest(), subscriptionsEnabled: false, FoxRunEncoding.Protobuf, FoxRunEncoding.JSON,
                subscriptionRateLimitHz: 1, requestedTopic: null, includeDescriptor: false);

            Assert.Equal(2, response.Value<int?>("version"));
            Assert.False(response.Value<bool?>("subscriptionsEnabled"));
            Assert.Empty(Assert.IsType<JArray>(response["contracts"]));
        }

        [Fact]
        public void CatalogWithoutManifestReturnsEnabledResponseAndNoContracts()
        {
            var response = FoxRunSubscriptionCatalog.BuildResponse(
                manifest: null, subscriptionsEnabled: true, FoxRunEncoding.Protobuf, FoxRunEncoding.JSON,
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
                var response = FoxRunSubscriptionCatalog.BuildResponse(
                    manifest, subscriptionsEnabled: true, FoxRunEncoding.Protobuf, FoxRunEncoding.Protobuf,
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
                new FoxRunSchemaFieldInfo("value", memberName, "field", "int32", false, false, false, 1)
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
                var contracts = variants.Select(variant => new FoxRunSchemaContractInfo(
                    declaringType, topic, "provider-input", variant.Encoding, "contract", "binding", "policy",
                    "FixedRate", 10f, 0f, fields, flow: flow, publishTransportIds: publishProviderIds,
                    subscribeTransportId: variant.ProviderId)).ToArray();
                var manifest = new FoxRunSchemaManifestInfo(
                    manifestVersion: 5, packageName: "Unity2Foxglove", generatorName: "FoxRun",
                    generatorMajorVersion: 5, globalManifestHash: "global", foxRunManifestHash: "foxrun",
                    types: new[] { new FoxRunSchemaTypeInfo(declaringType, contracts) },
                    subscriptionManifestHash: "subscriptions",
                    subscriptionBindings: new[] { WebSocketBinding(declaringType, memberName, topic) });
                var response = FoxRunSubscriptionCatalog.BuildResponse(
                    manifest, subscriptionsEnabled: true, FoxRunEncoding.JSON, FoxRunEncoding.JSON,
                    defaultProviderId, subscriptionRateLimitHz: 60, requestedTopic: topic, includeDescriptor: false);
                return Assert.IsType<JArray>(response["contracts"]);
            }
        }
    }
}
