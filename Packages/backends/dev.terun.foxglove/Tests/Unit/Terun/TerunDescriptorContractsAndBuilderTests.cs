// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for Terun descriptor round-trip/drift, schema guard/observer isolation, channel overwrite rejection, protobuf/point-cloud builders, reusable frame encoders, and fixed-rate scheduler.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Foxglove.Schemas;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers schema metadata blocking evaluation, descriptor ordering and drift, observer isolation, channel conflict rejection, point-cloud/calibration builders, and frame encoders.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunDescriptorContractsAndBuilderTests
    {
        /// <summary>Mismatched recorded schema hash is marked blocking-capable by TerunSchemaMcapMetadata.Evaluate.</summary>
        [Fact]
        public void SchemaGuardMarksMismatchedManifestHashAsBlockingCapable()
        {
            var recorded = new TerunSchemaMcapMetadataRecord { GlobalManifestHash = "recorded-hash" };
            var current = new TerunSchemaManifestInfo(
                manifestVersion: 1,
                packageName: "terun-test",
                generatorName: "terun-test",
                generatorMajorVersion: 1,
                globalManifestHash: "current-hash",
                terunManifestHash: "terun-hash",
                types: Array.Empty<TerunSchemaTypeInfo>());

            var result = TerunSchemaMcapMetadata.Evaluate(recorded, current);
            Assert.Equal(TerunReplaySchemaGuardState.Mismatch, result.State);
            Assert.True(result.IsBlocking);
        }

        /// <summary>Bundled protobuf descriptors stay dependency-first, reversed sets fail validation, point-cloud offsets/timestamps/copies and auto-intrinsics hold.</summary>
        [Fact]
        public void ProtobufDescriptorOrderingAndPointCloudCalibrationBuildersHold()
        {
            var registry = ProtobufSchemaRegistryLoader.FromDefault(new DefaultSchemaRegistry());
            var checkedSubsets = 0;
            var checkedDependencies = 0;
            foreach (var schemaName in registry.SchemaNames)
            {
                var bytes = registry.GetFileDescriptorSet(schemaName);
                if (bytes == null || bytes.Length == 0)
                    continue;

                Assert.True(IsDependencyFirst(bytes, out var deps, out var failures), $"Ordering failed for {schemaName}: deps={deps}, failures={failures}");
                checkedDependencies += deps;
                checkedSubsets++;
            }
            Assert.True(checkedSubsets >= 40);
            Assert.True(checkedDependencies > 0);

            var reversed = new FileDescriptorSet();
            var dependent = new FileDescriptorProto { Name = "test/dependent.proto" };
            dependent.Dependency.Add("test/base.proto");
            reversed.File.Add(dependent);
            reversed.File.Add(new FileDescriptorProto { Name = "test/base.proto" });
            Assert.False(IsDependencyFirst(reversed.ToByteArray(), out var revDeps, out var revFailures));
            Assert.Equal(1, revDeps);
            Assert.Equal(1, revFailures);

            Assert.Throws<ArgumentOutOfRangeException>(() => PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(-0.01f));
            Assert.Equal(1_000_000u, PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(0.001f));

            var timestamp = FoxgloveProtoBuilderUtil.ToTimestamp(ulong.MaxValue);
            Assert.True(timestamp.Seconds >= 0 && timestamp.Nanos >= 0);

            var json = CameraCalibrationMessageBuilder.CreateAutoIntrinsics(42, "camera", 640, 480, 90);
            var protobuf = CameraCalibrationMessageBuilder.CreateAutoIntrinsicsProtobuf(42, "camera", 640, 480, 90);
            Assert.Equal(9, protobuf.K.Count);
            Assert.Equal(9, protobuf.R.Count);
            Assert.Equal(12, protobuf.P.Count);
            Assert.True(Math.Abs(json.K[0] - protobuf.K[0]) < 1e-9);
            Assert.True(Math.Abs(json.K[2] - protobuf.K[2]) < 1e-9);
            Assert.True(Math.Abs(json.P[5] - protobuf.P[5]) < 1e-9);

            var frame = new PointCloudFrame { UnixNs = 100, FrameId = "map" };
            frame.Points.Add(new PointCloudPoint(1, 2, 3) { Intensity = 4, TimeOffsetSeconds = 0.001f });
            var built = PointCloudMessageBuilder.Build(frame);
            var jsonData = built.Json.Data;
            var protoData = built.Protobuf.Data.ToByteArray();
            built.Data[0] = (byte)(built.Data[0] ^ 0xFF);
            Assert.Equal(jsonData, built.Json.Data);
            Assert.Equal(protoData, built.Protobuf.Data.ToByteArray());
        }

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

        /// <summary>Reusable binary frame encoders match allocated wire bytes, cached json encoding writes length 4, and fixed-rate scheduler honors due boundaries.</summary>
        [Fact]
        public void ReusableBinaryFrameEncodersCachedJsonEncodingAndFixedRateSchedulerHold()
        {
            var payload = new byte[] { 0xAA, 0xBB, 0xCC };
            var allocatedMessage = BinaryEncoding.EncodeServerMessageData(0x01020304u, 0x0102030405060708ul, payload);
            var pooledMessage = new byte[allocatedMessage.Length + 4];
            BinaryEncoding.EncodeServerMessageData(pooledMessage, 2, 0x01020304u, 0x0102030405060708ul, payload);
            Assert.Equal(allocatedMessage.Length, BinaryEncoding.GetServerMessageDataFrameLength(payload.Length));
            Assert.Equal(allocatedMessage, pooledMessage.Skip(2).Take(allocatedMessage.Length).ToArray());

            var allocatedTime = BinaryEncoding.EncodeTime(0x0102030405060708ul);
            var pooledTime = new byte[allocatedTime.Length + 3];
            BinaryEncoding.EncodeTime(pooledTime, 1, 0x0102030405060708ul);
            Assert.Equal(allocatedTime.Length, BinaryEncoding.TimeFrameLength);
            Assert.Equal(allocatedTime, pooledTime.Skip(1).Take(allocatedTime.Length).ToArray());

            var jsonResponse = BinaryEncoding.EncodeServerServiceCallResponse(1, 2, "json", new byte[] { 3 });
            Assert.Equal(4u, BinaryEncoding.ReadU32LE(jsonResponse, 9));

            var state = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref state, false));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.05d, 10f, ref state, false));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.1d, 10f, ref state, false));
        }

        private static bool IsDependencyFirst(byte[] bytes, out int checkedDependencies, out int orderingFailures)
        {
            checkedDependencies = 0;
            orderingFailures = 0;
            var subset = FileDescriptorSet.Parser.ParseFrom(bytes);
            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < subset.File.Count; i++)
            {
                var name = subset.File[i].Name;
                if (string.IsNullOrEmpty(name) || !positions.TryAdd(name, i))
                {
                    orderingFailures = 1;
                    return false;
                }
            }
            foreach (var file in subset.File)
            {
                foreach (var dep in file.Dependency)
                {
                    if (!positions.TryGetValue(dep, out var depIndex))
                        continue;
                    checkedDependencies++;
                    if (depIndex >= positions[file.Name])
                        orderingFailures++;
                }
            }
            return orderingFailures == 0;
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
