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
        public void DeclarationResetJsonAndProtobufContractsKeepCanonicalGoldenIdentity()
        {
            var jsonManifest = TerunManifestBuilder.Build(
                new[]
                {
                    new TerunManifestMember(
                        "Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "",
                        "/phase112/battery", 10f, "", (int)TerunPolicy.Change, 0.001f,
                        encoding: (int)TerunEncoding.JSON)
                },
                manifestVersion: 1);
            var jsonContract = Assert.Single(Assert.Single(jsonManifest.Sections.Terun.Types).Contracts);

            Assert.Equal("3a171385ef84247fd8fc3fd37a49619155bec770691804c04d879f7e70cf5207", jsonContract.ContractHash);
            Assert.Equal("dd4037ff4397dca2231b374e9972cce8838883482d0ace1d422132193fdf9f52", jsonContract.BindingHash);
            Assert.Equal("86bde8645ea3d1246bb10dc5a648b52c2da83848b7c63e30931e30a9cdd4f20d", jsonContract.PolicyHash);
            Assert.Equal("262502c3999d4140c8b809fc0110ea5ea2fa4898702a117743140e672502fcef", jsonManifest.Sections.Terun.ManifestHash);

            var protobuf = TerunProtobufContractBuilder.Build(CreateContract());
            Assert.Equal(
                "CtYBChV0ZXJ1bi9XaXJlU3RhdGUucHJvdG8SBXRlcnVuInMKCVdpcmVTdGF0ZRIUCgVjb3VudBgRIAEoBVIFY291bnQSMwoIcG9zaXRpb24YzoKybiABKAsyFC50ZXJ1bi5Vbml0eV9WZWN0b3IzUghwb3NpdGlvbhIbCgdzYW1wbGVzGK/v7hIgAygCUgdzYW1wbGVzIjkKDVVuaXR5X1ZlY3RvcjMSDAoBeBgBIAEoAlIBeBIMCgF5GAIgASgCUgF5EgwKAXoYAyABKAJSAXpiBnByb3RvMw==",
                Convert.ToBase64String(protobuf.FileDescriptorSet));
            using var sha256 = SHA256.Create();
            Assert.Equal(
                "e9dca0be5c837eee3316ace6e8c3efdef713f40fbae505e9b6b3247662fbdd76",
                BitConverter.ToString(sha256.ComputeHash(protobuf.FileDescriptorSet)).Replace("-", string.Empty).ToLowerInvariant());

            var descriptor = FileDescriptorSet.Parser.ParseFrom(protobuf.FileDescriptorSet);
            var root = Assert.Single(Assert.Single(descriptor.File).MessageType, message => message.Name == "WireState");
            Assert.Equal(17, Assert.Single(root.Field, field => field.Name == "count").Number);
        }

        [Fact]
        public void CanonicalManifestExposesSeparateSubscriptionBindingSection()
        {
            Assert.Equal(4, TerunManifestWriter.CurrentManifestVersion);
            Assert.NotNull(typeof(TerunManifestSections).GetProperty("Subscriptions"));
            Assert.NotNull(typeof(TerunManifestMember).GetProperty("SubscribeTransportId"));
            Assert.NotNull(typeof(TerunManifestMember).GetProperty("PublishTransportIds"));
            Assert.NotNull(typeof(TerunManifestMember).GetProperty("GeneratesWebSocketCodec"));

            Assert.NotNull(typeof(TerunSchemaManifestInfo).GetProperty("SubscriptionBindings"));
            Assert.NotNull(typeof(TerunSchemaManifestInfo).Assembly.GetType(
                "Unity.FoxgloveSDK.Components.TerunSchemaSubscriptionBindingInfo"));

            var input = new TerunManifestMember(
                "Demo", "InputPort", "_value", "field", "System.Int32", true, false,
                string.Empty, "/input", 10f, string.Empty, (int)TerunPolicy.FixedRate, 0f,
                flow: (int)TerunFlow.Subscribe, generatesWebSocketCodec: false,
                subscribeTransportId: "unity2foxglove.r2fu");
            var manifest = TerunManifestBuilder.Build(new[] { input },
                manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var section = manifest.Sections.Subscriptions;
            Assert.Single(section.Bindings);
            var generated = TerunSchemaInfoWriter.GenerateSource(manifest);
            Assert.True(TerunSchemaInfoWriter.VerifyGeneratedInfo(manifest, generated).IsValid);

            var corrupted = generated.Replace(section.ManifestHash, "invalid", StringComparison.Ordinal);
            var verification = TerunSchemaInfoWriter.VerifyGeneratedInfo(manifest, corrupted);
            Assert.False(verification.IsValid);
            Assert.Equal("SubscriptionManifestHash mismatch.", Assert.Single(verification.Errors));

            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(System.IO.Path.PathSeparator)
                .Append(typeof(TerunSchemaSubscriptionBindingInfo).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(
                "SubscriptionBindings_" + Guid.NewGuid().ToString("N"),
                new[] { CSharpSyntaxTree.ParseText(generated) },
                references, new CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
            if (compilation.GetTypeByMetadataName("UnityEngine.RuntimeInitializeOnLoadMethodAttribute") == null)
            {
                compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(@"
namespace UnityEngine
{
    public enum RuntimeInitializeLoadType { BeforeSceneLoad }
    public sealed class RuntimeInitializeOnLoadMethodAttribute : System.Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { }
    }
}"));
            }

            using var image = new System.IO.MemoryStream();
            var result = compilation.Emit(image);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var info = System.Reflection.Assembly.Load(image.ToArray())
                .GetType("Unity.FoxgloveSDK.Generated.TerunSchemaInfo", throwOnError: true);
            var bindings = Assert.IsType<TerunSchemaSubscriptionBindingInfo[]>(info.GetField("SubscriptionBindings").GetValue(null));
            var binding = Assert.Single(bindings);
            Assert.Equal("_value", binding.MemberName);
            Assert.Equal("/input", binding.Topic);
            Assert.Equal("unity2foxglove.r2fu", binding.SubscribeTransportId);
        }



        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void LegacyManifestVersionsRemainAvailableForPublishOnlyHistory(int manifestVersion)
        {
            var publish = new TerunManifestMember(
                "Demo", "LegacyOutput", "_value", "field", "System.Int32", true, false, "",
                "/phase184/legacy-output", 10f, "", (int)TerunPolicy.FixedRate, 0f,
                flow: (int)TerunFlow.Publish,
                encoding: (int)TerunEncoding.JSON);

            var manifest = TerunManifestBuilder.Build(
                new[] { publish },
                manifestVersion: manifestVersion);

            Assert.Equal(manifestVersion, manifest.ManifestVersion);
            Assert.True(manifest.ManifestVersion < TerunManifestWriter.CurrentManifestVersion);
            Assert.Equal(1, manifest.Generator.MajorVersion);
            Assert.Empty(manifest.Sections.Subscriptions.Bindings);
        }

        [Fact]
        public void SubscriptionBindingSelectionUsesTheV3CapabilityGate()
        {
            var builderSource = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunManifest/TerunManifestBuilder.cs");
            var legacyV2 = TerunManifestBuilder.Build(
                Array.Empty<TerunManifestMember>(),
                manifestVersion: 2);

            Assert.DoesNotContain(
                "var subscriptionBindings = manifestVersion >= 2",
                builderSource,
                StringComparison.Ordinal);
            Assert.Empty(legacyV2.Sections.Subscriptions.Bindings);
            Assert.True(TerunManifestHasher.IsLowercaseSha256Hex(
                legacyV2.Sections.Subscriptions.ManifestHash));
        }





        [Fact]
        public void LegacyV1ManifestAndRuntimeDtoTreatMissingSubscriptionsAsEmpty()
        {
            var manifest = TerunManifestBuilder.Build(
                new[]
                {
                    new TerunManifestMember(
                        "Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "",
                        "/phase112/battery", 10f, "", (int)TerunPolicy.Change, 0.001f,
                        encoding: (int)TerunEncoding.JSON)
                },
                manifestVersion: 1);
            var canonical = TerunManifestJsonWriter.WriteCanonical(manifest);
            var legacyRuntimeDto = new TerunSchemaManifestInfo(
                1,
                "dev.unity2foxglove.sdk",
                "TerunSchemaManifestGenerator",
                1,
                manifest.GlobalManifestHash,
                manifest.Sections.Terun.ManifestHash,
                Array.Empty<TerunSchemaTypeInfo>());

            Assert.Empty(manifest.Sections.Subscriptions.Bindings);
            Assert.Equal(string.Empty, manifest.Sections.Subscriptions.ManifestHash);
            Assert.DoesNotContain("\"subscriptions\"", canonical, StringComparison.Ordinal);
            Assert.DoesNotContain("\"subscriptionManifestHash\"", canonical, StringComparison.Ordinal);
            Assert.Empty(legacyRuntimeDto.SubscriptionBindings);
            Assert.Equal(string.Empty, legacyRuntimeDto.SubscriptionManifestHash);
        }

        [Fact]
        public void StableIdentityProducesStableLegalFieldNumber()
        {
            var first = TerunProtobufFieldNumber.Resolve("Demo.WireState|/phase175/wire_state|_count", 0);
            var second = TerunProtobufFieldNumber.Resolve("Demo.WireState|/phase175/wire_state|_count", 0);

            Assert.Equal(first, second);
            Assert.InRange(first, 1, TerunProtobufFieldNumber.MaximumFieldNumber);
            Assert.False(TerunProtobufFieldNumber.IsReserved(first));
        }

        [Theory]
        [InlineData(19000)]
        [InlineData(536870912)]
        public void InvalidExplicitFieldNumberIsRejected(int fieldNumber)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                TerunProtobufFieldNumber.Resolve("Demo.WireState|/phase175/wire_state|_count", fieldNumber));
        }

        [Fact]
        public void AddingFieldDoesNotChangeExistingAutomaticTag()
        {
            var count = new TerunProtobufFieldInput("count", "_count", "int32", false);
            var original = TerunProtobufContractBuilder.Build(new TerunProtobufContractInput(
                "Demo.WireState",
                "/phase175/wire_state",
                "Demo.WireState",
                new[] { count }));
            var expanded = TerunProtobufContractBuilder.Build(new TerunProtobufContractInput(
                "Demo.WireState",
                "/phase175/wire_state",
                "Demo.WireState",
                new[] { count, new TerunProtobufFieldInput("label", "_label", "string", false) }));

            var originalMessage = Assert.Single(FileDescriptorSet.Parser.ParseFrom(original.FileDescriptorSet).File.Single().MessageType);
            var expandedMessage = Assert.Single(FileDescriptorSet.Parser.ParseFrom(expanded.FileDescriptorSet).File.Single().MessageType);

            Assert.Equal(
                originalMessage.Field.Single(field => field.Name == "count").Number,
                expandedMessage.Field.Single(field => field.Name == "count").Number);
        }

        [Fact]
        public void ContractBuilderEmitsDeterministicDescriptorWithVectorAndRepeatedFields()
        {
            var contract = CreateContract();

            var first = TerunProtobufContractBuilder.Build(contract);
            var second = TerunProtobufContractBuilder.Build(contract);
            var descriptor = FileDescriptorSet.Parser.ParseFrom(first.FileDescriptorSet);
            var message = Assert.Single(Assert.Single(descriptor.File).MessageType, candidate => candidate.Name == "WireState");

            Assert.Equal(first.FileDescriptorSet, second.FileDescriptorSet);
            Assert.Equal("WireState", message.Name);
            Assert.Contains(message.Field, field => field.Name == "count" && field.Number == 17);
            Assert.Contains(message.Field, field => field.Name == "position" && field.Type == FieldDescriptorProto.Types.Type.Message);
            Assert.Contains(message.Field, field => field.Name == "samples" && field.Label == FieldDescriptorProto.Types.Label.Repeated);
        }

        [Fact]
        public void ImplicitProtobufSchemaNamesAreStableAndUniquePerTopic()
        {
            var first = TerunProtobufContractBuilder.Build(new TerunProtobufContractInput(
                "Demo.Counter",
                "/phase175/first",
                "",
                new[] { new TerunProtobufFieldInput("count", "_count", "int32", false) }));
            var repeatedFirst = TerunProtobufContractBuilder.Build(new TerunProtobufContractInput(
                "Demo.Counter",
                "/phase175/first",
                "",
                new[] { new TerunProtobufFieldInput("count", "_count", "int32", false) }));
            var second = TerunProtobufContractBuilder.Build(new TerunProtobufContractInput(
                "Demo.Counter",
                "/phase175/second",
                "",
                new[] { new TerunProtobufFieldInput("count", "_count", "int32", false) }));

            Assert.Equal(first.MessageFullName, repeatedFirst.MessageFullName);
            Assert.NotEqual(first.MessageFullName, second.MessageFullName);
        }

        [Fact]
        [Trait("Phase", "186-H")]
        public void ShippedManualAggregateSchemasUseDistinctProtobufRegistrationKeys()
        {
            var phase154Source = TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase153and154ManualAcceptance.cs");
            var phase155Source = TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase155and156ManualAcceptance.cs");

            var phase154Schema = ExtractAggregateSchemaName(phase154Source);
            var phase155Schema = ExtractAggregateSchemaName(phase155Source);
            var phase154WireName = TerunProtobufContractBuilder.ResolveMessageFullName(
                phase154Schema,
                "Phase153and154ManualAcceptance",
                "/phase154/vehicle");
            var phase155WireName = TerunProtobufContractBuilder.ResolveMessageFullName(
                phase155Schema,
                "Phase155and156ManualAcceptance",
                "/phase155/vehicle");

            Assert.NotEqual(phase154WireName, phase155WireName);
        }

        [Fact]
        public void ManifestUsesTheDescriptorSchemaNameForImplicitProtobufContracts()
        {
            var manifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo", "Counter", "_count", "field", "System.Int32", true, false, "",
                    "/phase175/implicit", 10f, "", (int)TerunPolicy.FixedRate, 0f,
                    encoding: 0, protobufFieldNumber: 17)
            });
            var protobufContract = Assert.Single(
                manifest.Sections.Terun.Types.Single().Contracts,
                contract => contract.Encoding == "protobuf");
            var expectedSchemaName = TerunProtobufContractBuilder.Build(new TerunProtobufContractInput(
                protobufContract.DeclaringType,
                protobufContract.Topic,
                protobufContract.SchemaName,
                protobufContract.Fields.Select(field => new TerunProtobufFieldInput(
                    field.JsonName,
                    field.MemberName,
                    field.Type,
                    field.Array,
                    0,
                    field.TypeShape,
                    field.ProtobufMetadata)).ToList()))
                .MessageFullName;

            Assert.Equal(expectedSchemaName, protobufContract.SchemaName);
        }

        [Fact]
        public void ContractBuilderEmitsNestedDtoGraphWithoutJsonFallback()
        {
            var pose = TerunTypeShape.Object(
                "Demo.Pose",
                new[]
                {
                    new TerunTypeField("position", "position", TerunTypeShape.Canonical("unity.vector3.float32"))
                });
            var telemetry = TerunTypeShape.Object(
                "Demo.VehicleTelemetry",
                new[]
                {
                    new TerunTypeField("label", "label", TerunTypeShape.Canonical("string")),
                    new TerunTypeField("pose", "pose", pose),
                    new TerunTypeField("samples", "samples", TerunTypeShape.Canonical("float32"), repeated: true)
                });
            var contract = new TerunProtobufContractInput(
                "Demo.WireState",
                "/phase175/wire_state",
                "Demo.WireState",
                new[] { new TerunProtobufFieldInput("telemetry", "_telemetry", "Demo.VehicleTelemetry", false, typeShape: telemetry) });

            var descriptor = FileDescriptorSet.Parser.ParseFrom(TerunProtobufContractBuilder.Build(contract).FileDescriptorSet);
            var messages = Assert.Single(descriptor.File).MessageType;
            var root = Assert.Single(messages, message => message.Name == "WireState");
            var dto = Assert.Single(messages, message => message.Name == "Demo_VehicleTelemetry");
            var poseMessage = Assert.Single(messages, message => message.Name == "Demo_Pose");

            Assert.Contains(root.Field, field => field.Name == "telemetry" && field.Type == FieldDescriptorProto.Types.Type.Message);
            Assert.Contains(dto.Field, field => field.Name == "pose" && field.TypeName.EndsWith(".Demo_Pose", StringComparison.Ordinal));
            Assert.Contains(dto.Field, field => field.Name == "samples" && field.Label == FieldDescriptorProto.Types.Label.Repeated);
            Assert.Contains(poseMessage.Field, field => field.Name == "position" && field.Type == FieldDescriptorProto.Types.Type.Message);
        }

        [Fact]
        [Trait("Phase", "187-R2-E01-001")]
        public void ProtobufDescriptorRejectsInvalidNormalizedIdentifiers()
        {
            var collision = new TerunProtobufContractInput(
                "Demo.InvalidNames",
                "/phase187/e01/collision",
                "Demo.InvalidNames",
                new[]
                {
                    new TerunProtobufFieldInput("a-b", "First", "int32", false),
                    new TerunProtobufFieldInput("a_b", "Second", "int32", false)
                });

            var collisionError = Assert.Throws<InvalidOperationException>(
                () => TerunProtobufContractBuilder.Build(collision));
            Assert.Contains("identifier", collisionError.Message, StringComparison.OrdinalIgnoreCase);

            var nonAscii = new TerunProtobufContractInput(
                "Demo.InvalidNames",
                "/phase187/e01/non-ascii",
                "Demo.InvalidNames",
                new[]
                {
                    new TerunProtobufFieldInput("温度", "Temperature", "float32", false)
                });

            var nonAsciiError = Assert.Throws<InvalidOperationException>(
                () => TerunProtobufContractBuilder.Build(nonAscii));
            Assert.Contains("ASCII", nonAsciiError.Message, StringComparison.OrdinalIgnoreCase);
        }

    }
}
