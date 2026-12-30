// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunDescriptorContractTests
    {
        /// <summary>Descriptor semantic fields round-trip, drift detection fires on every field, schema registration isolates invalid contracts/throwing observers, and channel conflicts preserve prior entries.</summary>
        [Fact]
        public void DescriptorDriftSchemaObserverIsolationChannelConflictsAndEscapingHold()
        {
            var model = Model(Member("value", "/test/descriptor", "float", onlyIf: "isReady", isAggregateMember: true, jsonFieldName: "renamedValue", isStream: true));
            var json = TerunGenerationDescriptorJsonWriter.Write(model);
            var memberJson = (JObject)JObject.Parse(json)["types"][0]["members"][0];
            var reread = TerunGenerationDescriptorJsonReader.Read(json);
            var rereadMember = reread.Types[0].Members[0];

            Assert.Equal("isReady", memberJson.Value<string>("onlyIf"));
            Assert.Equal("Unresolved", memberJson.Value<string>("onlyIfMemberKind"));
            Assert.True(memberJson.Value<bool>("isAggregateMember"));
            Assert.True(memberJson.Value<bool>("isStream"));
            Assert.Equal("renamedValue", memberJson.Value<string>("jsonFieldName"));
            Assert.Equal("isReady", rereadMember.OnlyIf);
            Assert.Equal(TerunConditionMemberKind.Unresolved, rereadMember.ConditionMemberKind);
            Assert.True(rereadMember.IsAggregateMember);
            Assert.True(rereadMember.IsStream);
            Assert.Equal("renamedValue", rereadMember.JsonFieldName);
            Assert.True(TerunGenerationDescriptorComparer.Compare(model, reread).IsSemanticEqual);

            var left = Model(Member("value", "/test/descriptor", "float", onlyIf: "ready"));
            Assert.False(TerunGenerationDescriptorComparer.Compare(left, Model(Member("value", "/test/descriptor", "float", onlyIf: "other"))).IsSemanticEqual);
            Assert.False(TerunGenerationDescriptorComparer.Compare(left, Model(Member("value", "/test/descriptor", "float", onlyIf: "ready", conditionMemberKind: TerunConditionMemberKind.Field))).IsSemanticEqual);
            Assert.False(TerunGenerationDescriptorComparer.Compare(left, Model(Member("value", "/test/descriptor", "float", isAggregateMember: true))).IsSemanticEqual);
            Assert.False(TerunGenerationDescriptorComparer.Compare(left, Model(Member("value", "/test/descriptor", "float", jsonFieldName: "renamed"))).IsSemanticEqual);
            Assert.False(TerunGenerationDescriptorComparer.Compare(left, Model(Member("value", "/test/descriptor", "double", onlyIf: "ready"))).IsSemanticEqual);

            var invalidOnlyIf = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "ConditionalTelemetry", new[]
                {
                    new TerunGenerationMember("Demo", "ConditionalTelemetry", "_speed", "field", "float", true, false, string.Empty, "/test/condition", 10f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "UnitTest", 0, string.Empty, onlyIf: "not valid", namedArgumentPresence: TerunNamedArgumentPresence.OnlyIf)
                })
            }));
            Assert.Contains(invalidOnlyIf, d => d.Id == "TERUN015" && d.MemberName == "_speed");

            TerunSchemaInfoRegistry.ClearForTests();
            var warnings = 0;
            void OnWarning(string message, Exception exception)
            {
                warnings++;
                Assert.Contains("/test/bad", message, StringComparison.Ordinal);
                Assert.IsType<InvalidOperationException>(exception);
            }
            TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed += OnWarning;
            try
            {
                var manifest = new TerunSchemaManifestInfo(1, "Unity2Foxglove", "Terun", 1, "global", "terun", new[]
                {
                    new TerunSchemaTypeInfo("Demo.SchemaProbe", new[]
                    {
                        Contract("Demo.Bad", "/test/bad", new TerunSchemaFieldInfo("payload", "_payload", "field", "object", false, false, aggregate: true)),
                        Contract("Demo.Good", "/test/good", new TerunSchemaFieldInfo("speed", "_speed", "field", "float", false, false, aggregate: true))
                    })
                });
                var schemaRegistry = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGenerated(manifest);
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(schemaRegistry);
                Assert.Equal(1, warnings);
                Assert.False(schemaRegistry.TryGetSchema("Demo.Bad", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out _));
                Assert.True(schemaRegistry.TryGetSchema("Demo.Good", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out var goodEntry));
                Assert.Contains("\"speed\"", goodEntry.Content, StringComparison.Ordinal);
            }
            finally
            {
                TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed -= OnWarning;
                TerunSchemaInfoRegistry.ClearForTests();
            }

            TerunSchemaInfoRegistry.ClearForTests();
            var firstCalls = 0;
            var secondCalls = 0;
            var originalError = Console.Error;
            using (var stderr = new StringWriter())
            {
                void ThrowingObserver(string message, Exception exception) { firstCalls++; throw new InvalidOperationException("observer failure"); }
                void RecordingObserver(string message, Exception exception)
                {
                    secondCalls++;
                    Assert.Contains("/test/observer-bad", message, StringComparison.Ordinal);
                    Assert.IsType<InvalidOperationException>(exception);
                }
                TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed += ThrowingObserver;
                TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed += RecordingObserver;
                try
                {
                    Console.SetError(stderr);
                    var manifest = new TerunSchemaManifestInfo(1, "Unity2Foxglove", "Terun", 1, "global-obs", "terun-obs", new[]
                    {
                        new TerunSchemaTypeInfo("Demo.ObserverProbe", new[]
                        {
                            Contract("Demo.ObserverBad", "/test/observer-bad", new TerunSchemaFieldInfo("payload", "_payload", "field", "object", false, false, aggregate: true)),
                            Contract("Demo.ObserverGood", "/test/observer-good", new TerunSchemaFieldInfo("speed", "_speed", "field", "float", false, false, aggregate: true))
                        })
                    });
                    var schemaRegistry = new DefaultSchemaRegistry();
                    TerunSchemaInfoRegistry.RegisterGenerated(manifest);
                    TerunSchemaInfoRegistry.RegisterGeneratedSchemas(schemaRegistry);
                    Assert.Equal(1, firstCalls);
                    Assert.Equal(1, secondCalls);
                    Assert.Contains("observer failure", stderr.ToString(), StringComparison.Ordinal);
                    Assert.True(schemaRegistry.TryGetSchema("Demo.ObserverGood", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out var obsGood));
                    Assert.Contains("\"speed\"", obsGood.Content, StringComparison.Ordinal);
                }
                finally
                {
                    Console.SetError(originalError);
                    TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed -= ThrowingObserver;
                    TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed -= RecordingObserver;
                    TerunSchemaInfoRegistry.ClearForTests();
                }
            }

            var channelRegistry = new ChannelRegistry();
            var overwrites = 0;
            channelRegistry.ChannelOverwritten += (_, __) => overwrites++;
            channelRegistry.Register(Channel(7, "/test/a", "foxglove.A"));
            channelRegistry.Register(Channel(7, "/test/a", "foxglove.A"));
            Assert.Throws<InvalidOperationException>(() => channelRegistry.Register(Channel(7, "/test/b", "foxglove.B")));
            Assert.Equal(0, overwrites);
            Assert.Equal("/test/a", channelRegistry.Get(7).Topic);

            var arraySource = FoxgloveSourceEmitter.EmitClass(new TerunGenerationType("Demo", "ArrayProbe", new[]
            {
                new TerunGenerationMember("Demo", "ArrayProbe", "_samples", "field", "System.Single[]", "float[]", null, true, true, "System.Single", "/test/array", 10f, string.Empty, 0, 0f, "Test", 0, string.Empty, jsonFieldName: "samples")
            }));
            Assert.Contains("|fields=1|field|json=7#samples", arraySource, StringComparison.Ordinal);
            Assert.Contains("|member=8#_samples|canonical=7#float32|shape=", arraySource, StringComparison.Ordinal);
            Assert.Contains("#S|kind=0|type=7#float32|canonical=7#float32", arraySource, StringComparison.Ordinal);
            Assert.DoesNotContain("|canonical=7#float[]", arraySource, StringComparison.Ordinal);

            const string face = "\U0001F600";
            var emojiJson = TerunGenerationDescriptorJsonWriter.Write(Model(Member("value", "/test/emoji", "string", jsonFieldName: "face" + face)));
            Assert.Contains("\\ud83d\\ude00", emojiJson, StringComparison.Ordinal);
            Assert.Equal("face" + face, ((JObject)JObject.Parse(emojiJson)["types"][0]["members"][0]).Value<string>("jsonFieldName"));
            var schemaJson = TerunJsonSchemaBuilder.Build(Contract("Demo.Emoji", "/test/emoji", new TerunSchemaFieldInfo("face" + face, "_face", "field", "string", false, false, aggregate: true)));
            Assert.Contains("\\ud83d\\ude00", schemaJson, StringComparison.Ordinal);
            Assert.NotNull(JObject.Parse(schemaJson)["properties"]["face" + face]);
        }

        private static TerunGenerationModel Model(TerunGenerationMember member)
            => new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "DescriptorProbe", new[] { member }) });

        private static TerunGenerationMember Member(
            string memberName, string topic, string typeName,
            string onlyIf = "", bool isAggregateMember = false, string jsonFieldName = "",
            TerunConditionMemberKind conditionMemberKind = TerunConditionMemberKind.None, bool isStream = false)
            => new TerunGenerationMember(
                ns: "Demo", className: "DescriptorProbe", memberName: memberName, memberKind: "field",
                rawTypeName: typeName, isValueType: true, isArray: false, elementTypeName: string.Empty,
                topic: topic, hz: 1f, schemaName: string.Empty, policy: (int)TerunPolicy.FixedRate, tolerance: 0f,
                hostKind: "Test", rawMemberOrder: 0, conditionalSymbols: string.Empty, onlyIf: onlyIf,
                isAggregateMember: isAggregateMember, jsonFieldName: jsonFieldName,
                typeShape: TerunTypeShape.Canonical(TerunCanonicalTypeNormalizer.NormalizeTypeName(typeName)),
                conditionMemberKind: conditionMemberKind, isStream: isStream);

        private static TerunSchemaContractInfo Contract(string schemaName, string topic, params TerunSchemaFieldInfo[] fields)
            => new TerunSchemaContractInfo(schemaName, topic, schemaName, "json", "contract", "binding", "policy", "FixedRate", 10f, 0f, fields);

        private static AdvertiseChannel Channel(uint id, string topic, string schemaName)
            => new AdvertiseChannel { Id = id, Topic = topic, Encoding = "protobuf", SchemaName = schemaName, SchemaEncoding = "protobuf", Schema = "schema" };
    }
}
