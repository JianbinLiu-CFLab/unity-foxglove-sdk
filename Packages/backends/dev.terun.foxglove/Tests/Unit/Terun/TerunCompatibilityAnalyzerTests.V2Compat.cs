// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Compatibility taxonomy, metadata version and policy vectors.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed partial class TerunCompatibilityAnalyzerTests
    {
        [Fact]
        public void VersionTwoRecordsUseLegacyFieldProjectionWhenMetadataGainsFields()
        {
            var recordedManifest = ManifestWithContracts(
                "recorded",
                ContractWithFields(
                    "contract", "binding", "policy", "json",
                    new TerunSchemaFieldInfo("field0", "field0", "field", "int32", true, true, aggregate: true)));
            var currentManifest = ManifestWithContracts(
                    "current",
                ContractWithFields(
                    "contract", "binding", "policy", "json",
                    new TerunSchemaFieldInfo("field0", "field0", "field", "int32", true, true, aggregate: true),
                    new TerunSchemaFieldInfo("field1", "field1", "field", "string", false, false)));
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(recordedManifest, out var json));
            var legacyJson = json.Replace("\"schemaMetadataVersion\":4", "\"schemaMetadataVersion\":2", StringComparison.Ordinal)
                .Replace(",\"nullable\":true,\"array\":true,\"aggregate\":true,\"protobufFieldNumber\":0,\"typeShapeDigest\":\"\"", string.Empty, StringComparison.Ordinal);
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(legacyJson, out var record, out var error), error);

            var result = TerunCompatibilityAnalyzer.Analyze(record, currentManifest);

            Assert.Equal(TerunCompatibilityClass.BackwardCompatible, result.Classification);
        }

        [Theory]
        [InlineData("json")]
        [InlineData("msgpack")]
        public void VersionTwoNameBasedFieldsIgnoreInsertedOrdinal(string encoding)
        {
            var recordedManifest = ManifestWithContracts(
                "recorded",
                ContractWithFields(
                    "old-contract", "old-binding", "old-policy", encoding,
                    new TerunSchemaFieldInfo("b", "b", "field", "int32", false, false),
                    new TerunSchemaFieldInfo("c", "c", "field", "string", false, false)));
            var currentManifest = ManifestWithContracts(
                "current",
                ContractWithFields(
                    "new-contract", "new-binding", "new-policy", encoding,
                    new TerunSchemaFieldInfo("a", "a", "field", "bool", false, false),
                    new TerunSchemaFieldInfo("b", "b", "field", "int32", false, false),
                    new TerunSchemaFieldInfo("c", "c", "field", "string", false, false)));

            Assert.True(
                TerunSchemaMcapMetadata.TryCreateJson(
                    recordedManifest,
                    out var json));
            var legacyJson = json.Replace(
                "\"schemaMetadataVersion\":4",
                "\"schemaMetadataVersion\":2",
                StringComparison.Ordinal);
            Assert.True(
                TerunSchemaMcapMetadata.TryParseJson(
                    legacyJson,
                    out var record,
                    out var error),
                error);

            var result = TerunCompatibilityAnalyzer.Analyze(
                record,
                currentManifest);

            Assert.Equal(
                TerunCompatibilityClass.BackwardCompatible,
                result.Classification);
        }

        [Fact]
        public void CurrentVersionRequiresFieldArraysDuringParsing()
        {
            var current = Manifest("g", "c", "b", "p", "int32");
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(current, out var json));
            var malformed = json.Replace(",\"fields\":[{\"name\":\"field0\",\"canonicalType\":\"int32\",\"ordinal\":0,\"encoding\":\"json\",\"nullable\":false,\"array\":false,\"aggregate\":false,\"protobufFieldNumber\":0,\"typeShapeDigest\":\"\"}]", string.Empty, StringComparison.Ordinal);

            Assert.False(TerunSchemaMcapMetadata.TryParseJson(malformed, out _, out var error));
            Assert.Contains("contract fields are missing", error, StringComparison.Ordinal);
        }

        [Fact]
        public void MalformedMetadataUsesOneConsistentPolicyDiagnostic()
        {
            var current = Manifest("g", "c", "b", "p", "int32");
            var baseResult = TerunSchemaMcapMetadata.CreateMalformedRecordedResult("detail");
            var warning = TerunSchemaMcapMetadata.EvaluateRecordedJson(
                "{\"schemaMetadataVersion\":1}",
                current,
                SchemaIdentityMode.Warn);
            var strict = TerunSchemaMcapMetadata.EvaluateRecordedJson(
                "{\"schemaMetadataVersion\":1}",
                current,
                SchemaIdentityMode.Strict);

            Assert.DoesNotContain("replay will continue", baseResult.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Replay blocked", baseResult.Message, StringComparison.Ordinal);
            Assert.Contains("Replay will continue", warning.Message, StringComparison.Ordinal);
            Assert.False(warning.IsBlocking);
            Assert.Contains("Replay blocked", strict.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Replay will continue", strict.Message, StringComparison.Ordinal);
            Assert.True(strict.IsBlocking);
        }

        [Fact]
        public void MemberDecompositionKeepsCanonicalValues()
        {
            var member = new TerunGenerationMember(
                "Demo", "State", "_value", "field", "System.Int32", true, false, "",
                "/state", 10f, "Demo.State", 1, 0f, "UnitTest", 0, "",
                encoding: "json");
            var decomposition = TerunGenerationMemberDecomposition.From(member);
            Assert.Equal(member.EmissionTypeName, decomposition.Type.EmissionTypeName);
            Assert.Equal(member.Hz, decomposition.Schedule.Hz);
            Assert.Equal(member.Encoding, decomposition.Encoding.Encoding);
            Assert.Equal(member.ConditionMemberKind, decomposition.Condition.MemberKind);
        }

        [Fact]
        public void CompatibilityVectorFixtureIsDeclarativeAndComplete()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null
                   && !Directory.Exists(Path.Combine(root.FullName, ".git"))
                   && !File.Exists(Path.Combine(root.FullName, ".git")))
                root = root.Parent;
            Assert.NotNull(root);
            var path = Path.Combine(root.FullName, "Packages", "backends", "dev.terun.foxglove", "Tests", "Unit", "Terun", "Fixtures", "Phase191CompatibilityVectors.json");
            var vectors = JObject.Parse(File.ReadAllText(path))["vectors"] as JArray;
            Assert.NotNull(vectors);
            Assert.Equal(13, vectors.Count);
            foreach (var vector in vectors)
            {
                Assert.False(string.IsNullOrWhiteSpace((string)vector["id"]));
                Assert.True(Enum.TryParse((string)vector["expected"], out TerunCompatibilityClass _));
            }
        }

        [Fact]
        public void ConflictedGeneratedAuthorityBlocksReplayIdentityEvaluation()
        {
            var first = Manifest("first", "c", "b", "p");
            var second = Manifest("second", "c", "b", "p");
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(first);
                TerunSchemaInfoRegistry.RegisterGenerated(second);

                var result = TerunSchemaMcapMetadata.Evaluate(
                    TerunSchemaMcapMetadata.CreateRecord(first),
                    first,
                    SchemaIdentityMode.Strict);

                Assert.True(TerunSchemaInfoRegistry.HasConflict);
                Assert.Equal(TerunReplaySchemaGuardState.Mismatch, result.State);
                Assert.True(result.IsBlocking);
                Assert.Contains("authority is conflicted", result.Message, StringComparison.Ordinal);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void RecordingControllerSkipsSchemaEvidenceWhenAuthorityIsConflicted()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-conflicted-schema-"
                + Guid.NewGuid().ToString("N")
                + ".mcap");
            var first = Manifest("first", "c", "b", "p");
            var second = Manifest("second", "c", "b", "p");
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(first);
                TerunSchemaInfoRegistry.RegisterGenerated(second);

                using var session = new FoxgloveSession(
                    "conflicted-schema",
                    new NoopTransport());
                using var controller = new RecordingController(new ConsoleLogger());
                controller.Enable(path);
                controller.AttachToSession(new FoxgloveParameterStore(), session);
                controller.DetachFromSession();

                using var indexed = McapIndexedReader.OpenRead(path);
                Assert.DoesNotContain(
                    indexed.MetadataIndexes,
                    index => index.Name == TerunSchemaMcapMetadata.MetadataName);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ReplayGuardBlocksSdkWideWireSchemaMismatchWithoutTerunMetadata()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-sdk-wire-schema-mismatch-"
                + Guid.NewGuid().ToString("N")
                + ".mcap");
            var registry = new DefaultSchemaRegistry();
            registry.Register(new SchemaEntry
            {
                Name = "module8.ReplayIdentity",
                Encoding = "jsonschema",
                Content = "{\"type\":\"integer\"}"
            });

            try
            {
                Assert.True(SdkWireSchemaIdentity.TryCompute(registry, out var currentHash));
                Assert.True(SdkWireSchemaMcapMetadata.TryCreateJson(
                    new string('0', currentHash.Length),
                    out var recordedJson));
                using (var stream = new MemoryStream())
                {
                    using (var recorder = new McapRecorder(stream, leaveOpen: true))
                    {
                        recorder.WriteMetadata(SdkWireSchemaMcapMetadata.MetadataName, recordedJson);
                        recorder.Close();
                    }
                    File.WriteAllBytes(path, stream.ToArray());
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                var result = ReplaySchemaGuard.EvaluateWithMode(
                    engine,
                    SchemaIdentityMode.Strict,
                    registry);

                Assert.Equal(TerunReplaySchemaGuardState.Mismatch, result.State);
                Assert.True(result.IsBlocking);
                Assert.Contains("SDK-wide wire-schema identity mismatch", result.Message, StringComparison.Ordinal);

                var compatible = ReplaySchemaGuard.EvaluateWithMode(
                    engine,
                    SchemaIdentityMode.Compatible,
                    registry);
                Assert.Equal(TerunReplaySchemaGuardState.Mismatch, compatible.State);
                Assert.False(compatible.IsBlocking);

                using var runtime = new FoxgloveRuntime(new ManagedWsBackend(), new SystemClock(), registry);
                runtime.EnableReplay(path, SchemaIdentityMode.Warn);
                Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
                Assert.True(runtime.ReplayStartHadSchemaMismatch);
                Assert.False(runtime.ReplayStartBlockedBySchemaMismatch);
                runtime.DisableReplay();

                runtime.EnableReplay(path, SchemaIdentityMode.Strict);
                Assert.False(runtime.ReplayEnabled);
                Assert.True(runtime.ReplayStartHadSchemaMismatch);
                Assert.True(runtime.ReplayStartBlockedBySchemaMismatch);
                Assert.Contains("SDK-wide wire-schema identity mismatch", runtime.ReplayStartFailureMessage, StringComparison.Ordinal);

                runtime.EnableReplay(path, SchemaIdentityMode.Off);
                Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
                Assert.False(runtime.ReplayStartHadSchemaMismatch);
                Assert.False(runtime.ReplayStartBlockedBySchemaMismatch);
                Assert.Empty(runtime.ReplayStartFailureMessage);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void RecordingIdentityUsesSchemasActuallyWrittenAfterLateRegistration()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-sdk-wire-schema-late-registration-"
                + Guid.NewGuid().ToString("N")
                + ".mcap");
            var registry = new DefaultSchemaRegistry();
            registry.Register(new SchemaEntry
            {
                Name = "module8.Recorded",
                Encoding = "jsonschema",
                Content = "{\"type\":\"integer\"}"
            });

            try
            {
                using var session = new FoxgloveSession(
                    "module8-late-registration",
                    new NoopTransport(),
                    schemaRegistry: registry);
                session.RegisterSchemaChannel(1, "/module8/recorded", "module8.Recorded", "json");
                using var controller = new RecordingController(new ConsoleLogger(), new SystemClock(), registry);
                controller.Enable(path);
                controller.AttachToSession(new FoxgloveParameterStore(), session);

                registry.Register(new SchemaEntry
                {
                    Name = "module8.RegisteredAfterAttach",
                    Encoding = "jsonschema",
                    Content = "{\"type\":\"string\"}"
                });
                session.Publish(1, new byte[] { 1 }, 8UL);
                controller.DetachFromSession();

                using var engine = new McapReplayEngine();
                engine.Load(path);
                var metadata = engine.FindMetadata(SdkWireSchemaMcapMetadata.MetadataName);
                Assert.NotNull(metadata);
                Assert.True(SdkWireSchemaMcapMetadata.TryParseJson(
                    metadata.Metadata["value"],
                    out _,
                    out var version,
                    out var error), error);
                Assert.Equal(2, version);

                var result = ReplaySchemaGuard.EvaluateWithMode(
                    engine,
                    SchemaIdentityMode.Strict,
                    registry);
                Assert.Equal(TerunReplaySchemaGuardState.Match, result.State);
                Assert.False(result.IsBlocking);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        private static TerunCompatibilityResult Analyze(
            string recordedGlobal,
            string recordedContract,
            string recordedBinding,
            string recordedPolicy,
            string currentGlobal,
            string currentContract,
            string currentBinding,
            string currentPolicy,
            string currentType = "int32")
        {
            var recorded = TerunSchemaMcapMetadata.CreateRecord(Manifest(
                recordedGlobal, recordedContract, recordedBinding, recordedPolicy, "int32"));
            var current = Manifest(currentGlobal, currentContract, currentBinding, currentPolicy, currentType);
            return TerunCompatibilityAnalyzer.Analyze(recorded, current);
        }

        private static TerunSchemaManifestInfo Manifest(
            string global,
            string contractHash,
            string bindingHash,
            string policyHash,
            params string[] fieldTypes)
        {
            return ManifestWithContracts(global, Contract(
                contractHash,
                bindingHash,
                policyHash,
                fieldTypes: fieldTypes));
        }

        private static TerunSchemaManifestInfo ManifestWithContracts(
            string global,
            params TerunSchemaContractInfo[] contracts)
        {
            return new TerunSchemaManifestInfo(
                4, "unit", "unit", 1, global, "manifest", new[] { new TerunSchemaTypeInfo("Demo.State", contracts) });
        }

        private static TerunSchemaContractInfo Contract(
            string contractHash,
            string bindingHash,
            string policyHash,
            string topic = "/state",
            string schemaName = "Demo.State",
            string encoding = "json",
            string flow = "Publish",
            params string[] fieldTypes)
        {
            var fields = new List<TerunSchemaFieldInfo>();
            var types = fieldTypes == null || fieldTypes.Length == 0 ? new[] { "int32" } : fieldTypes;
            for (var index = 0; index < types.Length; index++)
                fields.Add(new TerunSchemaFieldInfo("field" + index, "field" + index, "field", types[index], false, false));
            return new TerunSchemaContractInfo(
                "Demo.State", topic, schemaName, encoding, contractHash, bindingHash, policyHash,
                "Publish", 1f, 0f, fields, flow: flow);
        }

        private static TerunSchemaContractInfo ContractWithFields(
            string contractHash,
            string bindingHash,
            string policyHash,
            string encoding,
            params TerunSchemaFieldInfo[] fields)
        {
            return new TerunSchemaContractInfo(
                "Demo.State", "/state", "Demo.State", encoding,
                contractHash, bindingHash, policyHash,
                "Publish", 1f, 0f, fields, flow: "Publish");
        }

        private sealed class NoopTransport : IFoxgloveTransport
        {
            public bool IsRunning => false;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Start(string host, int port) { }
            public void Stop() { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() { }
        }
    }
}
