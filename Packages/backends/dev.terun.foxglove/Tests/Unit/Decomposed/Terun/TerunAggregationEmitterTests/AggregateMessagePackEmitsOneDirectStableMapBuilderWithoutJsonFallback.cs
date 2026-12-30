// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{

    [Collection("TerunSchemaRegistry")]
    public sealed partial class TerunAggregationEmitterTests
    {
        [Fact]
        [Trait("Phase", "185-B")]
        public void AggregateMessagePackEmitsOneDirectStableMapBuilderWithoutJsonFallback()
        {
            var type = new TerunGenerationType(
                "Demo",
                "MessagePackTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "MessagePackTelemetry", "_zeta", "field", "System.Double",
                        true, false, "", "/phase185/aggregate", 10f, "Demo.MessagePackTelemetry",
                        0, 0f, "UnitTest", 1, "",
                        isAggregateMember: true,
                        jsonFieldName: "zeta",
                        encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                        typeShape: TerunTypeShape.Canonical("float64")),
                    new TerunGenerationMember(
                        "Demo", "MessagePackTelemetry", "_alpha", "field", "System.Int32",
                        true, false, "", "/phase185/aggregate", 10f, "Demo.MessagePackTelemetry",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: true,
                        jsonFieldName: "alpha",
                        encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                        typeShape: TerunTypeShape.Canonical("int32"))
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("__BuildTerunMessagePack_0", source, StringComparison.Ordinal);
            Assert.Contains("FoxgloveMsgPackWriter", source, StringComparison.Ordinal);
            Assert.True(
                source.IndexOf("WriteString(\"alpha\")", StringComparison.Ordinal)
                < source.IndexOf("WriteString(\"zeta\")", StringComparison.Ordinal));
            Assert.DoesNotContain("__BuildTerunJson_0", source, StringComparison.Ordinal);
            Assert.DoesNotContain("JsonConvert", source, StringComparison.Ordinal);
        }

        [Fact]
        public void AggregateMemberEmitsExplicitJsonBytesWithoutDictionaryPayload()
        {
            var type = new TerunGenerationType(
                "Demo",
                "VehicleTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo",
                        "VehicleTelemetry",
                        "_speed",
                        "field",
                        "System.Single",
                        true,
                        false,
                        "",
                        "/phase154/vehicle",
                        10f,
                        "Demo.VehicleTelemetry",
                        0,
                        0f,
                        "UnitTest",
                        0,
                        "",
                        isAggregateMember: true,
                        jsonFieldName: "speed"),
                    new TerunGenerationMember(
                        "Demo",
                        "VehicleTelemetry",
                        "_enabled",
                        "field",
                        "System.Boolean",
                        true,
                        false,
                        "",
                        "/phase154/vehicle",
                        10f,
                        "Demo.VehicleTelemetry",
                        0,
                        0f,
                        "UnitTest",
                        1,
                        "",
                        isAggregateMember: true,
                        jsonFieldName: "enabled")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("PublishTerunJsonBytes", source, StringComparison.Ordinal);
            Assert.Contains("mgr.PublishTerunJsonBytes(\"/phase154/vehicle\", \"Demo.VehicleTelemetry\"", source, StringComparison.Ordinal);
            Assert.Contains("__WriteTerunJson_0", source, StringComparison.Ordinal);
            Assert.Contains("\\\"speed\\\"", source, StringComparison.Ordinal);
            Assert.Contains("\\\"enabled\\\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("mgr.PublishJson(\"/phase154/vehicle\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("new Dictionary<string, object>", source, StringComparison.Ordinal);
        }

        [Fact]
        public void AggregateMemberEmitsSinkFanoutSideChannelReusingExplicitJsonBytes()
        {
            var type = new TerunGenerationType(
                "Demo",
                "VehicleTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "VehicleTelemetry", "_speed", "field", "System.Single",
                        true, false, "", "/phase155/vehicle", 10f, "Demo.VehicleTelemetry",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: true, jsonFieldName: "speed")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("IFoxgloveTopicSinkSource", source, StringComparison.Ordinal);
            Assert.Contains("void IFoxgloveTopicSinkSource.FoxgloveLog_PublishToSinks(int topicIndex, TerunTopicSinkRouter router, ulong nowNs)", source, StringComparison.Ordinal);
            Assert.Contains("if (router == null || !router.HasSinks)", source, StringComparison.Ordinal);
            Assert.Contains("private byte[] __terunLastJson_0;", source, StringComparison.Ordinal);
            Assert.Contains("__terunLastJson_0 = __payload_0;", source, StringComparison.Ordinal);
            Assert.Contains("var __sink_0 = __terunLastJson_0 ?? __BuildTerunJson_0();", source, StringComparison.Ordinal);
            Assert.Contains("__terunLastJson_0 = null;", source, StringComparison.Ordinal);
            Assert.Contains("router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), TerunEncoding.JSON, nowNs, __sink_0,", source, StringComparison.Ordinal);
        }

        [Fact]
        public void AggregateMemberEmitsBusSideChannelReusingExplicitJsonBytes()
        {
            var type = new TerunGenerationType(
                "Demo",
                "VehicleTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "VehicleTelemetry", "_speed", "field", "System.Single",
                        true, false, "", "/phase173/bus", 10f, "Demo.VehicleTelemetry",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: true, jsonFieldName: "speed")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("var __payload_0 = __terunLastJson_0 ?? __BuildTerunJson_0();", source, StringComparison.Ordinal);
            Assert.Contains("bus.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), nowNs, in __payload_0,", source, StringComparison.Ordinal);
        }

        [Fact]
        public void LegacySingleFieldTopicEmitsSinkFanoutSideChannel()
        {
            var type = new TerunGenerationType(
                "Demo",
                "ScalarTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "ScalarTelemetry", "_status", "field", "System.String",
                        true, false, "", "/phase155/status", 10f, "foxglove.Log",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: false, jsonFieldName: "message")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("mgr.PublishJson(\"/phase155/status\", \"foxglove.Log\"", source, StringComparison.Ordinal);
            Assert.Contains("void IFoxgloveTopicSinkSource.FoxgloveLog_PublishToSinks(int topicIndex, TerunTopicSinkRouter router, ulong nowNs)", source, StringComparison.Ordinal);
            Assert.Contains("var __sink_0 = __BuildTerunJson_0();", source, StringComparison.Ordinal);
            Assert.Contains("router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), TerunEncoding.JSON, nowNs, __sink_0,", source, StringComparison.Ordinal);
            Assert.Contains("\\\"message\\\"", source, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(TerunGenerationDescriptorConstants.JsonEncoding)]
        [InlineData(TerunGenerationDescriptorConstants.ProtobufEncoding)]
        [InlineData(TerunGenerationDescriptorConstants.InheritEncoding)]
        [Trait("Phase", "185-F")]
        public void NonMessagePackSinkSideChannelAlwaysExcludesTargetSinks(
            string encoding)
        {
            var type = new TerunGenerationType(
                "Demo",
                "CompatibleSinkTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo",
                        "CompatibleSinkTelemetry",
                        "_value",
                        "field",
                        "System.Int32",
                        true,
                        false,
                        "",
                        "/phase185f/compatible-sink",
                        10f,
                        "Demo.CompatibleSink",
                        0,
                        0f,
                        "UnitTest",
                        0,
                        "",
                        jsonFieldName: "value",
                        encoding: encoding,
                        typeShape:
                            TerunTypeShape.Canonical("int32"))
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            if (encoding == TerunGenerationDescriptorConstants.ProtobufEncoding)
                Assert.Contains(
                    "router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), TerunEncoding.Protobuf, nowNs, __BuildTerunProtobuf_0()",
                    source,
                    StringComparison.Ordinal);
            else
                Assert.Contains(
                    "router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), TerunEncoding.JSON",
                    source,
                    StringComparison.Ordinal);
            Assert.DoesNotContain(
                "router.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0)",
                source,
                StringComparison.Ordinal);
        }

        [Fact]
        public void LegacyArrayFieldTopicEmitsJsonArrayForSinkFanout()
        {
            var type = new TerunGenerationType(
                "Demo",
                "ArrayTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "ArrayTelemetry", "_samples", "field", "System.Single[]",
                        true, false, "", "/phase155/array", 10f, "",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: false,
                        jsonFieldName: "samples",
                        encoding: TerunGenerationDescriptorConstants.JsonEncoding)
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("mgr.PublishJson(\"/phase155/array\", \"\"", source, StringComparison.Ordinal);
            Assert.Contains("var __sink_0 = __BuildTerunJson_0();", source, StringComparison.Ordinal);
            Assert.DoesNotContain("_samples == null ? null : _samples.ToString()", source, StringComparison.Ordinal);
            Assert.Contains("__json.Append('[');", source, StringComparison.Ordinal);
        }

        [Fact]
        public void LegacyStringSinkFanoutEscapesSurrogates()
        {
            var type = new TerunGenerationType(
                "Demo",
                "StringTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "StringTelemetry", "_text", "field", "System.String",
                        true, false, "", "/phase173/string", 10f, "",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: false, jsonFieldName: "text")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("global::System.Char.IsSurrogate(__c)", source, StringComparison.Ordinal);
        }

        [Fact]
        public void LegacyUnityVector4AndColor32EmitStructuredJsonForSinkFanout()
        {
            var type = new TerunGenerationType(
                "Demo",
                "UnityTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "UnityTelemetry", "_vector", "field", "UnityEngine.Vector4",
                        true, false, "", "/phase173/unity", 10f, "",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: false,
                        jsonFieldName: "vector",
                        encoding: TerunGenerationDescriptorConstants.JsonEncoding),
                    new TerunGenerationMember(
                        "Demo", "UnityTelemetry", "_color", "field", "UnityEngine.Color32",
                        true, false, "", "/phase173/unity", 10f, "",
                        0, 0f, "UnitTest", 1, "",
                        isAggregateMember: false,
                        jsonFieldName: "color",
                        encoding: TerunGenerationDescriptorConstants.JsonEncoding)
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("__terunCapture_0_1.w", source, StringComparison.Ordinal);
            Assert.Contains("((float)__terunCapture_0_0.r / 255f)", source, StringComparison.Ordinal);
        }

        [Fact]
        public void ArrayFieldContractFingerprintUsesElementCanonicalType()
        {
            var type = new TerunGenerationType(
                "Demo",
                "ArrayTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "ArrayTelemetry", "_samples", "field", "System.Single[]",
                        true, true, "System.Single", "/phase155/array", 10f, "",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: false, jsonFieldName: "samples")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains(
                "|field|json=7#samples",
                source,
                StringComparison.Ordinal);
            Assert.Contains(
                "|canonical=7#float32",
                source,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "|canonical=7#float[]",
                source,
                StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void ContractFingerprintTracksCompleteShapeButNotDiscoveryOrder()
        {
            var baselineEnum = TerunTypeShape.Enum(
                "Demo.Mode",
                new[]
                {
                    new TerunEnumValue("Idle", 0),
                    new TerunEnumValue("Active", 1)
                });
            var changedEnum = TerunTypeShape.Enum(
                "Demo.Mode",
                new[]
                {
                    new TerunEnumValue("Idle", 0),
                    new TerunEnumValue("Active", 2)
                });
            var value = new TerunTypeField(
                "value",
                "Value",
                TerunTypeShape.Canonical("int32"));
            var optional = new TerunTypeField(
                "optional",
                "Optional",
                TerunTypeShape.Canonical("int32"));
            var nullableOptional = new TerunTypeField(
                "optional",
                "Optional",
                TerunTypeShape.Canonical("int32", nullable: true),
                isNullable: true);
            var mode = new TerunTypeField("mode", "Mode", baselineEnum);
            var changedMode = new TerunTypeField(
                "mode",
                "Mode",
                changedEnum);
            var baseline = TerunTypeShape.Object(
                "Demo.Envelope",
                new[] { value, optional, mode });
            var reversedDiscovery = TerunTypeShape.Object(
                "Demo.Envelope",
                new[] { mode, optional, value });
            var nullableChanged = TerunTypeShape.Object(
                "Demo.Envelope",
                new[] { value, nullableOptional, mode });
            var enumChanged = TerunTypeShape.Object(
                "Demo.Envelope",
                new[] { value, optional, changedMode });

            string Fingerprint(TerunTypeShape shape)
            {
                var member = new FoxgloveSourceEmitter.TopicMember(
                    "_value",
                    "Demo.Envelope",
                    "/phase185f/contract",
                    10f,
                    "Demo.Envelope",
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    typeShape: shape);
                return TopicMetadataEmitter.Sha256Hex(
                    TopicMetadataEmitter.CanonicalTopicShape(
                        member.Topic,
                        member.SchemaName,
                        TerunGenerationDescriptorConstants.MessagePackEncoding,
                        new[] { member }));
            }

            Assert.Equal(
                Fingerprint(baseline),
                Fingerprint(reversedDiscovery));
            Assert.NotEqual(
                Fingerprint(baseline),
                Fingerprint(nullableChanged));
            Assert.NotEqual(
                Fingerprint(baseline),
                Fingerprint(enumChanged));

            var alpha = new FoxgloveSourceEmitter.TopicMember(
                "_alpha",
                "System.Int32",
                "/phase185f/top-level-order",
                10f,
                "Demo.TopLevel",
                policy: 1,
                tolerance: 0f,
                jsonFieldName: "alpha",
                canonicalType: "int32",
                encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                typeShape: TerunTypeShape.Canonical("int32"));
            var zeta = new FoxgloveSourceEmitter.TopicMember(
                "_zeta",
                "System.String",
                "/phase185f/top-level-order",
                10f,
                "Demo.TopLevel",
                policy: 1,
                tolerance: 0f,
                jsonFieldName: "zeta",
                canonicalType: "string",
                encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                typeShape: TerunTypeShape.Canonical("string"));

            var ordered = TopicMetadataEmitter.CanonicalTopicShape(
                alpha.Topic,
                alpha.SchemaName,
                alpha.Encoding,
                new[] { alpha, zeta });
            var reversed = TopicMetadataEmitter.CanonicalTopicShape(
                alpha.Topic,
                alpha.SchemaName,
                alpha.Encoding,
                new[] { zeta, alpha });

            Assert.Equal(ordered, reversed);
        }
    }
}
