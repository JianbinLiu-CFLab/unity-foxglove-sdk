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
        public void ReflectionLowererCarriesNestedDtoShapeIntoProtobufContract()
        {
            var reflected = new TerunCodeGenerator.MemberData(
                "_telemetry",
                typeof(ReflectionTelemetry),
                "field",
                "Demo",
                "WireState",
                "/phase175/wire_state",
                10f,
                "Demo.WireState",
                encoding: (int)TerunEncoding.Protobuf);
            var member = TerunReflectionGenerationModelLowerer.Lower(new[] { reflected.ToReflectionMember() })
                .Types[0]
                .Members[0];

            Assert.NotNull(member.TypeShape);
            var descriptor = FileDescriptorSet.Parser.ParseFrom(TerunProtobufContractBuilder.Build(
                new TerunProtobufContractInput(
                    member.DeclaringType,
                    member.Topic,
                    member.SchemaName,
                    new[]
                    {
                        new TerunProtobufFieldInput(
                            member.JsonFieldName,
                            member.MemberName,
                            member.CanonicalType,
                            member.IsArray,
                            0,
                            member.TypeShape,
                            member.ProtobufMetadata)
                    })).FileDescriptorSet);

            Assert.Contains(Assert.Single(descriptor.File).MessageType, message => message.Name.EndsWith("ReflectionTelemetry", StringComparison.Ordinal));
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void ExplicitMessagePackManifestNeverCarriesProtobufWireMetadata()
        {
            var shape = TerunReflectionTypeShapeBuilder.Build(typeof(ReflectionTelemetry));
            var manifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo", "WireState", "_telemetry", "field", "Demo.Telemetry", false, false, "",
                    "/phase185/messagepack", 10f, "Demo.Telemetry", (int)TerunPolicy.FixedRate, 0f,
                    encoding: (int)TerunEncoding.MessagePack,
                    typeShape: shape)
            });

            var contract = Assert.Single(Assert.Single(manifest.Sections.Terun.Types).Contracts);
            Assert.Equal("msgpack", contract.Encoding);
            Assert.Equal(string.Empty, contract.SchemaName);
            Assert.All(contract.Fields, field => Assert.Null(field.ProtobufMetadata));
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void ProtobufDescriptorSynthesizesZeroWithoutPollutingEncodingNeutralEnumShape()
        {
            var shape = TerunTypeShape.Enum(
                "Demo.NoZeroEnum",
                new[]
                {
                    new TerunEnumValue("First", 1),
                    new TerunEnumValue("Second", 2)
                });
            var contract = new TerunProtobufContractInput(
                "Demo.EnumSource",
                "/phase185/enum",
                "Demo.EnumEnvelope",
                new[]
                {
                    new TerunProtobufFieldInput(
                        "value",
                        "_value",
                        "Demo.NoZeroEnum",
                        false,
                        typeShape: shape)
                });

            var descriptor = FileDescriptorSet.Parser.ParseFrom(
                TerunProtobufContractBuilder.Build(contract).FileDescriptorSet);
            var protobufEnum = Assert.Single(Assert.Single(descriptor.File).EnumType);

            Assert.Equal(new[] { 1, 2 }, shape.EnumValues.Select(value => value.Number).ToArray());
            Assert.Equal(0, protobufEnum.Value[0].Number);
            Assert.Equal("UNSPECIFIED", protobufEnum.Value[0].Name);
            Assert.Equal(new[] { 1, 2 }, protobufEnum.Value.Skip(1).Select(value => value.Number).ToArray());
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void UnityObjectShapesKeepCanonicalProtobufDescriptors()
        {
            var cases = new[]
            {
                (Type: typeof(UnityEngine.Vector2), Message: "Unity_Vector2", Components: new[] { "x", "y" }),
                (Type: typeof(UnityEngine.Vector3), Message: "Unity_Vector3", Components: new[] { "x", "y", "z" }),
                (Type: typeof(UnityEngine.Quaternion), Message: "Unity_Quaternion", Components: new[] { "x", "y", "z", "w" }),
                (Type: typeof(UnityEngine.Color), Message: "Unity_Color", Components: new[] { "r", "g", "b", "a" })
            };

            foreach (var testCase in cases)
            {
                var shape = TerunReflectionTypeShapeBuilder.Build(testCase.Type);
                var contract = new TerunProtobufContractInput(
                    "Demo.UnityValueSource",
                    "/phase185/unity-value",
                    "Demo.UnityValueEnvelope",
                    new[]
                    {
                        new TerunProtobufFieldInput(
                            "value",
                            "_value",
                            shape.TypeName,
                            false,
                            protobufFieldNumber: 17,
                            typeShape: shape)
                    });

                var descriptor = FileDescriptorSet.Parser.ParseFrom(
                    TerunProtobufContractBuilder.Build(contract).FileDescriptorSet);
                var nested = Assert.Single(
                    Assert.Single(descriptor.File).MessageType,
                    message => message.Name == testCase.Message);

                Assert.Equal(
                    testCase.Components,
                    nested.Field.OrderBy(field => field.Number).Select(field => field.Name).ToArray());
                Assert.Equal(
                    Enumerable.Range(1, testCase.Components.Length),
                    nested.Field.OrderBy(field => field.Number).Select(field => field.Number));
            }
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void ReusedProtobufObjectTypeNameRejectsShapeDrift()
        {
            var first = TerunTypeShape.Object(
                "Demo.SharedPayload",
                new[]
                {
                    new TerunTypeField("value", "Value", TerunTypeShape.Canonical("int32"))
                });
            var conflicting = TerunTypeShape.Object(
                "Demo.SharedPayload",
                new[]
                {
                    new TerunTypeField("label", "Label", TerunTypeShape.Canonical("string"))
                });
            var contract = new TerunProtobufContractInput(
                "Demo.ShapeConflictSource",
                "/phase185/shape-conflict",
                "Demo.ShapeConflictEnvelope",
                new[]
                {
                    new TerunProtobufFieldInput("first", "_first", first.TypeName, false, 17, first),
                    new TerunProtobufFieldInput("second", "_second", conflicting.TypeName, false, 19, conflicting)
                });

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunProtobufContractBuilder.Build(contract));

            Assert.Contains("Demo.SharedPayload", error.Message, StringComparison.Ordinal);
            Assert.Contains("inconsistent", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void ReusedProtobufObjectTypeNameRejectsNestedTagDrift()
        {
            var shape = TerunTypeShape.Object(
                "Demo.SharedPayload",
                new[]
                {
                    new TerunTypeField("value", "Value", TerunTypeShape.Canonical("int32"))
                });
            var contract = new TerunProtobufContractInput(
                "Demo.MetadataConflictSource",
                "/phase185/metadata-conflict",
                "Demo.MetadataConflictEnvelope",
                new[]
                {
                    new TerunProtobufFieldInput(
                        "first",
                        "_first",
                        shape.TypeName,
                        false,
                        17,
                        shape,
                        new TerunProtobufMetadata(
                            17,
                            new TerunProtobufTypeMetadata(
                                shape.TypeName,
                                new[] { new TerunProtobufFieldMetadata("Value", "value", 7) }))),
                    new TerunProtobufFieldInput(
                        "second",
                        "_second",
                        shape.TypeName,
                        false,
                        19,
                        shape,
                        new TerunProtobufMetadata(
                            19,
                            new TerunProtobufTypeMetadata(
                                shape.TypeName,
                                new[] { new TerunProtobufFieldMetadata("Value", "value", 11) })))
                });

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunProtobufContractBuilder.Build(contract));

            Assert.Contains("Demo.SharedPayload", error.Message, StringComparison.Ordinal);
            Assert.Contains("inconsistent", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void ProtobufTagChangesDoNotAffectMessagePackHashButDoAffectProtobufDescriptor()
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
            var first = BuildInheritedTaggedManifest(shape, nestedFieldNumber: 7);
            var second = BuildInheritedTaggedManifest(shape, nestedFieldNumber: 11);
            var firstContracts = Assert.Single(first.Sections.Terun.Types).Contracts;
            var secondContracts = Assert.Single(second.Sections.Terun.Types).Contracts;
            var firstMessagePack = Assert.Single(firstContracts, contract => contract.Encoding == "msgpack");
            var secondMessagePack = Assert.Single(secondContracts, contract => contract.Encoding == "msgpack");
            var firstProtobuf = Assert.Single(firstContracts, contract => contract.Encoding == "protobuf");
            var secondProtobuf = Assert.Single(secondContracts, contract => contract.Encoding == "protobuf");

            Assert.Equal(firstMessagePack.ContractHash, secondMessagePack.ContractHash);
            Assert.All(firstMessagePack.Fields, field => Assert.Null(field.ProtobufMetadata));
            Assert.NotEqual(
                BuildDescriptor(firstProtobuf),
                BuildDescriptor(secondProtobuf));
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void MessagePackLogicalSchemaIdentityIsIndependentOfMemberDiscoveryOrder()
        {
            var alpha = MessagePackLogicalIdentityMember(
                "_alpha",
                "alpha",
                "Demo.Alpha");
            var beta = MessagePackLogicalIdentityMember(
                "_beta",
                "beta",
                "Demo.Beta");

            var forward = TerunManifestBuilder.Build(new[] { alpha, beta });
            var reverse = TerunManifestBuilder.Build(new[] { beta, alpha });
            var forwardContract = Assert.Single(
                Assert.Single(forward.Sections.Terun.Types).Contracts);
            var reverseContract = Assert.Single(
                Assert.Single(reverse.Sections.Terun.Types).Contracts);

            Assert.Equal("Demo.LogicalOwner", forwardContract.LogicalSchemaName);
            Assert.Equal(forwardContract.LogicalSchemaName, reverseContract.LogicalSchemaName);
            Assert.Equal(forwardContract.ContractHash, reverseContract.ContractHash);

            var oneExplicit = TerunManifestBuilder.Build(new[]
            {
                MessagePackLogicalIdentityMember("_alpha", "alpha", "Demo.Alpha"),
                MessagePackLogicalIdentityMember("_beta", "beta", string.Empty)
            });
            Assert.Equal(
                "Demo.Alpha",
                Assert.Single(Assert.Single(oneExplicit.Sections.Terun.Types).Contracts)
                    .LogicalSchemaName);
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void SchemaInfoWriterCarriesObjectConstructionCapabilityIntoGeneratedRuntimeShape()
        {
            var shape = TerunTypeShape.Object(
                "Demo.NoDefaultConstructor",
                Array.Empty<TerunTypeField>(),
                nullable: true,
                canConstruct: false);
            var manifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo",
                    "ConstructionSource",
                    "_value",
                    "field",
                    "Demo.NoDefaultConstructor",
                    false,
                    false,
                    string.Empty,
                    "/phase185/construction",
                    10f,
                    "Demo.NoDefaultConstructor",
                    (int)TerunPolicy.FixedRate,
                    0f,
                    flow: (int)TerunFlow.Subscribe,
                    encoding: (int)TerunEncoding.MessagePack,
                    typeShape: shape)
            }, manifestVersion: TerunManifestWriter.CurrentManifestVersion);

            var source = TerunSchemaInfoWriter.GenerateSource(manifest);
            var creation = Assert.Single(
                CSharpSyntaxTree.ParseText(source)
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>(),
                candidate =>
                    candidate.Type.ToString().EndsWith(
                        "TerunTypeShapeInfo",
                        StringComparison.Ordinal)
                    && candidate.ArgumentList.Arguments.Count > 1
                    && string.Equals(
                        candidate.ArgumentList.Arguments[1].Expression.ToString(),
                        "\"Demo.NoDefaultConstructor\"",
                        StringComparison.Ordinal));

            Assert.Equal(10, creation.ArgumentList.Arguments.Count);
            Assert.Equal("true", creation.ArgumentList.Arguments[3].Expression.ToString());
            Assert.Equal("false", creation.ArgumentList.Arguments[8].Expression.ToString());
            Assert.Equal("false", creation.ArgumentList.Arguments[9].Expression.ToString());
        }

        private static string ExtractAggregateSchemaName(string source)
        {
            var match = Regex.Match(
                source ?? string.Empty,
                @"\[TerunMessage\([^\]]*SchemaName\s*=\s*""(?<schema>[^""]+)""",
                RegexOptions.Singleline);
            Assert.True(match.Success, "Expected a TerunMessage SchemaName declaration.");
            return match.Groups["schema"].Value;
        }

        private static TerunProtobufContractInput CreateContract()
        {
            var fields = new List<TerunProtobufFieldInput>
            {
                new TerunProtobufFieldInput("count", "_count", "int32", false, protobufFieldNumber: 17),
                new TerunProtobufFieldInput("position", "_position", "unity.vector3.float32", false),
                new TerunProtobufFieldInput("samples", "_samples", "float32", true)
            };
            return new TerunProtobufContractInput(
                "Demo.WireState",
                "/phase175/wire_state",
                "Demo.WireState",
                fields);
        }

        private static TerunManifestMember MessagePackLogicalIdentityMember(
            string memberName,
            string jsonName,
            string schemaName)
            => new TerunManifestMember(
                "Demo",
                "LogicalOwner",
                memberName,
                "field",
                "System.Int32",
                true,
                false,
                string.Empty,
                "/phase185/logical-identity",
                10f,
                schemaName,
                (int)TerunPolicy.FixedRate,
                0f,
                jsonFieldName: jsonName,
                encoding: (int)TerunEncoding.MessagePack,
                typeShape: TerunTypeShape.Canonical("int32"));

        private static TerunCanonicalManifest BuildProtobufManifest(TerunTypeShape shape)
        {
            return TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo", "WireState", "_telemetry", "field", "Demo.Telemetry", false, false, "",
                    "/phase175/wire_state", 10f, "Demo.WireState", (int)TerunPolicy.FixedRate, 0f,
                    encoding: (int)TerunEncoding.Protobuf,
                    typeShape: shape)
            });
        }

        private static TerunCanonicalManifest BuildInheritedTaggedManifest(
            TerunTypeShape shape,
            int nestedFieldNumber)
        {
            return TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo",
                    "TaggedSource",
                    "_payload",
                    "field",
                    "Demo.TaggedPayload",
                    false,
                    false,
                    "",
                    "/phase185/tag-isolation",
                    10f,
                    "Demo.TaggedEnvelope",
                    (int)TerunPolicy.FixedRate,
                    0f,
                    encoding: 0,
                    typeShape: shape,
                    protobufMetadata: new TerunProtobufMetadata(
                        17,
                        new TerunProtobufTypeMetadata(
                            "Demo.TaggedPayload",
                            new[]
                            {
                                new TerunProtobufFieldMetadata(
                                    "Value",
                                    "value",
                                    nestedFieldNumber)
                            })))
            });
        }

        private static string BuildDescriptor(TerunManifestContract contract)
        {
            var input = new TerunProtobufContractInput(
                contract.DeclaringType,
                contract.Topic,
                contract.SchemaName,
                contract.Fields.Select(field => new TerunProtobufFieldInput(
                    field.JsonName,
                    field.MemberName,
                    field.Type,
                    field.Array,
                    typeShape: field.TypeShape,
                    protobufMetadata: field.ProtobufMetadata)).ToArray());
            return Convert.ToBase64String(
                TerunProtobufContractBuilder.Build(input).FileDescriptorSet);
        }

        private sealed class ReflectionTelemetry
        {
            public string Label { get; set; }
            public ReflectionPose Pose { get; set; }
            public float[] Samples { get; set; }
        }

        private sealed class ReflectionPose
        {
            public UnityEngine.Vector3 Position { get; set; }
        }
    }
}
