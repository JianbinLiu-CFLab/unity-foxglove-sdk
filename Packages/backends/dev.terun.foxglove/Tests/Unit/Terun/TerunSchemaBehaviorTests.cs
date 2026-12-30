// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Runtime behavior tests for Terun manifests, schema registry cache, sidecar hashes, model ordering, and sink router.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunSchemaBehaviorTests
    {
        [Fact]
        public void SchemaManifestBuilderOmitsRos2FieldsAndWriterWritesCanonicalFiles()
        {
            var manifest = Unity2FoxgloveSchemaManifestBuilder.Build((TerunCanonicalManifest)null);
            var json = Unity2FoxgloveSchemaManifestJsonWriter.WriteCanonical(manifest);
            Assert.DoesNotContain("SupportsRos2", json, StringComparison.Ordinal);
            Assert.DoesNotContain("supportsRos2", json, StringComparison.Ordinal);
            Assert.NotEmpty(manifest.Sections.SdkTypedPublishers.Entries);
            var concreteEntries = manifest.Sections.SdkTypedPublishers.Entries
                .Where(entry => !entry.IsTemplate)
                .ToArray();
            Assert.NotEmpty(concreteEntries);
            Assert.All(concreteEntries,
                entry => Assert.False(string.IsNullOrWhiteSpace(entry.FoxgloveSchemaName)));

            var tempDir = Path.Combine(Path.GetTempPath(), "terun-sdk-manifest-" + Guid.NewGuid().ToString("N"));
            try
            {
                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(tempDir, manifest, "2026-01-01T00:00:00Z");
                var hashPath = Path.Combine(tempDir, Unity2FoxgloveSchemaManifestWriter.ManifestHashFileName);
                Assert.Equal(manifest.SdkSchemaManifestHash + "\n", File.ReadAllText(hashPath));
                Assert.Empty(Directory.GetFiles(tempDir, "*.tmp-*"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void DescriptorJsonWriterSerializesUnknownEnumValuesWithoutThrowing()
        {
            var member = new TerunGenerationMember(
                "Demo", "Probe", "_x", "field", "System.Single",
                isValueType: true, isArray: false, elementTypeName: "",
                topic: "/probe", hz: 10f, schemaName: "",
                policy: 999, tolerance: 0f, hostKind: "roslyn",
                rawMemberOrder: 0, conditionalSymbols: "", mode: 999);
            var model = TerunGenerationModel.FromMembers(new[] { member });

            var json = TerunGenerationDescriptorJsonWriter.Write(model);
            Assert.NotEmpty(json);
            var parsed = JObject.Parse(json);
            Assert.Single(parsed["types"]);
        }

        [Fact]
        public void IdentifierUtilsSeparatesEmptyIdentifierFromEmptyFileStem()
        {
            Assert.Equal("Member", IdentifierUtils.SanitizeIdentifier(string.Empty));
            Assert.Equal("Member", IdentifierUtils.SanitizeIdentifier(null));
            Assert.Equal("TerunSource", IdentifierUtils.SanitizeFileStem(string.Empty));
            Assert.Equal("TerunSource", IdentifierUtils.SanitizeFileStem(null));
            Assert.Equal("___", IdentifierUtils.SanitizeFileStem("---"));
            Assert.Equal("_123", IdentifierUtils.SanitizeIdentifier("123"));
            Assert.Equal("123", IdentifierUtils.SanitizeFileStem("123"));
        }

        [Fact]
        public void TerunSchemaInfoRegistryCachesGeneratedSchemaUntilReset()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var contract = new TerunSchemaContractInfo(
                    declaringType: "Demo.CacheHost",
                    topic: "/cache/demo",
                    schemaName: "Demo.CachePayload",
                    encoding: "json",
                    contractHash: "hash-cache-1",
                    bindingHash: "bind-1",
                    policyHash: "pol-1",
                    mode: "FixedRate",
                    hz: 10f,
                    tolerance: 0f,
                    fields: new[]
                    {
                        new TerunSchemaFieldInfo("speed", "_speed", "field", "float32", false, false, aggregate: true)
                    });
                var manifestInfo = new TerunSchemaManifestInfo(
                    manifestVersion: 4,
                    packageName: "Unity2Foxglove",
                    generatorName: "Terun",
                    generatorMajorVersion: 1,
                    globalManifestHash: new string('a', 64),
                    terunManifestHash: new string('b', 64),
                    types: new[] { new TerunSchemaTypeInfo("Demo.CacheHost", new[] { contract }) });

                TerunSchemaInfoRegistry.RegisterGenerated(manifestInfo);

                var reg1 = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(reg1);
                Assert.True(reg1.TryGetSchema("Demo.CachePayload", out var first));

                var reg2 = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(reg2);
                Assert.True(reg2.TryGetSchema("Demo.CachePayload", out var second));
                Assert.True(ReferenceEquals(first.Content, second.Content));

                TerunSchemaInfoRegistry.ClearForTests();
                TerunSchemaInfoRegistry.RegisterGenerated(manifestInfo);

                var reg3 = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(reg3);
                Assert.True(reg3.TryGetSchema("Demo.CachePayload", out var afterReset));
                Assert.False(ReferenceEquals(first.Content, afterReset.Content));
                Assert.Equal(first.Content, afterReset.Content);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void TerunManifestHasherProducesLowercaseSha256Hex()
        {
            var emptyHash = TerunManifestHasher.Sha256Hex(string.Empty);
            Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", emptyHash);
            Assert.True(TerunManifestHasher.IsLowercaseSha256Hex(emptyHash));
            Assert.False(TerunManifestHasher.IsLowercaseSha256Hex(emptyHash.ToUpperInvariant()));
            Assert.False(TerunManifestHasher.IsLowercaseSha256Hex("short"));
        }

        [Fact]
        public void SchemaEvidenceSidecarWriterRecordsTerunGlobalManifestHashAndManifestWriterWritesHashFile()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "terun-sidecar-hash-" + Guid.NewGuid().ToString("N"));
            var terunDir = Path.Combine(tempRoot, "Terun");
            var sdkDir = Path.Combine(tempRoot, "Unity2Foxglove");
            var mcapPath = Path.Combine(tempRoot, "session.mcap");
            Directory.CreateDirectory(terunDir);
            Directory.CreateDirectory(sdkDir);
            try
            {
                var members = new[]
                {
                    new TerunManifestMember(
                        "Demo", "Robot", "_speed", "field", "System.Single",
                        isValueType: true, isArray: false, elementTypeName: "",
                        topic: "/speed", hz: 10f, schemaName: "",
                        policy: (int)TerunPolicy.FixedRate, tolerance: 0f)
                };
                var manifest = TerunManifestWriter.WriteManifestFiles(terunDir, members, "2026-01-01T00:00:00Z");
                var hashText = File.ReadAllText(Path.Combine(terunDir, TerunManifestWriter.ManifestHashFileName));
                Assert.Equal(manifest.GlobalManifestHash + "\n", hashText);
                Assert.Empty(Directory.GetFiles(terunDir, "*.tmp-*"));

                File.WriteAllText(Path.Combine(terunDir, "TerunSchemaInfo.g.cs"), "// stub\n", Encoding.UTF8);
                var sdkManifest = Unity2FoxgloveSchemaManifestBuilder.Build(manifest);
                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(sdkDir, sdkManifest, "2026-01-01T00:00:00Z");

                var result = SchemaEvidenceSidecarWriter.WriteSidecar(
                    mcapPath,
                    tempRoot,
                    SchemaIdentityMode.Strict,
                    requireComplete: true);
                Assert.True(result.Success, string.Join("; ", result.Warnings));
                Assert.True(result.Complete);

                var indexJson = JObject.Parse(File.ReadAllText(Path.Combine(result.SidecarDirectory, "schema-evidence.json")));
                Assert.Equal(manifest.GlobalManifestHash, (string)indexJson["terun"]["globalManifestHash"]);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public void TerunSchemaGuardMarksBlockingOnlyOnBlockDecision()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var recorded = new TerunSchemaMcapMetadataRecord
                {
                    SchemaMetadataVersion = 3,
                    ManifestVersion = 4,
                    GlobalManifestHash = new string('1', 64),
                    ManifestHash = new string('2', 64),
                    Contracts = new List<TerunSchemaMcapContractMetadata>()
                };
                var current = new TerunSchemaManifestInfo(
                    manifestVersion: 4,
                    packageName: "Unity2Foxglove",
                    generatorName: "Terun",
                    generatorMajorVersion: 1,
                    globalManifestHash: new string('9', 64),
                    terunManifestHash: new string('8', 64),
                    types: Array.Empty<TerunSchemaTypeInfo>());

                var strictMismatch = TerunSchemaMcapMetadata.Evaluate(recorded, current, SchemaIdentityMode.Strict);
                Assert.Equal(TerunReplaySchemaGuardState.Mismatch, strictMismatch.State);
                Assert.True(strictMismatch.IsBlocking);

                var warnMismatch = TerunSchemaMcapMetadata.Evaluate(recorded, current, SchemaIdentityMode.Warn);
                Assert.Equal(TerunReplaySchemaGuardState.Mismatch, warnMismatch.State);
                Assert.False(warnMismatch.IsBlocking);

                var offResult = TerunSchemaMcapMetadata.Evaluate(recorded, current, SchemaIdentityMode.Off);
                Assert.Equal(TerunReplaySchemaGuardState.Skipped, offResult.State);
                Assert.False(offResult.IsBlocking);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void TerunGenerationModelOrdersTypesAndMembersDeterministicallyAndHashesConcurrently()
        {
            var m1 = new TerunGenerationMember(
                "Demo", "Zeta", "_b", "field", "System.Double",
                true, false, "", "/b", 1f, "s.B", (int)TerunPolicy.FixedRate, 0f, "roslyn", 0, "");
            var m2 = new TerunGenerationMember(
                "Demo", "Alpha", "_a", "field", "System.Int32",
                true, false, "", "/a", 1f, "s.A", (int)TerunPolicy.FixedRate, 0f, "roslyn", 1, "");
            var m3 = new TerunGenerationMember(
                "Demo", "Alpha", "_a", "field", "System.Single",
                true, false, "", "/a", 1f, "s.A", (int)TerunPolicy.FixedRate, 0f, "roslyn", 2, "");
            var m4 = new TerunGenerationMember(
                "Demo", "Alpha", "_a", "field", "System.Single",
                true, false, "", "/a", 1f, "s.0", (int)TerunPolicy.FixedRate, 0f, "roslyn", 3, "");

            var model = TerunGenerationModel.FromMembers(new[] { m1, m3, m2, m4 });
            Assert.Equal(new[] { "Demo.Alpha", "Demo.Zeta" }, model.Types.Select(t => t.DeclaringType));

            var alphaMembers = model.Types[0].Members;
            Assert.Equal("s.0", alphaMembers[0].SchemaName);
            Assert.Equal("float32", alphaMembers[1].CanonicalType);
            Assert.Equal("int32", alphaMembers[2].CanonicalType);

            var topicMember = alphaMembers[1].ToTopicMember();
            Assert.Equal("float32", topicMember.CanonicalType);
            var canonicalField = typeof(FoxgloveSourceEmitter.TopicMember).GetField(
                "CanonicalType",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(canonicalField);
            Assert.True(canonicalField.IsInitOnly);

            var expected = TopicMetadataEmitter.Sha256Hex("deterministic-input");
            var results = new string[16];
            Parallel.For(0, results.Length, i => results[i] = TopicMetadataEmitter.Sha256Hex("deterministic-input"));
            Assert.All(results, hash => Assert.Equal(expected, hash));
        }

        [Fact]
        public void TerunTopicSinkRouterRegistersUnregistersAndDisposesCleanly()
        {
            var sink = new RecordingTopicSink();
            var contract = new TerunTopicContract(
                "/sink/demo",
                "demo.Msg",
                "json",
                "c",
                "b",
                TerunTopicVisibility.Exported,
                TerunTopicWriterPolicy.SingleWriter);

            using (var router = new TerunTopicSinkRouter())
            {
                var faults = new List<TerunTopicSinkFault>();
                router.SinkFaulted += faults.Add;
                router.AddSink(sink);
                Assert.True(router.Register(contract));
                Assert.Single(sink.RegisteredTopics);
                Assert.True(router.Unregister("/sink/demo"));
                Assert.False(router.Unregister("/sink/demo"));

                var lateSink = new RecordingTopicSink();
                router.AddSink(lateSink);
                Assert.Empty(lateSink.RegisteredTopics);
                Assert.Empty(faults);

                var replacement = new TerunTopicContract(
                    "/sink/demo",
                    "demo.MsgV2",
                    "json",
                    "c2",
                    "b2",
                    TerunTopicVisibility.Exported,
                    TerunTopicWriterPolicy.SingleWriter);
                Assert.True(router.Register(replacement));
            }

            Assert.True(sink.Disposed);
        }

        [Fact]
        public void TerunAttributeExposesEncodingAndProtobufFieldNumber()
        {
            var attr = new TerunAttribute("/telemetry")
            {
                Encoding = TerunEncoding.Protobuf,
                ProtobufFieldNumber = 7
            };
            Assert.Equal("/telemetry", attr.Topic);
            Assert.Equal(TerunEncoding.Protobuf, attr.Encoding);
            Assert.Equal(7, attr.ProtobufFieldNumber);
        }

        [Fact]
        public void TerunManifestBuilderRequiresVersionThreeForSubscriptionBindings()
        {
            var subMember = new TerunManifestMember(
                "Demo", "Cmd", "_cmd", "field", "System.Single",
                isValueType: true, isArray: false, elementTypeName: "",
                topic: "/cmd", hz: 10f, schemaName: "",
                policy: (int)TerunPolicy.FixedRate, tolerance: 0f,
                flow: (int)TerunFlow.Subscribe);

            var ex = Assert.Throws<InvalidOperationException>(
                () => TerunManifestBuilder.Build(new[] { subMember }, manifestVersion: 2));
            Assert.Contains("version 3", ex.Message, StringComparison.OrdinalIgnoreCase);

            var v3 = TerunManifestBuilder.Build(new[] { subMember }, manifestVersion: 3);
            Assert.Single(v3.Sections.Subscriptions.Bindings);
        }

        private sealed class RecordingTopicSink : ITerunTopicSink
        {
            public readonly List<string> RegisteredTopics = new();
            public bool Disposed { get; private set; }
            public string Name => "recording";
            public TerunTopicSinkCapabilities Capabilities => TerunTopicSinkCapabilities.Test;
            public void Register(TerunTopicContract contract) => RegisteredTopics.Add(contract.Topic);
            public void Publish(TerunTopicContract contract, ulong timestampNs, byte[] payload, string origin) { }
            public void Flush() { }
            public void Dispose() => Disposed = true;
        }
    }
}
