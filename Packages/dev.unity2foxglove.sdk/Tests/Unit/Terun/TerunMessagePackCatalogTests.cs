// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Phase185-D direction-specific MessagePack catalog coverage.

using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed class TerunMessagePackCatalogTests
    {
        [Fact]
        [Trait("Phase", "185-D")]
        public void InspectorSummariesSplitDirectionsWhileCatalogReturnsOnlyEffectiveInput()
        {
            var manifest = Manifest();
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(manifest);
                var summaries = TerunSchemaInfoRegistry.GetTopicSummaries(
                    TerunEncoding.MessagePack,
                    TerunEncoding.Protobuf);

                Assert.Equal(2, summaries.Count);
                var publish = Assert.Single(
                    summaries,
                    summary => summary.Direction == "Publish");
                var subscribe = Assert.Single(
                    summaries,
                    summary => summary.Direction == "Subscribe");
                Assert.Equal(TerunEncoding.MessagePack, publish.EffectiveEncoding);
                Assert.Equal(string.Empty, publish.WireSchemaName);
                Assert.Equal(TerunEncoding.Protobuf, subscribe.EffectiveEncoding);
                Assert.NotEqual(string.Empty, subscribe.WireSchemaName);

                var response = TerunSubscriptionCatalog.BuildResponse(
                    manifest,
                    subscriptionsEnabled: true,
                    TerunEncoding.MessagePack,
                    TerunEncoding.Protobuf,
                    subscriptionRateLimitHz: 60,
                    requestedTopic: "/phase185/duplex-catalog",
                    includeDescriptor: true);
                var input = Assert.Single((JArray)response["contracts"]);

                Assert.Equal("Subscribe", input.Value<string>("flow"));
                Assert.Equal("protobuf", input.Value<string>("encoding"));
                Assert.Equal("Demo.DuplexInput", input.Value<string>("logicalSchemaName"));
                Assert.NotEqual(string.Empty, input.Value<string>("schemaName"));
                Assert.True(input.Value<bool>("protobufDescriptorAvailable"));
                Assert.NotNull(input["protobufDescriptorBase64"]);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        [Trait("Phase", "185-D")]
        public void MessagePackInputCatalogIsSchemalessAndNeverSubstitutesOutputMetadata()
        {
            var response = TerunSubscriptionCatalog.BuildResponse(
                Manifest(),
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.MessagePack,
                subscriptionRateLimitHz: 60,
                requestedTopic: "/phase185/duplex-catalog",
                includeDescriptor: true);
            var input = Assert.Single((JArray)response["contracts"]);

            Assert.Equal("Subscribe", input.Value<string>("flow"));
            Assert.Equal("msgpack", input.Value<string>("encoding"));
            Assert.Equal(string.Empty, input.Value<string>("schemaName"));
            Assert.Equal(string.Empty, input.Value<string>("wireSchemaName"));
            Assert.Equal("Demo.DuplexInput", input.Value<string>("logicalSchemaName"));
            Assert.False(input.Value<bool>("protobufDescriptorAvailable"));
            Assert.Null(input["protobufDescriptorBase64"]);
            Assert.Equal(
                new[] { "command" },
                ((JArray)input["fields"])
                    .Select(field => field.Value<string>("name"))
                    .ToArray());
        }

        private static TerunSchemaManifestInfo Manifest()
        {
            var outputFields = new[]
            {
                new TerunSchemaFieldInfo(
                    "state",
                    "_state",
                    "field",
                    "int32",
                    nullable: false,
                    array: false,
                    typeShape: Canonical("int32"))
            };
            var inputFields = new[]
            {
                new TerunSchemaFieldInfo(
                    "command",
                    "_command",
                    "field",
                    "int32",
                    nullable: false,
                    array: false,
                    typeShape: Canonical("int32"))
            };
            var contracts = new[]
            {
                Contract("Publish", "json", "Demo.DuplexOutput", outputFields),
                Contract("Publish", "protobuf", "Demo.DuplexOutput", outputFields),
                Contract("Publish", "msgpack", "Demo.DuplexOutput", outputFields),
                Contract("Subscribe", "json", "Demo.DuplexInput", inputFields),
                Contract("Subscribe", "protobuf", "Demo.DuplexInput", inputFields),
                Contract("Subscribe", "msgpack", "Demo.DuplexInput", inputFields)
            };
            return new TerunSchemaManifestInfo(
                manifestVersion: 5,
                packageName: "Unity2Foxglove",
                generatorName: "Terun",
                generatorMajorVersion: 5,
                globalManifestHash: "phase185-d",
                terunManifestHash: "phase185-d",
                types: new[]
                {
                    new TerunSchemaTypeInfo("Demo.DuplexInput", contracts)
                },
                subscriptionManifestHash: "phase185-d-input",
                subscriptionBindings: new[]
                {
                    new TerunSchemaSubscriptionBindingInfo(
                        "Demo.DuplexInput",
                        "_command",
                        "/phase185/duplex-catalog",
                        "PublishAndSubscribe",
                        publishTransportIds: new[]
                        {
                            FoxgloveWebSocketTransport.Id
                        },
                        subscribeTransportId:
                            FoxgloveWebSocketTransport.Id,
                        reliability: "inherit",
                        durability: "inherit",
                        history: "inherit",
                        depth: 0,
                        supportsWebSocket: true)
                });
        }

        private static TerunSchemaContractInfo Contract(
            string flow,
            string encoding,
            string logicalSchemaName,
            TerunSchemaFieldInfo[] fields)
        {
            var wireSchemaName = encoding == "msgpack"
                ? string.Empty
                : logicalSchemaName + "." + encoding;
            return new TerunSchemaContractInfo(
                "Demo.DuplexInput",
                "/phase185/duplex-catalog",
                wireSchemaName,
                encoding,
                contractHash: encoding + "-" + flow,
                bindingHash: flow,
                policyHash: "policy",
                mode: "Change",
                hz: 10f,
                tolerance: 0f,
                fields,
                flow,
                protobufDescriptorSet: encoding == "protobuf"
                    ? new byte[] { 0x0a, 0x00 }
                    : Array.Empty<byte>(),
                logicalSchemaName);
        }

        private static TerunTypeShapeInfo Canonical(string canonicalType)
            => new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Canonical,
                typeName: string.Empty,
                canonicalType,
                nullable: false,
                TerunCollectionInfoKind.None,
                elementShape: null,
                fields: Array.Empty<TerunTypeFieldInfo>(),
                enumValues: Array.Empty<TerunEnumValueInfo>());
    }
}
