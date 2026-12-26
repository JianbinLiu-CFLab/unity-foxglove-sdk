// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunDeclarationModelTests
    {
        [Fact]
        public void SameTopicMembersMustShareProviderAndDeliveryAuthority()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class ConflictingTopicAuthority
    {
        [Terun(""/phase192/authority"",
            PublishTransportIds = new[] { ""unity2foxglove.alpha"" },
            Reliability = TerunDeliveryReliability.Reliable)]
        private int _first;

        [Terun(""/phase192/authority"",
            PublishTransportIds = new[] { ""unity2foxglove.beta"" },
            Reliability = TerunDeliveryReliability.BestEffort)]
        private int _second;
    }
}";

            var diagnostics = RunGenerator(source).Diagnostics;
            Assert.Contains(
                diagnostics,
                diagnostic => diagnostic.Id == "TERUN621");
            Assert.Contains(
                diagnostics,
                diagnostic => diagnostic.Id == "TERUN622");
        }

        [Fact]
        [Trait("Phase", "186-A")]
        public void TransportProviderSelectionFailsClosedForInvalidDirection()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class InvalidProviderDirection
    {
        [Terun(""/phase186/publish"",
            SubscribeTransportId = ""foxglove.websocket"")]
        private int _publish;

        [Terun(""/phase186/subscribe"",
            Mode = TerunFlow.Subscribe,
            PublishTransportIds = new[] { ""foxglove.websocket"" })]
        private int _subscribe;
    }
}";
            var diagnostics = RunGenerator(source).Diagnostics
                .Where(diagnostic => diagnostic.Id == "TERUN621")
                .ToArray();

            Assert.Equal(2, diagnostics.Length);
        }

        [Fact]
        [Trait("Phase", "186-A")]
        public void TransportNeutralSystemDefaultDeliveryAxesAreAccepted()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class SystemDefaultDelivery
    {
        [Terun(""/phase186/system-default"",
            Reliability = TerunDeliveryReliability.SystemDefault,
            Durability = TerunDeliveryDurability.SystemDefault,
            History = TerunDeliveryHistory.SystemDefault)]
        private int _value;
    }
}";

            Assert.DoesNotContain(
                RunGenerator(source).Diagnostics,
                diagnostic => diagnostic.Severity
                              == DiagnosticSeverity.Error);
        }

        [Fact]
        [Trait("Phase", "186-A")]
        public void InvalidTransportNeutralDeliveryAxisUsesPublicDiagnostic()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class InvalidDelivery
    {
        [Terun(""/phase186/invalid-delivery"",
            Reliability = (TerunDeliveryReliability)99)]
        private int _value;
    }
}";

            var diagnostic = Assert.Single(
                RunGenerator(source).Diagnostics,
                value => value.Severity
                         == DiagnosticSeverity.Error);
            Assert.Equal("TERUN622", diagnostic.Id);
        }

        [Fact]
        public void DescriptorJsonIncludesExplicitTerunFlow()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "CommandInput", "_incomingVelocity", "field", "UnityEngine.Vector3",
                    true, false, "", "/phase157/cmd_vel", 10f, "",
                    1, 0f, "UnitTest", 0, "",
                    mode: (int)TerunFlow.Subscribe)
            });

            var json = TerunGenerationDescriptorJsonWriter.Write(model);

            Assert.Contains("\"mode\":\"Subscribe\"", json, StringComparison.Ordinal);
        }

        [Fact]
        public void DescriptorComparerTreatsTerunFlowAsSemanticState()
        {
            var publish = ModelWithMode(TerunFlow.Publish);
            var subscribe = ModelWithMode(TerunFlow.Subscribe);

            var comparison = TerunGenerationDescriptorComparer.Compare(publish, subscribe);

            Assert.False(comparison.IsSemanticEqual);
            Assert.Contains(
                comparison.SemanticDifferences,
                difference => difference.Contains("mode", StringComparison.Ordinal));
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void DescriptorComparerTreatsValueTypeClassificationAsSemanticState()
        {
            TerunGenerationModel Build(bool isValueType)
                => TerunGenerationModel.FromMembers(new[]
                {
                    new TerunGenerationMember(
                        "Demo",
                        "ValueTypeProbe",
                        "_value",
                        "field",
                        "System.Int32",
                        isValueType,
                        false,
                        string.Empty,
                        "/phase185/value-type",
                        10f,
                        "Demo.Value",
                        (int)TerunPolicy.FixedRate,
                        0f,
                        "UnitTest",
                        0,
                        string.Empty)
                });

            var comparison = TerunGenerationDescriptorComparer.Compare(
                Build(isValueType: true),
                Build(isValueType: false));

            Assert.False(comparison.IsSemanticEqual);
            Assert.Contains(
                comparison.SemanticDifferences,
                difference => difference.Contains(
                    "isValueType",
                    StringComparison.Ordinal));
        }

        [Fact]
        [Trait("Phase", "184-E")]
        public void DescriptorWriterAndComparerPreserveStreamSemantics()
        {
            var streamMember = new TerunGenerationMember(
                "Demo", "StreamInput", "_samples", "field", "System.Int32",
                true, false, "", "/phase184/stream", 0f, "",
                1, 0f, "UnitTest", 0, "",
                mode: (int)TerunFlow.Subscribe,
                isStream: true);
            var stream = TerunGenerationModel.FromMembers(new[] { streamMember });
            var ordinary = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "StreamInput", "_samples", "field", "System.Int32",
                    true, false, "", "/phase184/stream", 0f, "",
                    1, 0f, "UnitTest", 0, "",
                    mode: (int)TerunFlow.Subscribe)
            });

            var json = TerunGenerationDescriptorJsonWriter.Write(stream);
            var comparison = TerunGenerationDescriptorComparer.Compare(stream, ordinary);
            using var descriptor = JsonDocument.Parse(json);
            var serializedMember = descriptor.RootElement
                .GetProperty("types")[0]
                .GetProperty("members")[0];

            Assert.Contains("\"isStream\":true", json, StringComparison.Ordinal);
            Assert.True(serializedMember.GetProperty("isStream").GetBoolean());
            Assert.False(comparison.IsSemanticEqual);
            Assert.Contains(
                comparison.SemanticDifferences,
                difference => difference.Contains("isStream", StringComparison.Ordinal));
        }



        [Fact]
        public void DescriptorComparerTreatsMatchingNanFloatsAsSameValue()
        {
            var compare = typeof(TerunGenerationDescriptorComparer).GetMethod(
                "CompareSemantic",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(string), typeof(string), typeof(float), typeof(float), typeof(List<string>) },
                null);
            Assert.NotNull(compare);
            var diffs = new List<string>();

            compare.Invoke(null, new object[] { "member", "rateHz", float.NaN, float.NaN, diffs });

            Assert.Empty(diffs);
        }

        [Fact]
        public void TerunJsonSchemaBuilderAcceptsDecimalFieldsAsNumbers()
        {
            var contract = new TerunSchemaContractInfo(
                "Demo.DecimalState",
                "/phase173/decimal",
                "",
                "json",
                "contract",
                "binding",
                "policy",
                "FixedRate",
                10f,
                0f,
                new[]
                {
                    new TerunSchemaFieldInfo("amount", "_amount", "field", "decimal", false, false)
                });

            var json = TerunJsonSchemaBuilder.Build(contract);

            Assert.Contains("\"amount\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", json, StringComparison.Ordinal);
        }

        [Fact]
        public void ManifestRecordsInboundFlowWithoutChangingDefaultCanonicalShape()
        {
            var publish = TerunManifestBuilder.Build(new[]
            {
                ManifestMember(TerunFlow.Publish)
            }, manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var subscribe = TerunManifestBuilder.Build(new[]
            {
                ManifestMember(TerunFlow.Subscribe)
            }, manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var publishAndSubscribe = TerunManifestBuilder.Build(new[]
            {
                ManifestMember(TerunFlow.PublishAndSubscribe)
            }, manifestVersion: TerunManifestWriter.CurrentManifestVersion);

            var publishJson = TerunManifestJsonWriter.WriteCanonical(publish);
            var subscribeJson = TerunManifestJsonWriter.WriteCanonical(subscribe);
            var publishAndSubscribeJson = TerunManifestJsonWriter.WriteCanonical(publishAndSubscribe);

            Assert.DoesNotContain("\"flow\"", publishJson, StringComparison.Ordinal);
            Assert.Contains("\"flow\":\"Subscribe\"", subscribeJson, StringComparison.Ordinal);
            Assert.Contains("\"flow\":\"PublishAndSubscribe\"", publishAndSubscribeJson, StringComparison.Ordinal);
            Assert.NotEqual(
                publish.Sections.Terun.Types[0].Contracts[0].ContractHash,
                subscribe.Sections.Terun.Types[0].Contracts[0].ContractHash);
            Assert.NotEqual(
                publish.Sections.Terun.Types[0].Contracts[0].ContractHash,
                publishAndSubscribe.Sections.Terun.Types[0].Contracts[0].ContractHash);
        }

        [Fact]
        public void ManifestExpandsInheritedWirePolicyIntoJsonAndProtobufContracts()
        {
            var manifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo",
                    "WireState",
                    "_count",
                    "field",
                    "System.Int32",
                    true,
                    false,
                    "",
                    "/phase175/wire_state",
                    10f,
                    "Demo.WireState",
                    1,
                    0f,
                    encoding: (int)(TerunEncoding)0,
                    protobufFieldNumber: 17)
            });

            var contracts = manifest.Sections.Terun.Types.Single().Contracts;

            Assert.Equal(
                new[] { "json", "msgpack", "protobuf" },
                contracts.Select(contract => contract.Encoding).OrderBy(encoding => encoding));
            Assert.Null(contracts.Single(contract => contract.Encoding == "json").Fields.Single().ProtobufMetadata);
            Assert.Null(contracts.Single(contract => contract.Encoding == "msgpack").Fields.Single().ProtobufMetadata);
            Assert.Equal(
                17,
                contracts.Single(contract => contract.Encoding == "protobuf")
                    .Fields.Single()
                    .ProtobufMetadata.FieldNumber);
        }

        [Fact]
        public void ManifestRejectsUnknownPolicy()
        {
            var member = new TerunManifestMember(
                "Demo",
                "CommandInput",
                "_incomingVelocity",
                "field",
                "UnityEngine.Vector3",
                true,
                false,
                "",
                "/phase157/cmd_vel",
                10f,
                "",
                99,
                0f);

            var ex = Assert.Throws<InvalidOperationException>(() => TerunManifestBuilder.Build(new[] { member }));

            Assert.Contains("Policy", ex.Message, StringComparison.Ordinal);
            Assert.Contains("FixedRate, Change, or Trigger", ex.Message, StringComparison.Ordinal);
        }

    }
}
