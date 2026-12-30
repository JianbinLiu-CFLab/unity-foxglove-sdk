// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks the safe, directional subscription-contract catalog for the Terun Publish panel.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Google.Protobuf.Reflection;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunSubscriptionCatalogTests
    {
        [Fact]
        public void DisabledCatalogReturnsVersionAndNoContracts()
        {
            var response = TerunSubscriptionCatalog.BuildResponse(
                CreateManifest(),
                subscriptionsEnabled: false,
                TerunEncoding.Protobuf,
                TerunEncoding.JSON,
                subscriptionRateLimitHz: 0,
                requestedTopic: null,
                includeDescriptor: false);

            Assert.Equal(TerunSubscriptionCatalog.Version, response.Value<int>("version"));
            Assert.False(response.Value<bool>("subscriptionsEnabled"));
            Assert.Equal(1, response.Value<int>("subscriptionRateLimitHz"));
            Assert.Empty((JArray)response["contracts"]);
            Assert.Null(response["token"]);
            Assert.Null(response["clientId"]);
            Assert.Null(response["queueState"]);
            Assert.Null(response["maxPayloadBytes"]);
        }

        [Fact]
        public void CatalogUsesSubscriptionDefaultAndReturnsDescriptorOnlyOnDemand()
        {
            var response = TerunSubscriptionCatalog.BuildResponse(
                CreateManifest(),
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.JSON,
                subscriptionRateLimitHz: 12,
                requestedTopic: null,
                includeDescriptor: false);

            var contracts = (JArray)response["contracts"];
            var contract = Assert.Single(contracts);
            Assert.Equal("/phase176/input", contract.Value<string>("topic"));
            Assert.Equal("Subscribe", contract.Value<string>("flow"));
            Assert.Equal("json", contract.Value<string>("encoding"));
            Assert.Equal("json-input", contract.Value<string>("schemaName"));
            Assert.False(contract.Value<bool>("isStream"));
            Assert.Equal(1, contract.Value<int>("writableFieldCount"));
            Assert.Null(contract["fields"]);
            Assert.Null(contract["protobufDescriptorBase64"]);

            var descriptorResponse = TerunSubscriptionCatalog.BuildResponse(
                CreateManifest(),
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.Protobuf,
                subscriptionRateLimitHz: 12,
                requestedTopic: "/phase176/input",
                includeDescriptor: true);

            var protobufContract = Assert.Single((JArray)descriptorResponse["contracts"]);
            Assert.Equal("protobuf", protobufContract.Value<string>("encoding"));
            Assert.Single((JArray)protobufContract["fields"]);
            Assert.Equal(Convert.ToBase64String(new byte[] { 4, 5, 6 }), protobufContract.Value<string>("protobufDescriptorBase64"));
        }

        [Fact]
        public void ProtobufCatalogDoesNotAdvertiseUnsupportedObjectFieldsAsWritable()
        {
            var scalarShape = new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Canonical,
                "int32",
                "int32",
                false,
                TerunCollectionInfoKind.None,
                null,
                Array.Empty<TerunTypeFieldInfo>(),
                Array.Empty<TerunEnumValueInfo>(),
                canConstruct: true,
                isValueType: true);
            var objectShape = new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Object,
                "Demo.Payload",
                string.Empty,
                false,
                TerunCollectionInfoKind.None,
                null,
                new[]
                {
                    new TerunTypeFieldInfo(
                        "value",
                        "Value",
                        scalarShape)
                },
                Array.Empty<TerunEnumValueInfo>());
            var fields = new[]
            {
                new TerunSchemaFieldInfo(
                    "payload",
                    "_payload",
                    "field",
                    "Demo.Payload",
                    false,
                    false,
                    false,
                    1,
                    objectShape)
            };
            var manifest = new TerunSchemaManifestInfo(
                TerunManifestWriter.CurrentManifestVersion,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[]
                {
                    new TerunSchemaTypeInfo(
                        "Demo.Contracts",
                        new[]
                        {
                            new TerunSchemaContractInfo(
                                "Demo.Input",
                                "/phase292/object",
                                "Demo.Payload",
                                "protobuf",
                                "protobuf",
                                "protobuf",
                                "policy",
                                "FixedRate",
                                10f,
                                0f,
                                fields,
                                flow: "Subscribe",
                                protobufDescriptorSet: new byte[] { 1 },
                                logicalSchemaName: "Demo.Payload")
                        })
                },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    WebSocketBinding("Demo.Input", "_payload", "/phase292/object")
                });

            var response = TerunSubscriptionCatalog.BuildResponse(
                manifest,
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.Protobuf,
                subscriptionRateLimitHz: 60,
                requestedTopic: "/phase292/object",
                includeDescriptor: true);

            var contract = Assert.Single((JArray)response["contracts"]);
            Assert.False(contract.Value<bool>("subscribeAvailable"));
            Assert.Equal(
                "TERUN_PANEL_PROTOBUF_SHAPE",
                contract.Value<string>("unavailableDiagnosticId"));
            Assert.Contains(
                "does not support direct Protobuf publication",
                contract.Value<string>("unavailableReason"),
                StringComparison.Ordinal);
        }

        [Fact]
        public void ProtobufCatalogAcceptsEnumFieldsAsDirectlyWritable()
        {
            var enumShape = new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Enum,
                "Demo.Mode",
                "",
                false,
                TerunCollectionInfoKind.None,
                null,
                Array.Empty<TerunTypeFieldInfo>(),
                new[]
                {
                    new TerunEnumValueInfo("Unknown", 0),
                    new TerunEnumValueInfo("Active", 1)
                },
                canConstruct: true,
                isValueType: true);
            var fields = new[]
            {
                new TerunSchemaFieldInfo(
                    "mode",
                    "_mode",
                    "field",
                    "Demo.Mode",
                    false,
                    false,
                    false,
                    1,
                    enumShape)
            };
            var manifest = new TerunSchemaManifestInfo(
                TerunManifestWriter.CurrentManifestVersion,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[]
                {
                    new TerunSchemaTypeInfo(
                        "Demo.Contracts",
                        new[]
                        {
                            new TerunSchemaContractInfo(
                                "Demo.Input",
                                "/phase292/enum",
                                "Demo.Mode",
                                "protobuf",
                                "protobuf",
                                "protobuf",
                                "policy",
                                "FixedRate",
                                10f,
                                0f,
                                fields,
                                flow: "Subscribe",
                                protobufDescriptorSet: new byte[] { 1 },
                                logicalSchemaName: "Demo.Mode")
                        })
                },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    WebSocketBinding("Demo.Input", "_mode", "/phase292/enum")
                });

            var response = TerunSubscriptionCatalog.BuildResponse(
                manifest,
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.Protobuf,
                subscriptionRateLimitHz: 60,
                requestedTopic: "/phase292/enum",
                includeDescriptor: true);

            var contract = Assert.Single((JArray)response["contracts"]);
            Assert.True(contract.Value<bool>("subscribeAvailable"));
            Assert.Equal(string.Empty, contract.Value<string>("unavailableDiagnosticId"));
        }

        [Fact]
        public void CatalogIgnoresNativeOnlyBindingsWhenProjectingWebSocketContracts()
        {
            var fields = new[]
            {
                new TerunSchemaFieldInfo(
                    "value",
                    "_webValue",
                    "field",
                    "int32",
                    false,
                    false,
                    false,
                    1)
            };
            var manifest = new TerunSchemaManifestInfo(
                TerunManifestWriter.CurrentManifestVersion,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[]
                {
                    new TerunSchemaTypeInfo(
                        "Demo.Contracts",
                        new[]
                        {
                            new TerunSchemaContractInfo(
                                "Demo.Input",
                                "/phase294/mixed-provider",
                                "Demo.Input",
                                "protobuf",
                                "protobuf",
                                "protobuf",
                                "policy",
                                "FixedRate",
                                10f,
                                0f,
                                fields,
                                flow: "Subscribe",
                                protobufDescriptorSet: new byte[] { 1 },
                                logicalSchemaName: "Demo.Input")
                        })
                },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    WebSocketBinding(
                        "Demo.Input",
                        "_webValue",
                        "/phase294/mixed-provider"),
                    new TerunSchemaSubscriptionBindingInfo(
                        "Demo.Input",
                        "_nativeValue",
                        "/phase294/mixed-provider",
                        "Subscribe",
                        publishTransportIds: null,
                        subscribeTransportId: "unity2foxglove.r2fu",
                        reliability: "inherit",
                        durability: "inherit",
                        history: "inherit",
                        depth: 0,
                        supportsWebSocket: false)
                });

            var response = TerunSubscriptionCatalog.BuildResponse(
                manifest,
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.Protobuf,
                subscriptionRateLimitHz: 60,
                requestedTopic: "/phase294/mixed-provider",
                includeDescriptor: true);

            var contract = Assert.Single((JArray)response["contracts"]);
            Assert.True(contract.Value<bool>("subscribeAvailable"));
            Assert.Equal("protobuf", contract.Value<string>("encoding"));
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void MessagePackCatalogDetailIsSchemalessAndRetainsLogicalIdentity()
        {
            var scalarShape = new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Canonical,
                "float32",
                "float32",
                false,
                TerunCollectionInfoKind.None,
                null,
                Array.Empty<TerunTypeFieldInfo>(),
                Array.Empty<TerunEnumValueInfo>(),
                canConstruct: true,
                isValueType: true);
            var listShape = new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Collection,
                string.Empty,
                string.Empty,
                false,
                TerunCollectionInfoKind.List,
                scalarShape,
                Array.Empty<TerunTypeFieldInfo>(),
                Array.Empty<TerunEnumValueInfo>());
            var nestedObjectShape = new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Object,
                "Demo.NestedInput",
                string.Empty,
                false,
                TerunCollectionInfoKind.None,
                null,
                Array.Empty<TerunTypeFieldInfo>(),
                Array.Empty<TerunEnumValueInfo>(),
                canConstruct: false,
                isValueType: true);
            var objectShape = new TerunTypeShapeInfo(
                TerunTypeShapeInfoKind.Object,
                "Demo.Input",
                string.Empty,
                false,
                TerunCollectionInfoKind.None,
                null,
                new[]
                {
                    new TerunTypeFieldInfo(
                        "samples",
                        "Samples",
                        listShape,
                        repeated: true,
                        repeatedCollectionKind: TerunCollectionInfoKind.List),
                    new TerunTypeFieldInfo(
                        "nested",
                        "Nested",
                        nestedObjectShape)
                },
                Array.Empty<TerunEnumValueInfo>(),
                canConstruct: false);
            var schedule = new TerunNormalizedScheduleInfo(
                (int)TerunPolicy.Change,
                hasExplicitHz: true,
                hz: 10f,
                tolerance: 0.25f,
                onlyIf: "Enabled",
                conditionMemberKind: (int)TerunConditionMemberKind.Property);
            var fields = new[]
            {
                new TerunSchemaFieldInfo(
                    "requested",
                    "_requested",
                    "field",
                    "Demo.Input",
                    false,
                    false,
                    false,
                    0,
                    objectShape,
                    schedule)
            };
            var manifest = new TerunSchemaManifestInfo(
                TerunManifestWriter.CurrentManifestVersion,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[]
                {
                    new TerunSchemaTypeInfo("Demo.Contracts", new[]
                    {
                        new TerunSchemaContractInfo(
                            "Demo.Input", "/phase185/input", string.Empty, "msgpack",
                            string.Empty, "Demo.Input", "policy", "FixedRate", 10f, 0f, fields,
                            flow: "Subscribe")
                    })
                },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    WebSocketBinding("Demo.Input", "_requested", "/phase185/input")
                });

            var response = TerunSubscriptionCatalog.BuildResponse(
                manifest,
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.MessagePack,
                subscriptionRateLimitHz: 60,
                requestedTopic: "/phase185/input",
                includeDescriptor: true);

            var contract = Assert.Single((JArray)response["contracts"]);
            Assert.Equal("msgpack", contract.Value<string>("encoding"));
            Assert.Equal(string.Empty, contract.Value<string>("schemaName"));
            Assert.Equal("Demo.Input", contract.Value<string>("logicalSchemaName"));
            Assert.False(contract.Value<bool>("protobufDescriptorAvailable"));
            Assert.Null(contract["protobufDescriptorBase64"]);
            var field = Assert.Single((JArray)contract["fields"]);
            var typeShape = (JObject)field["typeShape"];
            Assert.Equal("Object", typeShape.Value<string>("kind"));
            Assert.Equal("Demo.Input", typeShape.Value<string>("typeName"));
            Assert.False(typeShape.Value<bool>("canConstruct"));
            Assert.False(typeShape.Value<bool>("isValueType"));
            var shapeFields = (JArray)typeShape["fields"];
            var samples = Assert.Single(
                shapeFields,
                candidate => ((JObject)candidate).Value<string>("jsonName") == "samples");
            Assert.Equal("Collection", samples["typeShape"].Value<string>("kind"));
            Assert.Equal("List", samples["typeShape"].Value<string>("collectionKind"));
            Assert.Equal(
                "Canonical",
                samples["typeShape"]["elementShape"].Value<string>("kind"));
            Assert.True(
                samples["typeShape"]["elementShape"].Value<bool>("canConstruct"));
            Assert.True(
                samples["typeShape"]["elementShape"].Value<bool>("isValueType"));
            var nested = Assert.Single(
                shapeFields,
                candidate => ((JObject)candidate).Value<string>("jsonName") == "nested");
            Assert.Equal("Object", nested["typeShape"].Value<string>("kind"));
            Assert.False(nested["typeShape"].Value<bool>("canConstruct"));
            Assert.True(nested["typeShape"].Value<bool>("isValueType"));
            var normalizedSchedule = (JObject)field["normalizedSchedule"];
            Assert.Equal((int)TerunPolicy.Change, normalizedSchedule.Value<int>("policy"));
            Assert.True(normalizedSchedule.Value<bool>("hasExplicitHz"));
            Assert.Equal(10f, normalizedSchedule.Value<float>("hz"));
            Assert.Equal("Enabled", normalizedSchedule.Value<string>("onlyIf"));
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void CatalogPreservesUnavailableSelectedMessagePackVariantWithoutCodecFallback()
        {
            var fields = new[]
            {
                new TerunSchemaFieldInfo(
                    "requested",
                    "_requested",
                    "field",
                    "int32",
                    false,
                    false)
            };
            var contracts = new[]
            {
                new TerunSchemaContractInfo(
                    "Demo.Input", "/phase185/unavailable", "Demo.Input", "protobuf",
                    "protobuf", "protobuf", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "Subscribe",
                    protobufDescriptorSet: new byte[] { 1, 2, 3 },
                    logicalSchemaName: "Demo.Input"),
                new TerunSchemaContractInfo(
                    "Demo.Input", "/phase185/unavailable", string.Empty, "msgpack",
                    "msgpack", "msgpack", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "Subscribe",
                    logicalSchemaName: "Demo.Input",
                    publishAvailable: false,
                    subscribeAvailable: false,
                    publishUnavailableDiagnosticId: "TERUN619",
                    publishUnavailableReason: "mixed publish schedule",
                    subscribeUnavailableDiagnosticId: "TERUN618",
                    subscribeUnavailableReason: "mixed ordinary/stream")
            };
            var manifest = new TerunSchemaManifestInfo(
                TerunManifestWriter.CurrentManifestVersion,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[] { new TerunSchemaTypeInfo("Demo.Contracts", contracts) },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    WebSocketBinding(
                        "Demo.Input",
                        "_requested",
                        "/phase185/unavailable")
                });

            var response = TerunSubscriptionCatalog.BuildResponse(
                manifest,
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.MessagePack,
                subscriptionRateLimitHz: 60,
                requestedTopic: "/phase185/unavailable",
                includeDescriptor: true);

            var contract = Assert.Single((JArray)response["contracts"]);
            Assert.Equal("msgpack", contract.Value<string>("encoding"));
            Assert.False(contract.Value<bool>("subscribeAvailable"));
            Assert.Equal("TERUN618", contract.Value<string>("unavailableDiagnosticId"));
            Assert.Equal(string.Empty, contract.Value<string>("wireSchemaName"));
            Assert.False(contract.Value<bool>("protobufDescriptorAvailable"));
            Assert.Null(contract["protobufDescriptorBase64"]);
        }

        [Theory]
        [InlineData(TerunFlow.Publish, 2, 1)]
        [InlineData(TerunFlow.Subscribe, 1, 2)]
        [Trait("Phase", "185-A")]
        public void MessagePackManifestSplitsAsymmetricDirectionsAndCatalogRemainsInputOnly(
            TerunFlow oneWayFlow,
            int expectedPublishFields,
            int expectedSubscribeFields)
        {
            var duplex = DirectionalMessagePackMember(
                "_shared",
                TerunFlow.PublishAndSubscribe);
            var oneWay = DirectionalMessagePackMember(
                oneWayFlow == TerunFlow.Publish ? "_outputOnly" : "_inputOnly",
                oneWayFlow);
            var canonical = TerunManifestBuilder.Build(
                new[] { duplex, oneWay },
                manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var reversed = TerunManifestBuilder.Build(
                new[] { oneWay, duplex },
                manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var contracts = Assert.Single(canonical.Sections.Terun.Types).Contracts;
            var reversedContracts = Assert.Single(reversed.Sections.Terun.Types).Contracts;

            var publish = Assert.Single(
                contracts,
                contract => contract.Encoding == "msgpack" && contract.Flow == "Publish");
            var subscribe = Assert.Single(
                contracts,
                contract => contract.Encoding == "msgpack" && contract.Flow == "Subscribe");

            Assert.Equal(expectedPublishFields, publish.Fields.Count);
            Assert.Equal(expectedSubscribeFields, subscribe.Fields.Count);
            Assert.True(publish.PublishAvailable);
            Assert.False(publish.SubscribeAvailable);
            Assert.False(subscribe.PublishAvailable);
            Assert.True(subscribe.SubscribeAvailable);
            Assert.NotEqual(publish.BindingHash, subscribe.BindingHash);
            Assert.Equal(
                contracts.Select(ContractIdentity),
                reversedContracts.Select(ContractIdentity));

            var runtimeManifest = ToRuntimeManifest(canonical);
            var response = TerunSubscriptionCatalog.BuildResponse(
                runtimeManifest,
                subscriptionsEnabled: true,
                TerunEncoding.MessagePack,
                TerunEncoding.MessagePack,
                subscriptionRateLimitHz: 60,
                requestedTopic: "/phase185/asymmetric",
                includeDescriptor: true);
            var catalogContract = Assert.Single((JArray)response["contracts"]);

            Assert.Equal("Subscribe", catalogContract.Value<string>("flow"));
            Assert.Equal(expectedSubscribeFields, catalogContract.Value<int>("writableFieldCount"));
            var catalogFields = ((JArray)catalogContract["fields"])
                .Select(field => field.Value<string>("name"))
                .ToArray();
            Assert.Contains("shared", catalogFields);
            Assert.DoesNotContain("outputOnly", catalogFields);
        }

    }
}
