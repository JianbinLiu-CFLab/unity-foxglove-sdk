// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun/Transport
// Purpose: Locks direction-specific transport IDs from the attribute to the generated manifest.

using System;
using System.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunTransportDeclarationTests
    {
        [Fact]
        public void AttributeUsesDirectionSpecificProviderIds()
        {
            var publishProperty = typeof(TerunAttribute).GetProperty("PublishTransportIds");
            var subscribeProperty = typeof(TerunAttribute).GetProperty("SubscribeTransportId");

            Assert.NotNull(publishProperty);
            Assert.Equal(typeof(string[]), publishProperty.PropertyType);
            Assert.NotNull(subscribeProperty);
            Assert.Equal(typeof(string), subscribeProperty.PropertyType);
        }

        [Fact]
        public void DeclarationRoutingIsDirectionLegalAndHashesCanonicalIds()
        {
            Assert.Throws<ArgumentException>(() => new TerunTransportDeclaration(
                TerunFlow.Publish,
                publishTransportIds: null,
                subscribeTransportId: FoxgloveWebSocketTransport.Id));
            Assert.Throws<ArgumentException>(() => new TerunTransportDeclaration(
                TerunFlow.Subscribe,
                publishTransportIds: new[] { FoxgloveWebSocketTransport.Id },
                subscribeTransportId: null));
            Assert.Throws<ArgumentException>(() => new TerunTransportDeclaration(
                TerunFlow.Publish,
                publishTransportIds: Array.Empty<string>(),
                subscribeTransportId: null));

            var inherited = new TerunTransportSelection(
                new[]
                {
                    "unity2foxglove.zeta",
                    FoxgloveWebSocketTransport.Id
                },
                subscriptionsEnabled: true,
                subscribeTransportId: FoxgloveWebSocketTransport.Id);
            var first = new TerunTransportDeclaration(
                    TerunFlow.PublishAndSubscribe,
                    publishTransportIds: new[]
                    {
                        "unity2foxglove.zeta",
                        FoxgloveWebSocketTransport.Id
                    },
                    subscribeTransportId: FoxgloveWebSocketTransport.Id)
                .Resolve(
                    inherited,
                    TerunEncoding.MessagePack,
                    TerunEncoding.Protobuf);
            var second = new TerunTransportDeclaration(
                    TerunFlow.PublishAndSubscribe,
                    publishTransportIds: new[]
                    {
                        FoxgloveWebSocketTransport.Id,
                        "unity2foxglove.zeta"
                    },
                    subscribeTransportId: FoxgloveWebSocketTransport.Id)
                .Resolve(
                    inherited,
                    TerunEncoding.MessagePack,
                    TerunEncoding.Protobuf);

            Assert.Equal(TerunEncoding.MessagePack, first.PublishEncoding);
            Assert.Equal(TerunEncoding.Protobuf, first.SubscribeEncoding);
            Assert.Equal(first.DeterministicHash, second.DeterministicHash);
            Assert.Equal(first.DeterministicKey, second.DeterministicKey);
        }

        [Fact]
        public void GenerationHostsPreserveCanonicalDirectionSpecificTransportIds()
        {
            var presence =
                TerunNamedArgumentPresence.PublishTransportIds
                | TerunNamedArgumentPresence.SubscribeTransportId;
            var publishIds = new[]
            {
                "unity2foxglove.zeta",
                FoxgloveWebSocketTransport.Id
            };
            var roslyn = TerunRoslynGenerationModelLowerer.Lower(new[]
            {
                new TerunRoslynGenerationMember(
                    "Demo",
                    "Source",
                    "Value",
                    "field",
                    "System.Int32",
                    "global::System.Int32",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/demo/value",
                    schemaName: "Demo.Value",
                    hz: 10f,
                    policy: (int)TerunPolicy.FixedRate,
                    tolerance: 0f,
                    rawMemberOrder: 1,
                    conditionalSymbols: "",
                    mode: (int)TerunFlow.PublishAndSubscribe,
                    publishTransportIds: publishIds,
                    subscribeTransportId: "unity2foxglove.alpha",
                    namedArgumentPresence: presence)
            });
            var reflection = TerunReflectionGenerationModelLowerer.Lower(new[]
            {
                new TerunReflectionGenerationMember(
                    "Demo",
                    "Source",
                    "Value",
                    "field",
                    "System.Int32",
                    "global::System.Int32",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/demo/value",
                    schemaName: "Demo.Value",
                    hz: 10f,
                    policy: (int)TerunPolicy.FixedRate,
                    tolerance: BitConverter.Int32BitsToSingle(int.MinValue),
                    rawMemberOrder: 1,
                    conditionalSymbols: "",
                    mode: (int)TerunFlow.PublishAndSubscribe,
                    publishTransportIds: publishIds.Reverse().ToArray(),
                    subscribeTransportId: "unity2foxglove.alpha",
                    namedArgumentPresence: presence)
            });

            var roslynMember = Assert.Single(Assert.Single(roslyn.Types).Members);
            var reflectionMember = Assert.Single(Assert.Single(reflection.Types).Members);
            Assert.Equal(
                new[]
                {
                    FoxgloveWebSocketTransport.Id,
                    "unity2foxglove.zeta"
                },
                roslynMember.PublishTransportIds);
            Assert.Equal(
                roslynMember.PublishTransportIds,
                reflectionMember.PublishTransportIds);
            Assert.Equal(
                "unity2foxglove.alpha",
                roslynMember.SubscribeTransportId);
            Assert.Equal(
                roslynMember.SubscribeTransportId,
                reflectionMember.SubscribeTransportId);
            var comparison =
                TerunGenerationDescriptorComparer.Compare(roslyn, reflection);
            Assert.True(
                comparison.IsSemanticEqual,
                string.Join(Environment.NewLine, comparison.SemanticDifferences));

            var json = TerunGenerationDescriptorJsonWriter.Write(roslyn);
            Assert.Contains("\"descriptorVersion\":6", json);
            Assert.Contains(
                "\"publishTransportIds\":[\"foxglove.websocket\",\"unity2foxglove.zeta\"]",
                json);
            Assert.Contains(
                "\"subscribeTransportId\":\"unity2foxglove.alpha\"",
                json);
            Assert.Contains(
                "\"explicitArguments\":\"PublishTransportIds,SubscribeTransportId\"",
                json);

            var roslynManifest = TerunManifestBuilder.Build(
                roslyn.Types.Single().Members
                    .Select(TerunManifestMember.FromGenerationMember)
                    .ToArray(),
                manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var reflectionManifest = TerunManifestBuilder.Build(
                reflection.Types.Single().Members
                    .Select(TerunManifestMember.FromGenerationMember)
                    .ToArray(),
                manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var external = new TerunManifestMember("Demo", "External", "Value", "field", "System.Int32",
                true, false, "", "/external", 10f, "", 1, 0f, flow: (int)TerunFlow.Subscribe,
                generatesWebSocketCodec: false, subscribeTransportId: "unity2foxglove.alpha");
            var externalManifest = TerunManifestBuilder.Build(new[] { external }, manifestVersion: 3);
            Assert.Empty(externalManifest.Sections.Terun.Types);
            Assert.Equal("unity2foxglove.alpha", Assert.Single(externalManifest.Sections.Subscriptions.Bindings).SubscribeTransportId);

            Assert.Throws<InvalidOperationException>(() =>
                TerunManifestBuilder.Build(new[] { TerunManifestMember.FromGenerationMember(roslynMember) }, manifestVersion: 2));
            foreach (var manifest in new[] { roslynManifest, reflectionManifest })
            {
                var binding = Assert.Single(manifest.Sections.Subscriptions.Bindings);
                Assert.Equal(roslynMember.PublishTransportIds, binding.PublishTransportIds);
                Assert.Equal("unity2foxglove.alpha", binding.SubscribeTransportId);
                using var document = System.Text.Json.JsonDocument.Parse(TerunManifestJsonWriter.WriteCanonical(manifest));
                var serialized = document.RootElement.GetProperty("sections").GetProperty("subscriptions")
                    .GetProperty("bindings")[0];
                Assert.Equal(roslynMember.PublishTransportIds,
                    serialized.GetProperty("publishTransportIds").EnumerateArray().Select(id => id.GetString()));
                Assert.Equal("unity2foxglove.alpha", serialized.GetProperty("subscribeTransportId").GetString());
            }

            var contract = Assert.Single(
                Assert.Single(roslynManifest.Sections.Terun.Types).Contracts,
                candidate =>
                    candidate.Encoding
                    == TerunGenerationDescriptorConstants.JsonEncoding);
            Assert.True(contract.IncludesTransportSelection);
            Assert.Equal(
                new[]
                {
                    FoxgloveWebSocketTransport.Id,
                    "unity2foxglove.zeta"
                },
                contract.PublishTransportIds);
            Assert.Equal(
                "unity2foxglove.alpha",
                contract.SubscribeTransportId);
            Assert.Equal(
                roslynManifest.GlobalManifestHash,
                reflectionManifest.GlobalManifestHash);
            var manifestJson =
                TerunManifestJsonWriter.WriteCanonical(roslynManifest);
            Assert.Contains(
                "\"publishTransportIds\":[\"foxglove.websocket\",\"unity2foxglove.zeta\"]",
                manifestJson);
            Assert.Contains(
                "\"subscribeTransportId\":\"unity2foxglove.alpha\"",
                manifestJson);
        }
    }
}
