// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Text.RegularExpressions;
using Google.Protobuf.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed class TerunProtobufEmitterTests
    {
        [Fact]
        public void ExplicitProtobufTopicEmitsDirectPublishAndInboundBranches()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_count",
                "System.Int32",
                "/phase175/count",
                10f,
                "Demo.Count",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.PublishAndSubscribe,
                encoding: "protobuf",
                protobufFieldNumber: 17,
                typeShape: TerunTypeShape.Canonical("int32"));

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "Counter", new[] { member });
            var expectedSchemaName = TerunProtobufContractBuilder.ResolveMessageFullName(
                "Demo.Count",
                "Demo.Counter",
                "/phase175/count");

            Assert.Contains("mgr.PublishProto(\"/phase175/count\", \"" + expectedSchemaName + "\"", source);
            Assert.Contains("__BuildTerunProtobuf_0", source);
            Assert.Contains("TerunInboundProtobuf.TryRead", source);
            Assert.DoesNotContain("TerunInboundJson.TryRead(payload, \"count\"", source);
        }

        [Fact]
        public void ExplicitProtobufTopicSinkFanoutUsesProtobufPayload()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_count",
                "System.Int32",
                "/phase175/sink-protobuf",
                10f,
                "Demo.Count",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.Publish,
                encoding: "protobuf",
                protobufFieldNumber: 17,
                typeShape: TerunTypeShape.Canonical("int32"));

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "Counter", new[] { member });

            Assert.Contains(
                "router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), TerunEncoding.Protobuf, nowNs, __BuildTerunProtobuf_0()",
                source,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), TerunEncoding.JSON",
                source,
                StringComparison.Ordinal);
        }

        [Fact]
        public void InheritedProtobufTopicSinkFanoutUsesTheSelectedWireEncoding()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_count",
                "System.Int32",
                "/phase175/inherited-sink",
                10f,
                "Demo.Count",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.Publish,
                encoding: "inherit",
                typeShape: TerunTypeShape.Canonical("int32"));

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "Counter", new[] { member });

            Assert.Contains(
                "if (__terunCaptureEncoding_0 == TerunEncoding.Protobuf)",
                source,
                StringComparison.Ordinal);
            Assert.Contains(
                "router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0), TerunEncoding.Protobuf, nowNs, __BuildTerunProtobuf_0()",
                source,
                StringComparison.Ordinal);
        }

        [Fact]
        public void TopicContractUsesTheGeneratedSchemaForProtobufWireViews()
        {
            var generatedSchema = TerunProtobufContractBuilder.ResolveMessageFullName(
                "Demo.Count",
                "Demo.Counter",
                "/phase175/contract-schema");
            var logical = new FoxTopicContract(
                "/phase175/contract-schema",
                "Demo.Count",
                "json",
                "Demo.Count",
                "fingerprint",
                FoxTopicVisibility.Exported,
                FoxTopicWriterPolicy.SingleWriter,
                generatedSchema);

            var wire = logical.ForWireEncoding(TerunEncoding.Protobuf);

            Assert.Equal("protobuf", wire.Encoding);
            Assert.Equal(generatedSchema, wire.SchemaName);
        }

        [Fact]
        public void ExplicitJsonTopicKeepsItsEstablishedGeneratedPath()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_count",
                "System.Int32",
                "/phase175/json_count",
                10f,
                "Demo.Count",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.PublishAndSubscribe,
                encoding: "json");

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "Counter", new[] { member });

            Assert.Contains("mgr.PublishJson(\"/phase175/json_count\", \"Demo.Count\"", source);
            Assert.Contains("TerunInboundJson.TryRead", source);
            Assert.DoesNotContain("mgr.PublishProto(\"/phase175/json_count\"", source);
        }

        [Fact]
        public void StreamInputDecodeFailuresReturnAdmissionCredit()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_count",
                "System.Int32",
                "/phase175/stream-input",
                10f,
                "Demo.Count",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.Subscribe,
                encoding: "protobuf",
                typeShape: TerunTypeShape.Canonical("int32"),
                isStream: true);

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "StreamInput", new[] { member });

            Assert.Contains("CancelAdmissionCredit()", source, StringComparison.Ordinal);
        }

        [Fact]
        public void PartialSchemaNameDeclarationsAreRejectedByEmitterSafetyNet()
        {
            var members = new[]
            {
                new FoxgloveSourceEmitter.TopicMember(
                    "_count",
                    "System.Int32",
                    "/phase175/partial_schema",
                    10f,
                    "Demo.Count",
                    (int)TerunPolicy.FixedRate,
                    0f,
                    encoding: "protobuf",
                    typeShape: TerunTypeShape.Canonical("int32")),
                new FoxgloveSourceEmitter.TopicMember(
                    "_enabled",
                    "System.Boolean",
                    "/phase175/partial_schema",
                    10f,
                    "",
                    (int)TerunPolicy.FixedRate,
                    0f,
                    encoding: "protobuf",
                    typeShape: TerunTypeShape.Canonical("bool"))
            };

            var error = Assert.Throws<InvalidOperationException>(() =>
                FoxgloveSourceEmitter.EmitClass(
                    "Demo",
                    "PartialSchemaTelemetry",
                    members));

            Assert.Contains("share one schema", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void InheritedTopicWithoutSchemaPublishesUsingItsDescriptorSchemaName()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_count",
                "System.Int32",
                "/phase175/implicit",
                10f,
                "",
                (int)TerunPolicy.FixedRate,
                0f,
                encoding: "inherit",
                typeShape: TerunTypeShape.Canonical("int32"));
            var expectedSchemaName = TerunProtobufContractBuilder.Build(
                new TerunProtobufContractInput(
                    "Demo.Counter",
                    "/phase175/implicit",
                    "",
                    new[] { new TerunProtobufFieldInput("count", "_count", "int32", false) }))
                .MessageFullName;

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "Counter", new[] { member });

            Assert.Contains(
                "mgr.PublishProto(\"/phase175/implicit\", \"" + expectedSchemaName + "\"",
                source);
            var expectedFieldNumber = TerunProtobufFieldNumber.Resolve(
                "Demo.Counter|/phase175/implicit|" + TerunContractIdentity.SchemaName(expectedSchemaName, "protobuf") + "|_count",
                0);
            Assert.Contains(
                "TerunProtobufWire.WriteInt32(__payload, " + expectedFieldNumber + ", __terunCapture_0_0)",
                source);
        }

        [Fact]
        public void ProtobufCollectionInputUsesTheDescriptorFieldNumber()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_samples",
                "int[]",
                "/phase175/samples",
                10f,
                "",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.Subscribe,
                encoding: "protobuf",
                typeShape: TerunTypeShape.Canonical("int32"));
            var expectedSchemaName = TerunProtobufContractBuilder.ResolveMessageFullName(
                "",
                "Demo.InputProbe",
                "/phase175/samples");
            var expectedFieldNumber = TerunProtobufFieldNumber.Resolve(
                "Demo.InputProbe|/phase175/samples|" + TerunContractIdentity.SchemaName(expectedSchemaName, "protobuf") + "|_samples",
                0);

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "InputProbe", new[] { member });

            Assert.Contains("if (__field.Number != " + expectedFieldNumber + ") continue;", source);
        }

        [Fact]
        public void NestedDtoAndRepeatedFieldsEmitTransactionalProtobufReader()
        {
            var pose = TerunTypeShape.Object(
                "Demo.Pose",
                new[]
                {
                    new TerunTypeField("position", "Position", TerunTypeShape.Canonical("unity.vector3.float32"))
                });
            var telemetry = TerunTypeShape.Object(
                "Demo.Telemetry",
                new[]
                {
                    new TerunTypeField("pose", "Pose", pose),
                    new TerunTypeField("samples", "Samples", TerunTypeShape.Canonical("float32"), repeated: true)
                });
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_telemetry", "Demo.Telemetry", "/phase175/telemetry", 10f, "Demo.Telemetry",
                (int)TerunPolicy.FixedRate, 0f,
                mode: (int)TerunFlow.Subscribe, encoding: "protobuf", typeShape: telemetry);

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "TelemetrySource", new[] { member });

            Assert.Contains("__TryReadTerunProtobufObject_0", source);
            Assert.Contains("TryReadRepeated", source);
            Assert.Contains("value = __value", source);
            Assert.DoesNotContain("not yet supported", source, System.StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void NullableValuesAreOmittedInsteadOfPassedToScalarProtobufWriters()
        {
            var rootNullable = new FoxgloveSourceEmitter.TopicMember(
                "_optionalCount", "System.Nullable<System.Int32>", "/phase175/optional", 10f, "Demo.Optional",
                (int)TerunPolicy.FixedRate, 0f,
                encoding: "protobuf", typeShape: TerunTypeShape.Canonical("int32"));
            var nested = TerunTypeShape.Object(
                "Demo.OptionalPayload",
                new[]
                {
                    new TerunTypeField(
                        "optionalCount",
                        "OptionalCount",
                        TerunTypeShape.Canonical("int32"),
                        isNullable: true),
                    new TerunTypeField(
                        "samples",
                        "Samples",
                        TerunTypeShape.Canonical("int32"),
                        repeated: true,
                        isNullable: true)
                });
            var nestedNullable = new FoxgloveSourceEmitter.TopicMember(
                "_payload", "Demo.OptionalPayload", "/phase175/optional-payload", 10f, "Demo.OptionalPayload",
                (int)TerunPolicy.FixedRate, 0f, encoding: "protobuf", typeShape: nested);

            var source = FoxgloveSourceEmitter.EmitClass("Demo", "NullableSource", new[] { rootNullable, nestedNullable });

            Assert.Contains("if (__terunCapture_0_0.HasValue)", source);
            Assert.Contains("WriteInt32(__payload", source);
            Assert.Contains(", __terunCapture_0_0.Value);", source);
            Assert.Contains("if (__value.OptionalCount.HasValue)", source);
            Assert.Contains(", __value.OptionalCount.Value);", source);
            Assert.Contains("if (__item.HasValue)", source);
            Assert.Contains(", __item.Value);", source);
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void SameObjectShapeWithDifferentNestedMetadataGetsDistinctMatchingWritersAndReaders()
        {
            var shape = TerunTypeShape.Object(
                "Demo.TaggedPayload",
                new[]
                {
                    new TerunTypeField(
                        "value",
                        "Value",
                        TerunTypeShape.Canonical("int32"))
                });
            var firstMetadata = TaggedMetadata(7);
            var secondMetadata = TaggedMetadata(11);
            var first = TaggedMember(
                "_first",
                "/phase185/tagged-first",
                "Demo.TaggedFirst",
                shape,
                firstMetadata);
            var second = TaggedMember(
                "_second",
                "/phase185/tagged-second",
                "Demo.TaggedSecond",
                shape,
                secondMetadata);

            var source = FoxgloveSourceEmitter.EmitClass(
                "Demo",
                "TaggedSource",
                new[] { first, second });

            Assert.Equal(
                2,
                System.Text.RegularExpressions.Regex.Matches(
                    source,
                    "private static void __WriteTerunProtobufObject_").Count);
            Assert.Contains("WriteInt32(__nested, 7,", source, StringComparison.Ordinal);
            Assert.Contains("WriteInt32(__nested, 11,", source, StringComparison.Ordinal);
            Assert.Contains("case 7:", source, StringComparison.Ordinal);
            Assert.Contains("case 11:", source, StringComparison.Ordinal);

            Assert.Equal(
                7,
                NestedDescriptorFieldNumber(
                    "/phase185/tagged-first",
                    "Demo.TaggedFirst",
                    shape,
                    firstMetadata));
            Assert.Equal(
                11,
                NestedDescriptorFieldNumber(
                    "/phase185/tagged-second",
                    "Demo.TaggedSecond",
                    shape,
                secondMetadata));
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void SameObjectTypeRequiredAndNullableFieldsShareOneProtobufMessageDefinition()
        {
            var nested = TerunTypeShape.Object(
                "Demo.ReusedSample",
                new[]
                {
                    new TerunTypeField(
                        "value",
                        "Value",
                        TerunTypeShape.Canonical("int32"))
                });
            var root = TerunTypeShape.Object(
                "Demo.ReusedEnvelope",
                new[]
                {
                    new TerunTypeField(
                        "required",
                        "Required",
                        nested),
                    new TerunTypeField(
                        "optional",
                        "Optional",
                        nested.WithNullable(),
                        isNullable: true)
                });

            var contract = TerunProtobufContractBuilder.Build(
                new TerunProtobufContractInput(
                    "Demo.ReusedSource",
                    "/phase185/reused-nullable",
                    "Demo.ReusedEnvelope",
                    new[]
                    {
                        new TerunProtobufFieldInput(
                            "value",
                            "_value",
                            "Demo.ReusedEnvelope",
                            false,
                            typeShape: root)
                    }));
            var descriptor = FileDescriptorSet.Parser.ParseFrom(
                contract.FileDescriptorSet);
            var file = Assert.Single(descriptor.File);
            var envelope = Assert.Single(
                file.MessageType,
                message => string.Equals(
                    message.Name,
                    "Demo_ReusedEnvelope",
                    StringComparison.Ordinal));

            Assert.Equal(
                envelope.Field[0].TypeName,
                envelope.Field[1].TypeName);
            Assert.Single(
                file.MessageType,
                message => string.Equals(
                    message.Name,
                    "Demo_ReusedSample",
                    StringComparison.Ordinal));
        }



        [Fact]
        [Trait("Phase", "185-A")]
        public void UnityObjectShapeKeepsCanonicalProtobufPublishCodec()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_position",
                "UnityEngine.Vector3",
                "/phase185/vector3",
                10f,
                "Demo.Vector3",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.Publish,
                encoding: "protobuf",
                protobufFieldNumber: 17,
                typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)));

            var source = FoxgloveSourceEmitter.EmitClass(
                "Demo",
                "VectorSource",
                new[] { member });

            Assert.Contains(
                "TerunProtobufWire.WriteVector3(__payload, 17, __terunCapture_0_0);",
                source,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "private static void __WriteTerunProtobufObject_",
                source,
                StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void UnityObjectShapeKeepsCanonicalProtobufInputCodec()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "_position",
                "UnityEngine.Vector3",
                "/phase185/vector3-input",
                10f,
                "Demo.Vector3",
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.Subscribe,
                encoding: "protobuf",
                protobufFieldNumber: 17,
                typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)));

            var source = FoxgloveSourceEmitter.EmitClass(
                "Demo",
                "VectorInput",
                new[] { member });

            Assert.Contains(
                "TerunInboundProtobuf.TryRead(payload, 17, out global::UnityEngine.Vector3 __value, out error)",
                source,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "private static bool __TryReadTerunProtobufObject_",
                source,
                StringComparison.Ordinal);
        }

        private static TerunProtobufMetadata TaggedMetadata(int nestedFieldNumber)
            => new TerunProtobufMetadata(
                17,
                new TerunProtobufTypeMetadata(
                    "Demo.TaggedPayload",
                    new[]
                    {
                        new TerunProtobufFieldMetadata(
                            "Value",
                            "value",
                            nestedFieldNumber)
                    }));

        private static FoxgloveSourceEmitter.TopicMember TaggedMember(
            string memberName,
            string topic,
            string schemaName,
            TerunTypeShape shape,
            TerunProtobufMetadata metadata)
            => new FoxgloveSourceEmitter.TopicMember(
                memberName,
                "Demo.TaggedPayload",
                topic,
                10f,
                schemaName,
                (int)TerunPolicy.FixedRate,
                0f,
                mode: (int)TerunFlow.PublishAndSubscribe,
                encoding: "protobuf",
                typeShape: shape,
                protobufMetadata: metadata);

        private static int NestedDescriptorFieldNumber(
            string topic,
            string schemaName,
            TerunTypeShape shape,
            TerunProtobufMetadata metadata)
        {
            var descriptor = FileDescriptorSet.Parser.ParseFrom(
                TerunProtobufContractBuilder.Build(
                    new TerunProtobufContractInput(
                        "Demo.TaggedSource",
                        topic,
                        schemaName,
                        new[]
                        {
                            new TerunProtobufFieldInput(
                                "payload",
                                "_payload",
                                "Demo.TaggedPayload",
                                false,
                                protobufFieldNumber: 17,
                                typeShape: shape,
                                protobufMetadata: metadata)
                        })).FileDescriptorSet);
            var nested = Assert.Single(
                Assert.Single(descriptor.File).MessageType,
                message => message.Name.EndsWith("TaggedPayload", StringComparison.Ordinal));
            return Assert.Single(nested.Field, field => field.Name == "value").Number;
        }

    }
}
