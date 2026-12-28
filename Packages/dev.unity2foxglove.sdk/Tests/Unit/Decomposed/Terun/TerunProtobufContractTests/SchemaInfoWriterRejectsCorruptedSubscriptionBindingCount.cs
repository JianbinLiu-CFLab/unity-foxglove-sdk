// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks deterministic Terun Protobuf contract metadata before live transport support.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Google.Protobuf.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunProtobufContractTests
    {
        [Fact]
        [Trait("Phase", "187")]
        public void SchemaInfoWriterRejectsCorruptedSubscriptionBindingCount()
        {
            var manifest = TerunManifestBuilder.Build(
                new[]
                {
                    new TerunManifestMember(
                        "Demo",
                        "InputPort",
                        "_value",
                        "field",
                        "System.Int32",
                        true,
                        false,
                        string.Empty,
                        "/phase187/input",
                        10f,
                        string.Empty,
                        (int)TerunPolicy.FixedRate,
                        0f,
                        flow: (int)TerunFlow.Subscribe,
                        generatesWebSocketCodec: false,
                        subscribeTransportId: "unity2foxglove.r2fu")
                },
                manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var generated = TerunSchemaInfoWriter.GenerateSource(manifest);
            var corrupted = generated.Replace(
                "public const int SubscriptionBindingCount = 1;",
                "public const int SubscriptionBindingCount = 0;",
                StringComparison.Ordinal);
            Assert.NotEqual(generated, corrupted);

            var verification = TerunSchemaInfoWriter.VerifyGeneratedInfo(
                manifest,
                corrupted);

            Assert.False(verification.IsValid);
            Assert.Contains("SubscriptionBindingCount mismatch.", verification.Errors);
        }

        [Fact]
        public void NestedDtoShapeContributesToProtobufContractHash()
        {
            var stringShape = TerunTypeShape.Object(
                "Demo.Telemetry",
                new[] { new TerunTypeField("value", "Value", TerunTypeShape.Canonical("string")) });
            var floatShape = TerunTypeShape.Object(
                "Demo.Telemetry",
                new[] { new TerunTypeField("value", "Value", TerunTypeShape.Canonical("float32")) });

            var first = BuildProtobufManifest(stringShape);
            var second = BuildProtobufManifest(floatShape);

            Assert.NotEqual(
                first.Sections.Terun.Types[0].Contracts[0].ContractHash,
                second.Sections.Terun.Types[0].Contracts[0].ContractHash);
        }

        [Fact]
        public void SchemaInfoWriterEmbedsNestedDtoDescriptorFromManifestShape()
        {
            var shape = TerunTypeShape.Object(
                "Demo.Telemetry",
                new[] { new TerunTypeField("value", "Value", TerunTypeShape.Canonical("string")) });
            var source = TerunSchemaInfoWriter.GenerateSource(BuildProtobufManifest(shape));
            var descriptorText = Regex.Match(source, "FromBase64String\\(\\\"(?<descriptor>[A-Za-z0-9+/=]+)\\\"\\)");

            Assert.True(descriptorText.Success);
            var descriptor = FileDescriptorSet.Parser.ParseFrom(Convert.FromBase64String(descriptorText.Groups["descriptor"].Value));
            Assert.Contains(Assert.Single(descriptor.File).MessageType, message => message.Name == "Demo_Telemetry");
        }

        [Fact]
        public void SchemaInfoRegistryRegistersGeneratedProtobufDescriptorBySchemaName()
        {
            var descriptor = TerunProtobufContractBuilder.Build(CreateContract()).FileDescriptorSet;
            var contract = new TerunSchemaContractInfo(
                "Demo.WireState",
                "/phase175/wire_state",
                "Demo.WireState",
                "protobuf",
                "contract",
                "binding",
                "policy",
                "FixedRate",
                10f,
                0f,
                new[] { new TerunSchemaFieldInfo("count", "_count", "field", "int32", false, false, false, 17) },
                protobufDescriptorSet: descriptor);
            var manifest = new TerunSchemaManifestInfo(
                1,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[] { new TerunSchemaTypeInfo("Demo.WireState", new[] { contract }) });
            var registry = new DefaultSchemaRegistry();

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(manifest);
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);

                Assert.True(registry.TryGetSchema("Demo.WireState", "protobuf", out var entry));
                Assert.Equal(descriptor, entry.RawContent);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void TopicSummariesKeepInheritPolicyWhenCodecVariantsUseDistinctSchemas()
        {
            var fields = new[] { new TerunSchemaFieldInfo("count", "_count", "field", "int32", false, false, false, 17) };
            var json = new TerunSchemaContractInfo(
                "Demo.Counter", "/phase175/implicit", string.Empty, "json",
                "json-contract", "json-binding", "policy", "FixedRate", 10f, 0f, fields);
            var protobuf = new TerunSchemaContractInfo(
                "Demo.Counter", "/phase175/implicit", "terun.Demo_Counter_a1b2c3d4", "protobuf",
                "protobuf-contract", "protobuf-binding", "policy", "FixedRate", 10f, 0f, fields,
                protobufDescriptorSet: new byte[] { 1 });
            var manifest = new TerunSchemaManifestInfo(
                1,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[] { new TerunSchemaTypeInfo("Demo.Counter", new[] { json, protobuf }) });

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(manifest);

                var summary = Assert.Single(TerunSchemaInfoRegistry.GetTopicSummaries(TerunEncoding.Protobuf));

                Assert.Equal((TerunEncoding)0, summary.DeclaredEncoding);
                Assert.Equal(TerunEncoding.Protobuf, summary.EffectiveEncoding);
                Assert.Equal(protobuf.SchemaName, summary.SchemaName);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void TopicSummariesResolveInheritedContractsAgainstTheirFlowDefaults()
        {
            var fields = new[] { new TerunSchemaFieldInfo("count", "_count", "field", "int32", false, false, false, 17) };
            var contracts = new[]
            {
                new TerunSchemaContractInfo("Demo.Output", "/phase176/output", string.Empty, "json", "json-output", "json-output", "policy", "FixedRate", 10f, 0f, fields, flow: "Publish"),
                new TerunSchemaContractInfo("Demo.Output", "/phase176/output", "terun.Demo_Output", "protobuf", "protobuf-output", "protobuf-output", "policy", "FixedRate", 10f, 0f, fields, flow: "Publish", protobufDescriptorSet: new byte[] { 1 }),
                new TerunSchemaContractInfo("Demo.Input", "/phase176/input", string.Empty, "json", "json-input", "json-input", "policy", "FixedRate", 10f, 0f, fields, flow: "Subscribe"),
                new TerunSchemaContractInfo("Demo.Input", "/phase176/input", "terun.Demo_Input", "protobuf", "protobuf-input", "protobuf-input", "policy", "FixedRate", 10f, 0f, fields, flow: "Subscribe", protobufDescriptorSet: new byte[] { 2 })
            };
            var manifest = new TerunSchemaManifestInfo(
                1,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[] { new TerunSchemaTypeInfo("Demo.Contracts", contracts) });

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(manifest);

                var summaries = TerunSchemaInfoRegistry.GetTopicSummaries(
                    TerunEncoding.Protobuf,
                    TerunEncoding.JSON);

                Assert.Collection(
                    summaries,
                    input =>
                    {
                        Assert.Equal("/phase176/input", input.Topic);
                        Assert.Equal(TerunEncoding.JSON, input.EffectiveEncoding);
                    },
                    output =>
                    {
                        Assert.Equal("/phase176/output", output.Topic);
                        Assert.Equal(TerunEncoding.Protobuf, output.EffectiveEncoding);
                    });
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void FullDuplexTopicSummariesResolvePublishAndSubscribeDirectionsIndependently()
        {
            var fields = new[]
            {
                new TerunSchemaFieldInfo(
                    "state",
                    "_state",
                    "field",
                    "int32",
                    false,
                    false,
                    typeShape: new TerunTypeShapeInfo(
                        TerunTypeShapeInfoKind.Canonical,
                        "int32",
                        "int32",
                        false,
                        TerunCollectionInfoKind.None,
                        null,
                        Array.Empty<TerunTypeFieldInfo>(),
                        Array.Empty<TerunEnumValueInfo>()))
            };
            var contracts = new[]
            {
                new TerunSchemaContractInfo(
                    "Demo.Duplex", "/phase185/duplex", string.Empty, "json",
                    "json", "json", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "PublishAndSubscribe", logicalSchemaName: "Demo.State"),
                new TerunSchemaContractInfo(
                    "Demo.Duplex", "/phase185/duplex", "Demo.State", "protobuf",
                    "protobuf", "protobuf", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "PublishAndSubscribe", protobufDescriptorSet: new byte[] { 1 },
                    logicalSchemaName: "Demo.State"),
                new TerunSchemaContractInfo(
                    "Demo.Duplex", "/phase185/duplex", string.Empty, "msgpack",
                    "msgpack", "msgpack", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "PublishAndSubscribe", logicalSchemaName: "Demo.State")
            };
            var manifest = new TerunSchemaManifestInfo(
                3,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[] { new TerunSchemaTypeInfo("Demo.Duplex", contracts) });

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(manifest);

                var summaries = TerunSchemaInfoRegistry.GetTopicSummaries(
                    TerunEncoding.MessagePack,
                    TerunEncoding.JSON);

                Assert.Collection(
                    summaries,
                    publish =>
                    {
                        Assert.Equal("Publish", publish.Direction);
                        Assert.Equal(TerunEncoding.MessagePack, publish.EffectiveEncoding);
                        Assert.Equal(string.Empty, publish.WireSchemaName);
                        Assert.Equal("Demo.State", publish.LogicalSchemaName);
                    },
                    subscribe =>
                    {
                        Assert.Equal("Subscribe", subscribe.Direction);
                        Assert.Equal(TerunEncoding.JSON, subscribe.EffectiveEncoding);
                        Assert.Equal("Demo.State", subscribe.LogicalSchemaName);
                    });
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void TopicSummaryPreservesUnavailableInheritedMessagePackReasonWithoutFallback()
        {
            var fields = new[]
            {
                new TerunSchemaFieldInfo("state", "_state", "field", "int32", false, false)
            };
            var contracts = new[]
            {
                new TerunSchemaContractInfo(
                    "Demo.Input", "/phase185/input", string.Empty, "json",
                    "json", "json", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "Subscribe", logicalSchemaName: "Demo.State"),
                new TerunSchemaContractInfo(
                    "Demo.Input", "/phase185/input", "Demo.State", "protobuf",
                    "protobuf", "protobuf", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "Subscribe", logicalSchemaName: "Demo.State"),
                new TerunSchemaContractInfo(
                    "Demo.Input", "/phase185/input", string.Empty, "msgpack",
                    "msgpack", "msgpack", "policy", "FixedRate", 10f, 0f, fields,
                    flow: "Subscribe",
                    logicalSchemaName: "Demo.State",
                    subscribeAvailable: false,
                    unavailableDiagnosticId: "TERUN618",
                    unavailableReason: "mixed ordinary/stream")
            };
            var manifest = new TerunSchemaManifestInfo(
                3,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[] { new TerunSchemaTypeInfo("Demo.Input", contracts) });

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(manifest);

                var summary = Assert.Single(TerunSchemaInfoRegistry.GetTopicSummaries(
                    TerunEncoding.Protobuf,
                    TerunEncoding.MessagePack));

                Assert.Equal(TerunEncoding.MessagePack, summary.EffectiveEncoding);
                Assert.False(summary.Available);
                Assert.Equal("TERUN618", summary.UnavailableDiagnosticId);
                Assert.DoesNotContain("protobuf", summary.UnavailableReason, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

    }
}
