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
        [Trait("Phase", "187-R2-E01-001")]
        public void ProtobufDescriptorRejectsEnumValueCollisionsAcrossTypes()
        {
            var first = TerunTypeShape.Enum(
                "Demo.FirstState",
                new[]
                {
                    new TerunEnumValue("first_none", 0),
                    new TerunEnumValue("ready", 1)
                });
            var second = TerunTypeShape.Enum(
                "Demo.SecondState",
                new[]
                {
                    new TerunEnumValue("second_none", 0),
                    new TerunEnumValue("ready", 1)
                });
            var contract = new TerunProtobufContractInput(
                "Demo.EnumSource",
                "/phase187/e01/enum-scope",
                "Demo.EnumEnvelope",
                new[]
                {
                    new TerunProtobufFieldInput(
                        "first",
                        "First",
                        first.TypeName,
                        false,
                        protobufFieldNumber: 1,
                        typeShape: first),
                    new TerunProtobufFieldInput(
                        "second",
                        "Second",
                        second.TypeName,
                        false,
                        protobufFieldNumber: 2,
                        typeShape: second)
                });

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunProtobufContractBuilder.Build(contract));
            Assert.Contains("enum", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ready", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        [Trait("Phase", "187-R2-E01-001")]
        public void ProtobufDescriptorUsesUniqueSyntheticEnumZeroNamesAcrossTypes()
        {
            var first = TerunTypeShape.Enum(
                "Demo.FirstState",
                new[] { new TerunEnumValue("ready", 1) });
            var second = TerunTypeShape.Enum(
                "Demo.SecondState",
                new[] { new TerunEnumValue("running", 1) });
            var contract = new TerunProtobufContractInput(
                "Demo.EnumSource",
                "/phase187/e01/enum-synthetic-scope",
                "Demo.EnumEnvelope",
                new[]
                {
                    new TerunProtobufFieldInput(
                        "first",
                        "First",
                        first.TypeName,
                        false,
                        protobufFieldNumber: 1,
                        typeShape: first),
                    new TerunProtobufFieldInput(
                        "second",
                        "Second",
                        second.TypeName,
                        false,
                        protobufFieldNumber: 2,
                        typeShape: second)
                });

            var descriptor = FileDescriptorSet.Parser.ParseFrom(
                TerunProtobufContractBuilder.Build(contract).FileDescriptorSet);
            var values = Assert.Single(descriptor.File).EnumType
                .Select(enumDescriptor => enumDescriptor.Value[0].Name)
                .ToArray();

            Assert.Equal(new[] { "UNSPECIFIED", "UNSPECIFIED_2" }, values);
        }

        [Fact]
        [Trait("Phase", "187-R2-E01-001")]
        public void ProtobufDescriptorSyntheticEnumZeroNamesAvoidFutureDeclaredValues()
        {
            var first = TerunTypeShape.Enum(
                "Demo.FirstState",
                new[] { new TerunEnumValue("UNSPECIFIED_2", 1) });
            var second = TerunTypeShape.Enum(
                "Demo.SecondState",
                new[] { new TerunEnumValue("UNSPECIFIED", 1) });
            var contract = new TerunProtobufContractInput(
                "Demo.EnumSource",
                "/phase187/e01/enum-synthetic-future",
                "Demo.EnumEnvelope",
                new[]
                {
                    new TerunProtobufFieldInput(
                        "a",
                        "A",
                        first.TypeName,
                        false,
                        protobufFieldNumber: 1,
                        typeShape: first),
                    new TerunProtobufFieldInput(
                        "b",
                        "B",
                        second.TypeName,
                        false,
                        protobufFieldNumber: 2,
                        typeShape: second)
                });

            var descriptor = FileDescriptorSet.Parser.ParseFrom(
                TerunProtobufContractBuilder.Build(contract).FileDescriptorSet);
            var values = Assert.Single(descriptor.File).EnumType
                .SelectMany(enumDescriptor => enumDescriptor.Value)
                .Where(value => value.Number == 0)
                .Select(value => value.Name)
                .ToArray();

            Assert.Equal(new[] { "UNSPECIFIED_3", "UNSPECIFIED_4" }, values);
        }

        [Fact]
        [Trait("Phase", "187-R2-E01-001")]
        public void ProtobufDescriptorSuffixesTypeBeforeFutureEnumValueCollision()
        {
            var objectShape = TerunTypeShape.Object(
                "Demo_Ready",
                Array.Empty<TerunTypeField>());
            var enumShape = TerunTypeShape.Enum(
                "Demo.Enum",
                new[] { new TerunEnumValue("Demo_Ready", 0) });
            var contract = new TerunProtobufContractInput(
                "Demo.Source",
                "/phase187/e01/type-value-order",
                "Demo.Envelope",
                new[]
                {
                    new TerunProtobufFieldInput(
                        "object",
                        "A",
                        objectShape.TypeName,
                        false,
                        protobufFieldNumber: 1,
                        typeShape: objectShape),
                    new TerunProtobufFieldInput(
                        "enum",
                        "B",
                        enumShape.TypeName,
                        false,
                        protobufFieldNumber: 2,
                        typeShape: enumShape)
                });

            var descriptor = FileDescriptorSet.Parser.ParseFrom(
                TerunProtobufContractBuilder.Build(contract).FileDescriptorSet);

            Assert.Contains(
                Assert.Single(descriptor.File).MessageType,
                message => message.Name == "Demo_Ready_2");
            Assert.Contains(
                Assert.Single(descriptor.File).EnumType,
                enumDescriptor => enumDescriptor.Value.Any(value => value.Name == "Demo_Ready"));
        }

        [Fact]
        public void NestedDtoFieldNumberCollisionNamesTheExplicitTagEscapeHatch()
        {
            var conflictingDto = TerunTypeShape.Object(
                "Demo.ConflictingDto",
                new[]
                {
                    new TerunTypeField("first", "First", TerunTypeShape.Canonical("int32")),
                    new TerunTypeField("second", "Second", TerunTypeShape.Canonical("int32"))
                });
            var protobufMetadata = new TerunProtobufMetadata(
                0,
                new TerunProtobufTypeMetadata(
                    "Demo.ConflictingDto",
                    new[]
                    {
                        new TerunProtobufFieldMetadata("First", "first", 7),
                        new TerunProtobufFieldMetadata("Second", "second", 7)
                    }));
            var contract = new TerunProtobufContractInput(
                "Demo.WireState",
                "/phase175/conflicting_dto",
                "Demo.WireState",
                new[]
                {
                    new TerunProtobufFieldInput(
                        "payload",
                        "_payload",
                        "Demo.ConflictingDto",
                        false,
                        typeShape: conflictingDto,
                        protobufMetadata: protobufMetadata)
                });

            var error = Assert.Throws<InvalidOperationException>(() => TerunProtobufContractBuilder.Build(contract));

            Assert.Contains("Demo.ConflictingDto", error.Message, StringComparison.Ordinal);
            Assert.Contains("ProtobufFieldNumber", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void ModelValidatorRejectsMixedWirePoliciesAndDuplicateExplicitTags()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "WireState", "_count", "field", "System.Int32", true, false, "",
                    "/phase175/wire_state", 10f, "", (int)TerunPolicy.FixedRate, 0f, "UnitTest", 0, "",
                    encoding: "json", protobufFieldNumber: 17),
                new TerunGenerationMember(
                    "Demo", "WireState", "_otherCount", "field", "System.Int32", true, false, "",
                    "/phase175/wire_state", 10f, "", (int)TerunPolicy.FixedRate, 0f, "UnitTest", 1, "",
                    encoding: "protobuf", protobufFieldNumber: 17)
            });

            var diagnostics = TerunGenerationModelValidator.Validate(model);

            Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "TERUN604");
            Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "TERUN605");
        }

        [Fact]
        public void ModelValidatorRejectsPartialSchemaNameDeclarationsDeterministically()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "WireState", "_count", "field", "System.Int32", true, false, "",
                    "/phase175/partial_schema", 10f, "Demo.WireState", (int)TerunPolicy.FixedRate, 0f,
                    "UnitTest", 0, "", encoding: "protobuf"),
                new TerunGenerationMember(
                    "Demo", "WireState", "_enabled", "field", "System.Boolean", true, false, "",
                    "/phase175/partial_schema", 10f, "", (int)TerunPolicy.FixedRate, 0f,
                    "UnitTest", 1, "", encoding: "protobuf")
            });

            var diagnostic = Assert.Single(
                TerunGenerationModelValidator.Validate(model),
                value => value.Id == "TERUN002");

            Assert.Equal(
                "Topic members must either all omit SchemaName or all declare the same SchemaName.",
                diagnostic.Message);
        }

        [Fact]
        public void ModelValidatorReportsOneDeterministicExplicitTagCollision()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "WireState", "_first", "field", "System.Int32", true, false, "",
                    "/phase175/duplicate", 10f, "", (int)TerunPolicy.FixedRate, 0f, "UnitTest", 0, "",
                    encoding: "protobuf", protobufFieldNumber: 17),
                new TerunGenerationMember(
                    "Demo", "WireState", "_second", "field", "System.Int32", true, false, "",
                    "/phase175/duplicate", 10f, "", (int)TerunPolicy.FixedRate, 0f, "UnitTest", 1, "",
                    encoding: "protobuf", protobufFieldNumber: 17)
            });

            var collision = Assert.Single(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN605");

            Assert.Equal(
                "Terun topic '/phase175/duplicate' has duplicate ProtobufFieldNumber 17.",
                collision.Message);
        }

        [Fact]
        public void SchemaInfoWriterEmbedsProtobufDescriptorSetForProtobufContracts()
        {
            var manifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo", "WireState", "_count", "field", "System.Int32", true, false, "",
                    "/phase175/wire_state", 10f, "Demo.WireState", (int)TerunPolicy.FixedRate, 0f,
                    encoding: 1, protobufFieldNumber: 17)
            });

            var source = TerunSchemaInfoWriter.GenerateSource(manifest);

            Assert.Contains("global::System.Convert.FromBase64String", source, StringComparison.Ordinal);
            Assert.Contains("ProtobufDescriptorSet", typeof(Unity.FoxgloveSDK.Components.TerunSchemaContractInfo).GetProperty("ProtobufDescriptorSet").Name, StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "186-A")]
        public void SchemaInfoWriterEmitsValidSyntaxAfterNeutralSubscriptionBindings()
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
                        "/phase186/input",
                        10f,
                        string.Empty,
                        (int)TerunPolicy.FixedRate,
                        0f,
                        flow: (int)TerunFlow.Subscribe,
                        generatesWebSocketCodec: false,
                        subscribeTransportId: "unity2foxglove.r2fu")
                },
                manifestVersion:
                    TerunManifestWriter.CurrentManifestVersion);

            var errors = CSharpSyntaxTree
                .ParseText(TerunSchemaInfoWriter.GenerateSource(manifest))
                .GetDiagnostics()
                .Where(diagnostic =>
                    diagnostic.Severity
                    == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                .ToArray();

            Assert.Empty(errors);
        }

    }
}
