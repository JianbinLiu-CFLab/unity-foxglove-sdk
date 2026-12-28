// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks strict v6 descriptor provenance and the supported v4/v5 read paths.

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Phase", "185-A")]
    [Trait("Domain", "Terun")]
    public sealed class TerunGenerationDescriptorCompatibilityTests
    {
        [Fact]
        public void CurrentWriterUsesTheLockedV6PairAndSharedMessagePackSpelling()
        {
            Assert.Equal(6, TerunGenerationDescriptorConstants.DescriptorVersion);
            Assert.Equal("6.0.0", TerunGenerationDescriptorConstants.GeneratorVersion);

            var field = typeof(TerunGenerationDescriptorConstants).GetField("MessagePackEncoding");
            Assert.NotNull(field);
            Assert.Equal("msgpack", field.GetRawConstantValue());
        }

        [Fact]
        public void DescriptorCarriesRequiredV6ShapeAvailabilityScheduleAndTransportFields()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "State", "_value", "field", "System.Int32",
                    true, false, "", "/phase185/state", 10f, "Demo.State",
                    1, 0f, "UnitTest", 0, "",
                    encoding: "msgpack",
                    typeShape: TerunTypeShape.Canonical("int32"))
            });

            var json = TerunGenerationDescriptorJsonWriter.Write(model);

            Assert.Contains("\"typeShape\":", json, StringComparison.Ordinal);
            Assert.Contains("\"isValueType\":true", json, StringComparison.Ordinal);
            Assert.Contains("\"encodingVariants\":", json, StringComparison.Ordinal);
            Assert.Contains("\"normalizedSchedule\":", json, StringComparison.Ordinal);
            Assert.Contains("\"publishUnavailableDiagnosticId\":", json, StringComparison.Ordinal);
            Assert.Contains("\"subscribeUnavailableDiagnosticId\":", json, StringComparison.Ordinal);
            Assert.Contains("\"publishTransportIds\":null", json, StringComparison.Ordinal);
            Assert.Contains("\"subscribeTransportId\":null", json, StringComparison.Ordinal);
        }

        [Fact]
        public void StrictV6RejectsNullTypeShapeWhenMessagePackVariantIsPresent()
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            var member = (JObject)root["types"]![0]!["members"]![0]!;
            member["typeShape"] = JValue.CreateNull();

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));

            Assert.Contains("MessagePack", error.Message, StringComparison.Ordinal);
            Assert.Contains("typeShape", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void StrictV6RoundTripPreservesRecursiveShapeAvailabilityScheduleAndTransportSelection()
        {
            var typeShape = TerunTypeShape.Object(
                "Demo.State",
                new[]
                {
                    new TerunTypeField(
                        "mode",
                        "Mode",
                        TerunTypeShape.Enum(
                            "Demo.Mode",
                            new[]
                            {
                                new TerunEnumValue("UNSPECIFIED", 0),
                                new TerunEnumValue("ACTIVE", 7)
                            })),
                    new TerunTypeField(
                        "samples",
                        "Samples",
                        TerunTypeShape.Canonical("float32"),
                        repeated: true,
                        repeatedCollectionKind: TerunCollectionKind.List)
                },
                isValueType: true);
            var protobufMetadata = new TerunProtobufMetadata(
                5,
                new TerunProtobufTypeMetadata(
                    "Demo.State",
                    new[]
                    {
                        new TerunProtobufFieldMetadata("Mode", "mode", 5),
                        new TerunProtobufFieldMetadata("Samples", "samples", 9)
                    }));
            var variants = new[]
            {
                new TerunEncodingVariantAvailability(
                    "msgpack",
                    publishAvailable: false,
                    subscribeAvailable: false,
                    publishUnavailableDiagnosticId: "TERUN619",
                    publishUnavailableReason: "mixed publish schedule",
                    subscribeUnavailableDiagnosticId: "TERUN618",
                    subscribeUnavailableReason: "mixed stream topology")
            };
            var schedule = new TerunNormalizedScheduleTuple(
                (int)TerunPolicy.Change,
                hasExplicitHz: true,
                hz: 30f,
                tolerance: 0.25f,
                onlyIf: "IsReady",
                conditionMemberKind: TerunConditionMemberKind.Property);
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "State", "_value", "field", "Demo.State",
                    false, false, "", "/phase185/state", 30f, "Demo.State",
                    (int)TerunPolicy.Change, 0.25f, "UnitTest", 0, "",
                    onlyIf: "IsReady",
                    mode: (int)TerunFlow.PublishAndSubscribe,
                    encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                    protobufFieldNumber: 5,
                    typeShape: typeShape,
                    namedArgumentPresence:
                        TerunNamedArgumentPresence.Encoding
                        | TerunNamedArgumentPresence.Hz
                        | TerunNamedArgumentPresence.OnlyIf,
                    conditionMemberKind: TerunConditionMemberKind.Property,
                    encodingVariants: variants,
                    normalizedSchedule: schedule,
                    protobufMetadata: protobufMetadata,
                    publishTransportIds: new[]
                    {
                        "unity2foxglove.zeta",
                        "foxglove.websocket"
                    },
                    subscribeTransportId: "unity2foxglove.alpha")
            });

            var read = TerunGenerationDescriptorJsonReader.Read(
                TerunGenerationDescriptorJsonWriter.Write(model));
            var comparison = TerunGenerationDescriptorComparer.Compare(model, read);

            Assert.True(
                comparison.IsSemanticEqual,
                string.Join(Environment.NewLine, comparison.SemanticDifferences));
            Assert.True(
                comparison.IsProvenanceEqual,
                string.Join(Environment.NewLine, comparison.ProvenanceDifferences));
            var member = Assert.Single(Assert.Single(read.Types).Members);
            Assert.Equal(TerunTypeShapeKind.Object, member.TypeShape.Kind);
            Assert.True(member.TypeShape.IsValueType);
            Assert.Equal("ACTIVE", member.TypeShape.Fields[0].TypeShape.EnumValues[1].Name);
            var variant = Assert.Single(member.EncodingVariants);
            Assert.False(variant.PublishAvailable);
            Assert.False(variant.SubscribeAvailable);
            Assert.Equal("TERUN619", variant.PublishUnavailableDiagnosticId);
            Assert.Equal("TERUN618", variant.SubscribeUnavailableDiagnosticId);
            Assert.Equal(string.Empty, variant.UnavailableDiagnosticId);
            Assert.Equal(TerunConditionMemberKind.Property, member.NormalizedSchedule.ConditionMemberKind);
            Assert.Equal(
                new[] { "foxglove.websocket", "unity2foxglove.zeta" },
                member.PublishTransportIds);
            Assert.Equal("unity2foxglove.alpha", member.SubscribeTransportId);
        }

        [Fact]
        public void FrozenV5FixtureReadsWithoutInventingTransportSelection()
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            root["descriptorVersion"] = 5;
            root["generatorVersion"] = "5.0.0";
            var member = (JObject)root["types"]![0]!["members"]![0]!;
            member.Property("publishTransportIds")!.Remove();
            member.Property("subscribeTransportId")!.Remove();

            var model = TerunGenerationDescriptorJsonReader.Read(root.ToString());
            var read = Assert.Single(Assert.Single(model.Types).Members);

            Assert.Equal(5, model.DescriptorVersion);
            Assert.Equal("5.0.0", model.GeneratorVersion);
            Assert.Null(read.PublishTransportIds);
            Assert.Null(read.SubscribeTransportId);
        }

        [Fact]
        public void FrozenV4FixtureReadsWithoutInventingMessagePack()
        {
            const string fixture =
                "{\"descriptorVersion\":4,\"generatorVersion\":\"4.0.0\",\"types\":[{"
                + "\"namespace\":\"Demo\",\"className\":\"State\",\"members\":[{"
                + "\"memberName\":\"_value\",\"memberKind\":\"field\","
                + "\"rawTypeName\":\"System.Int32\",\"emissionTypeName\":\"System.Int32\","
                + "\"canonicalType\":\"int32\",\"isArray\":false,\"elementTypeName\":\"\","
                + "\"topic\":\"/phase185/legacy\",\"schemaName\":\"Demo.State\","
                + "\"encoding\":\"inherit\",\"source\":\"inherit\",\"targets\":\"inherit\","
                + "\"qosProfile\":\"inherit\",\"qosReliability\":\"inherit\","
                + "\"qosDurability\":\"inherit\",\"qosHistory\":\"inherit\",\"qosDepth\":0,"
                + "\"generatesWebSocketCodec\":true,\"generatesRos2NativeRegistration\":false,"
                + "\"ros2MessageShape\":null,\"ros2CustomDtoShape\":null,"
                + "\"hz\":10,\"policy\":\"FixedRate\",\"mode\":\"PublishAndSubscribe\","
                + "\"tolerance\":0,\"onlyIf\":\"\",\"onlyIfMemberKind\":\"None\","
                + "\"explicitArguments\":\"\",\"isAggregateMember\":false,\"isStream\":false,"
                + "\"protobufFieldNumber\":17,"
                + "\"jsonFieldName\":\"value\",\"hostKind\":\"Fixture\",\"rawMemberOrder\":0,"
                + "\"conditionalSymbols\":\"\"}]}]}";

            var model = TerunGenerationDescriptorJsonReader.Read(fixture);
            var member = Assert.Single(Assert.Single(model.Types).Members);

            Assert.Equal(4, model.DescriptorVersion);
            Assert.Equal("4.0.0", model.GeneratorVersion);
            Assert.Equal(
                new[] { "json", "protobuf" },
                member.EncodingVariants.Select(variant => variant.Encoding).ToArray());
            Assert.DoesNotContain(
                member.EncodingVariants,
                variant => string.Equals(variant.Encoding, "msgpack", StringComparison.Ordinal));
            Assert.Null(member.TypeShape);
            Assert.NotNull(member.ProtobufMetadata);
            Assert.Equal(17, member.ProtobufMetadata.FieldNumber);
        }

        [Theory]
        [InlineData("typeShape")]
        [InlineData("encodingVariants")]
        [InlineData("normalizedSchedule")]
        public void V6MissingRequiredMemberSemanticsFailsClosed(string propertyName)
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            ((JObject)root["types"]![0]!["members"]![0]!).Property(propertyName)!.Remove();

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));

            Assert.Contains(propertyName, error.Message, StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void V5MissingNestedValueTypeIdentityFailsClosed()
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            var shape = (JObject)root["types"]![0]!["members"]![0]!["typeShape"]!;
            shape.Property("isValueType")!.Remove();

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));

            Assert.Contains("isValueType", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void V5WrongNestedValueTypeIdentityTypeFailsClosed()
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            var shape = (JObject)root["types"]![0]!["members"]![0]!["typeShape"]!;
            shape["isValueType"] = "true";

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));

            Assert.Contains("isValueType", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void V5InconsistentNestedValueTypeIdentityFailsClosed()
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            var shape = (JObject)root["types"]![0]!["members"]![0]!["typeShape"]!;
            shape["isValueType"] = false;

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));

            Assert.Contains("isValueType", error.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("publishUnavailableDiagnosticId")]
        [InlineData("publishUnavailableReason")]
        [InlineData("subscribeUnavailableDiagnosticId")]
        [InlineData("subscribeUnavailableReason")]
        public void V6MissingDirectionSpecificAvailabilityFailsClosed(string propertyName)
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            var variant = (JObject)root["types"]![0]!["members"]![0]!["encodingVariants"]![0]!;
            variant.Property(propertyName)!.Remove();

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));

            Assert.Contains(propertyName, error.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(4, "5.0.0")]
        [InlineData(5, "4.0.0")]
        [InlineData(5, "6.0.0")]
        [InlineData(6, "5.0.0")]
        [InlineData(7, "7.0.0")]
        public void CrossPairedAndFutureDescriptorVersionsFailClosed(
            int descriptorVersion,
            string generatorVersion)
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            root["descriptorVersion"] = descriptorVersion;
            root["generatorVersion"] = generatorVersion;

            Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));
        }

        [Theory]
        [InlineData("publishTransportIds")]
        [InlineData("subscribeTransportId")]
        public void V6MissingTransportSelectionFailsClosed(string propertyName)
        {
            var root = JObject.Parse(CurrentDescriptorJson());
            ((JObject)root["types"]![0]!["members"]![0]!)
                .Property(propertyName)!
                .Remove();

            var error = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonReader.Read(root.ToString()));

            Assert.Contains(propertyName, error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void UnitProjectCompilesTheSingleRuntimeDescriptorReader()
        {
            var project = File.ReadAllText(Path.Combine(
                FindRepoRoot(),
                "Packages",
                "dev.unity2foxglove.sdk",
                "Tests",
                "Unit",
                "FoxgloveSdk.UnitTests.csproj"));

            Assert.Contains("../Runtime/TerunGenerationDescriptorJsonReader.cs", project.Replace('\\', '/'), StringComparison.Ordinal);
            Assert.NotNull(typeof(TerunGenerationModel).Assembly.GetType(
                "Unity.FoxgloveSDK.Tests.TerunGenerationDescriptorJsonReader"));
        }

        private static string FindRepoRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
                 directory != null;
                 directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "README.md"))
                    && Directory.Exists(Path.Combine(directory.FullName, "Packages", "dev.unity2foxglove.sdk")))
                {
                    return directory.FullName;
                }
            }

            throw new DirectoryNotFoundException("Could not locate the Unity2Foxglove repository root.");
        }

        private static string CurrentDescriptorJson()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "State", "_value", "field", "System.Int32",
                    true, false, "", "/phase185/state", 10f, "Demo.State",
                    (int)TerunPolicy.FixedRate, 0f, "UnitTest", 0, "",
                    encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                    typeShape: TerunTypeShape.Canonical("int32"))
            });
            return TerunGenerationDescriptorJsonWriter.Write(model);
        }
    }
}
