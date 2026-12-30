// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for Component/Terun MessagePack contracts, retained MCAP inspectors, and Full Demo artifact parity.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Components.Publishing.MessagePack;
using Unity.FoxgloveSDK.Components.Publishing.Session;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers Component/Terun MessagePack contract projections, retained MCAP inspectors, Full Demo source parity, and batch evidence bounds.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunMessagePackAcceptanceTests
    {
        private static readonly string[] ComponentTopics =
        {
            "/phase189/component/scalar",
            "/phase189/component/nested",
            "/phase189/component/jpeg",
            "/phase189/component/pointcloud"
        };

        /// <summary>Component MessagePack contract catalog fails closed before capture, projects active msgpack/schemaless metadata, and preserves deterministic codec bytes.</summary>
        [Fact]
        public void ComponentMessagePackCatalogProjectsFailClosedAndActiveContracts()
        {
            var idle = ComponentPublisherContractCatalog.BuildResponse(null);
            Assert.False(idle["sessionReady"].Value<bool>());
            Assert.Equal("session_not_ready", idle["results"][0]["code"].Value<string>());

            var codec = new ComponentMessagePackGeneratedEntry(
                typeof(TerunMessagePackAcceptanceTests),
                "unity2foxglove.component.Acceptance",
                "acceptance-shape-v1",
                true,
                true,
                string.Empty,
                _ => new byte[] { 0x81, 0xA1, 0x76, 0x01 });
            var snapshot = new ComponentPublisherSessionBuilder().Build(7, new[]
            {
                new ComponentPublisherContractDraft(
                    new object(),
                    "acceptance",
                    typeof(TerunMessagePackAcceptanceTests),
                    "scalar",
                    "/test/component/scalar",
                    "unity2foxglove.component.Acceptance",
                    PublisherEffectiveEncoding.MsgPack,
                    PublisherEffectiveEncoding.MsgPack,
                    codec)
            });
            var active = ComponentPublisherContractCatalog.BuildResponse(snapshot, includeTypeShape: true);
            var row = active["results"][0];
            Assert.Equal("msgpack", row["effectiveEncoding"].Value<string>());
            Assert.Equal("schemaless", row["wireSchema"].Value<string>());
            Assert.True(row["available"].Value<bool>());
            Assert.Equal("acceptance-shape-v1", row["shapeIdentity"].Value<string>());
            Assert.Equal(new byte[] { 0x81, 0xA1, 0x76, 0x01 }, codec.Serialize(null));
        }

        /// <summary>ComponentMessagePackMcapInspector verifies four-topic recordings and rejects stale paths, malformed payloads, and scalar/binary byte drift.</summary>
        [Fact]
        public void ComponentMessagePackMcapInspectorEnforcesFourTopicParityAndFailClosedControls()
        {
            var root = TestRepoRootLocator.FindRepoRoot();
            Assert.False(string.IsNullOrWhiteSpace(root));
            const string run = "phase189-inspector-fixture";
            const string head = "0123456789abcdef0123456789abcdef01234567";
            const string generation = "3";
            var dir = Path.Combine(root, "build", "phase189", "inspector-red-green-" + run, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var mcapPath = Path.Combine(dir, "final.mcap");
            var reportPath = Path.Combine(dir, "probe.json");
            var outputPath = Path.Combine(dir, "inspection.json");
            try
            {
                var payloads = new[]
                {
                    MapPayload("value", 7, "label", "scalar"),
                    MapPayload("sequence", 11, "nested", MapPayload("enabled", true, "label", "nested")),
                    MapPayload("data", new byte[] { 0xff, 0xd8, 0xff, 0xd9 }),
                    MapPayload("data", new byte[] { 0x01, 0x02, 0x03, 0x04 })
                };
                using (var stream = new FileStream(mcapPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
                using (var recorder = new McapRecorder(stream))
                {
                    for (var i = 0; i < ComponentTopics.Length; i++)
                    {
                        recorder.AddChannel((uint)(i + 1), ComponentTopics[i], "msgpack", string.Empty, string.Empty, string.Empty);
                        recorder.WriteMessage((uint)(i + 1), (ulong)(1000 + i), payloads[i]);
                    }
                    recorder.Close();
                }

                var topics = new JObject();
                for (var i = 0; i < ComponentTopics.Length; i++)
                {
                    topics[ComponentTopics[i]] = new JObject
                    {
                        ["effectiveEncoding"] = "msgpack",
                        ["wireSchema"] = "schemaless",
                        ["shapeIdentity"] = "shape-" + i,
                        ["binaryMember"] = i >= 2 ? "data" : null,
                        ["payloadHex"] = ToHex(payloads[i])
                    };
                }
                var report = new JObject
                {
                    ["version"] = 1,
                    ["verdict"] = "PASS",
                    ["finalMessagePack"] = new JObject { ["runId"] = run, ["head"] = head, ["generation"] = generation, ["topics"] = topics },
                    ["recordingClose"] = new JObject { ["closed"] = true, ["runId"] = run, ["head"] = head, ["generation"] = generation, ["path"] = mcapPath },
                    ["playExit"] = new JObject { ["marker"] = "EDIT_MODE", ["runId"] = run, ["head"] = head, ["generation"] = generation },
                    ["observations"] = new JObject { ["noJsonFallback"] = true }
                };
                File.WriteAllText(reportPath, report.ToString(Formatting.Indented));
                ComponentMessagePackMcapInspector.InspectOrThrow(mcapPath, reportPath, run, head, generation, outputPath);
                var artifact = JObject.Parse(File.ReadAllText(outputPath));
                Assert.Equal("PASS", (string)artifact["verdict"]);
                Assert.Equal(4, (int?)artifact["topicCount"]);

                var stale = (JObject)report.DeepClone();
                stale["recordingClose"]["path"] = Path.Combine(dir, "another-run.mcap");
                File.WriteAllText(reportPath, stale.ToString(Formatting.Indented));
                AssertInvalidData(() => ComponentMessagePackMcapInspector.InspectOrThrow(mcapPath, reportPath, run, head, generation, outputPath), "recording-close path");

                var malformed = (JObject)report.DeepClone();
                malformed["finalMessagePack"]["topics"][ComponentTopics[0]]["payloadHex"] = "00";
                File.WriteAllText(reportPath, malformed.ToString(Formatting.Indented));
                AssertInvalidData(() => ComponentMessagePackMcapInspector.InspectOrThrow(mcapPath, reportPath, run, head, generation, outputPath), "payload");

                var divergent = (JObject)report.DeepClone();
                divergent["finalMessagePack"]["topics"][ComponentTopics[0]]["payloadHex"] = ToHex(MapPayload("value", 8, "label", "scalar"));
                File.WriteAllText(reportPath, divergent.ToString(Formatting.Indented));
                AssertInvalidData(() => ComponentMessagePackMcapInspector.InspectOrThrow(mcapPath, reportPath, run, head, generation, outputPath), "do not exactly match");

                var divergentBinary = (JObject)report.DeepClone();
                divergentBinary["finalMessagePack"]["topics"][ComponentTopics[2]]["payloadHex"] = ToHex(MapPayload("data", new byte[] { 0xff, 0xd8, 0xff, 0xda }));
                File.WriteAllText(reportPath, divergentBinary.ToString(Formatting.Indented));
                AssertInvalidData(() => ComponentMessagePackMcapInspector.InspectOrThrow(mcapPath, reportPath, run, head, generation, outputPath), "do not exactly match");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>TerunEncoding stability, MessagePack catalog projection, and TerunMessagePackMcapInspector positive and negative fail-closed controls hold.</summary>
        [Fact]
        public void MessagePackEncodingCatalogAndMixedMcapRoundTripHold()
        {
            Assert.Equal(1, (int)TerunEncoding.Protobuf);
            Assert.Equal(2, (int)TerunEncoding.JSON);
            Assert.Equal(3, (int)TerunEncoding.MessagePack);

            const string topic = "/phase185/messagepack/full-duplex";
            const string logicalSchema = "Demo.CatalogInput";
            var contract = new TerunSchemaContractInfo(
                "Demo.CatalogComponent", topic, schemaName: string.Empty, encoding: "msgpack",
                contractHash: "contract", bindingHash: "binding", policyHash: "policy",
                mode: "FixedRate", hz: 10f, tolerance: 0f,
                fields: new[] { new TerunSchemaFieldInfo("value", "_value", "field", "int32", nullable: false, array: false) },
                flow: "Subscribe", protobufDescriptorSet: null, logicalSchemaName: logicalSchema, subscribeTransportId: FoxgloveWebSocketTransport.Id);
            var manifest = new TerunSchemaManifestInfo(
                5, "Unity2Foxglove", "Terun", 5, "global", "terun",
                new[] { new TerunSchemaTypeInfo("Demo.CatalogComponent", new[] { contract }) },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    new TerunSchemaSubscriptionBindingInfo("Demo.CatalogComponent", "_value", topic, "Subscribe", null, FoxgloveWebSocketTransport.Id, "inherit", "inherit", "inherit", 0, supportsWebSocket: true)
                });
            var projected = (JArray)TerunSubscriptionCatalog.BuildResponse(manifest, true, TerunEncoding.Protobuf, TerunEncoding.MessagePack, subscriptionRateLimitHz: 60, requestedTopic: topic, includeDescriptor: true)["contracts"];
            Assert.Single(projected);
            Assert.Equal("msgpack", projected[0].Value<string>("encoding"));
            Assert.Equal(string.Empty, projected[0].Value<string>("schemaName"));
            Assert.Equal(string.Empty, projected[0].Value<string>("wireSchemaName"));
            Assert.Equal(logicalSchema, projected[0].Value<string>("logicalSchemaName"));

            var remoteA = new byte[] { 0x82, 0xa1, 0x61, 0x01, 0xa1, 0x76, 0x29 };
            var localB = new byte[] { 0x82, 0xa1, 0x61, 0x02, 0xa1, 0x76, 0x52 };
            var outputChannel = MakeChannel(topic, 2, 0, "msgpack", "output");
            Assert.Equal(outputChannel.Id, TerunMessagePackMcapInspector.SelectOutputChannel(new[] { MakeChannel(topic, 1, 0, "msgpack", "input"), outputChannel }, topic).Id);
            AssertInvalidData(() => TerunMessagePackMcapInspector.SelectOutputChannel(new[] { MakeChannel(topic, 1, 0, "msgpack", null) }, topic), "direction metadata");
            AssertInvalidData(() => TerunMessagePackMcapInspector.SelectOutputChannel(new[] { MakeChannel(topic, 1, 0, "msgpack", "output"), MakeChannel(topic, 2, 0, "msgpack", "output") }, topic), "exactly one");
            AssertInvalidData(() => TerunMessagePackMcapInspector.SelectOutputChannel(new[] { MakeChannel(topic, 1, 0, "msgpack", "output"), MakeChannel(topic, 2, 0, "msgpack", "unknown") }, topic), "ambiguous");
            AssertInvalidData(() => TerunMessagePackMcapInspector.SelectOutputChannel(new[] { MakeChannel(topic, 1, 7, "msgpack", "output") }, topic), "schema id zero");
            AssertInvalidData(() => TerunMessagePackMcapInspector.SelectOutputChannel(new[] { MakeChannel(topic, 1, 0, "json", "output") }, topic), "msgpack");
            AssertInvalidData(() => TerunMessagePackMcapInspector.RequireCanonicalMessage(new[] { new McapMessage { ChannelId = outputChannel.Id, Data = remoteA } }, outputChannel.Id, localB), "canonical");

            var root = TestRepoRootLocator.FindRepoRoot();
            var fixtureRoot = Path.Combine(root, "build", "phase185", "xunit-validation", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixtureRoot);
            var mcapPath = Path.Combine(fixtureRoot, "mixed-direction.mcap");
            var expectedPath = Path.Combine(fixtureRoot, "probe-report.json");
            var outputPath = Path.Combine(fixtureRoot, "inspection.json");
            try
            {
                using (var fs = new FileStream(mcapPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
                using (var recorder = new McapRecorder(fs))
                {
                    recorder.AddChannel(1, topic, "msgpack", string.Empty, string.Empty, string.Empty);
                    recorder.WriteMessage(1, 1_000, localB);
                    recorder.WriteClientMessage(185, 186, 900, remoteA, topic, "msgpack", string.Empty, string.Empty, string.Empty);
                    recorder.AddChannel(2, "/phase185/unrelated/json", "json", "phase185.Unrelated", "jsonschema", "{\"type\":\"object\"}");
                    recorder.WriteMessage(2, 1_100, new byte[] { (byte)'{', (byte)'}' });
                    recorder.Close();
                }

                File.WriteAllText(expectedPath, BuildTerunProbeReport(topic, remoteA, localB));
                TerunMessagePackMcapInspector.InspectOrThrow(mcapPath, expectedPath, outputPath);
                var report = JObject.Parse(File.ReadAllText(outputPath));
                Assert.Equal("PASS", (string)report["verdict"]);
                Assert.Equal(0, (int)report["selectedOutput"]["schemaId"]);
                Assert.Equal(1, (int)report["selectedOutput"]["matchingPayloadCount"]);
                Assert.Equal(1, (int)report["unrelatedSchemaCount"]);
            }
            finally
            {
                if (Directory.Exists(fixtureRoot)) Directory.Delete(fixtureRoot, recursive: true);
            }
        }

        /// <summary>Live and packaged Full Demo MessagePack source/meta pairs are byte-identical and PHASE185_EVIDENCE_ROOT batch verification fails closed.</summary>
        [Fact]
        public void FullDemoMessagePackSourceAndBatchEvidenceContractsHold()
        {
            var root = TestRepoRootLocator.FindRepoRoot();
            Assert.False(string.IsNullOrWhiteSpace(root));

            var liveSource = RepoPath(root, "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.MessagePack.cs");
            var liveMeta = liveSource + ".meta";
            var packageSource = RepoPath(root, "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/TestLog.MessagePack.cs");
            var packageMeta = packageSource + ".meta";
            Assert.True(FileBytesEqual(liveSource, packageSource), "Live and packaged TestLog.MessagePack.cs must be byte-identical.");
            Assert.True(FileBytesEqual(liveMeta, packageMeta), "Live and packaged TestLog.MessagePack.cs.meta must be byte-identical.");
            Assert.True(File.Exists(RepoPath(root, "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll")));
            Assert.True(File.Exists(RepoPath(root, "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll.meta")));
            Assert.True(File.Exists(RepoPath(root, "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunMessagePackArtifactBatchCommand.cs")));
            Assert.True(File.Exists(RepoPath(root, "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunMessagePackArtifactBatchCommand.cs.meta")));

            var sandbox = Path.Combine(Path.GetTempPath(), "u2f-phase185-evidence-" + Guid.NewGuid().ToString("N"));
            try
            {
                var genDir = Path.Combine(sandbox, "generated");
                var impDir = Path.Combine(sandbox, "imported");
                var evDir = Path.Combine(sandbox, "evidence");
                Directory.CreateDirectory(genDir);
                Directory.CreateDirectory(impDir);
                Directory.CreateDirectory(evDir);
                File.WriteAllText(Path.Combine(genDir, "terun.generation-descriptor.json"), "{\"descriptorVersion\":6,\"generatorVersion\":\"6.0.0\",\"types\":[]}");
                File.WriteAllText(Path.Combine(genDir, "terun.manifest.json"), "{\"encodings\":[\"msgpack\"]}");
                File.Copy(packageSource, Path.Combine(impDir, "TestLog.MessagePack.cs"));
                File.Copy(packageMeta, Path.Combine(impDir, "TestLog.MessagePack.cs.meta"));
                File.WriteAllText(Path.Combine(evDir, "phase185-generator-evidence.json"), "{\"verdict\":\"PASS\",\"runId\":\"unit-run\"}");
                File.WriteAllText(Path.Combine(evDir, "unity-generate-1.log"), "PHASE185_BATCH_GENERATOR_PASS types=1\n");

                VerifyBatchEvidence(genDir, impDir, evDir, packageSource, packageMeta);

                File.WriteAllText(Path.Combine(evDir, "phase185-generator-evidence.json"), "{\"verdict\":\"FAIL\",\"runId\":\"unit-run\"}");
                Assert.Throws<InvalidOperationException>(() => VerifyBatchEvidence(genDir, impDir, evDir, packageSource, packageMeta));
                File.WriteAllText(Path.Combine(evDir, "phase185-generator-evidence.json"), "{\"verdict\":\"PASS\",\"verdict\":\"PASS\",\"runId\":\"unit-run\"}");
                Assert.Throws<InvalidOperationException>(() => VerifyBatchEvidence(genDir, impDir, evDir, packageSource, packageMeta));
                File.WriteAllText(Path.Combine(evDir, "phase185-generator-evidence.json"), "{\"verdict\":\"PASS\",\"runId\":\"unit-run\"}");
                File.WriteAllText(Path.Combine(evDir, "unity-generate-1.log"), "completed without marker\n");
                Assert.Throws<InvalidOperationException>(() => VerifyBatchEvidence(genDir, impDir, evDir, packageSource, packageMeta));
                File.WriteAllText(Path.Combine(evDir, "unity-generate-1.log"), "PHASE185_BATCH_GENERATOR_PASS types=1\n");
                File.WriteAllText(Path.Combine(impDir, "TestLog.MessagePack.cs"), "// drifted\n");
                Assert.Throws<InvalidOperationException>(() => VerifyBatchEvidence(genDir, impDir, evDir, packageSource, packageMeta));
            }
            finally
            {
                if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true);
            }

            var liveEvidenceRoot = Environment.GetEnvironmentVariable("PHASE185_EVIDENCE_ROOT");
            if (!string.IsNullOrWhiteSpace(liveEvidenceRoot))
            {
                var version = JObject.Parse(File.ReadAllText(RepoPath(root, "Packages/backends/dev.terun.foxglove/package.json"))).Value<string>("version");
                Assert.False(string.IsNullOrWhiteSpace(version));
                VerifyBatchEvidence(
                    RepoPath(root, "Unity2Foxglove/Assets/Generated/Terun"),
                    RepoPath(root, "build/phase185/imported-full-demo/Assets/Samples/Unity2Foxglove SDK/" + version + "/Full Demo Visualization/Scripts"),
                    liveEvidenceRoot,
                    packageSource,
                    packageMeta);
            }
        }

        private static void VerifyBatchEvidence(string generatedDir, string importedScriptsDir, string evidenceRoot, string packageSource, string packageMeta)
        {
            var descriptor = ParseStrictJson(Path.Combine(generatedDir, "terun.generation-descriptor.json"), "descriptor");
            var manifest = ParseStrictJson(Path.Combine(generatedDir, "terun.manifest.json"), "manifest");
            if (descriptor["descriptorVersion"]?.Type != JTokenType.Integer
                || descriptor.Value<int>("descriptorVersion") != 6
                || descriptor["generatorVersion"]?.Type != JTokenType.String
                || !string.Equals(descriptor.Value<string>("generatorVersion"), "6.0.0", StringComparison.Ordinal)
                || descriptor["types"]?.Type != JTokenType.Array
                || !manifest.Descendants().OfType<JValue>().Any(v => v.Type == JTokenType.String && string.Equals(v.Value<string>(), "msgpack", StringComparison.Ordinal)))
                throw new InvalidOperationException("Strict descriptor/manifest evidence does not record current typed MessagePack.");

            if (!FileBytesEqual(packageSource, Path.Combine(importedScriptsDir, "TestLog.MessagePack.cs"))
                || !FileBytesEqual(packageMeta, Path.Combine(importedScriptsDir, "TestLog.MessagePack.cs.meta")))
                throw new InvalidOperationException("Packaged and scratch-imported Full Demo MessagePack source/meta pairs are not byte-identical.");

            var evidencePath = Path.Combine(evidenceRoot, "phase185-generator-evidence.json");
            if (!File.Exists(evidencePath) || new FileInfo(evidencePath).Length > 256 * 1024)
                throw new InvalidOperationException("Bounded Editor generator evidence is missing or exceeds 256 KiB.");
            var evidence = ParseStrictJson(evidencePath, "generator evidence");
            var logs = Directory.GetFiles(evidenceRoot, "unity-generate-*.log");
            if (logs.Length > 128 || logs.Any(p => new FileInfo(p).Length > 256 * 1024))
                throw new InvalidOperationException("Generator log set exceeds capacity bounds.");
            if (!string.Equals(evidence.Value<string>("verdict"), "PASS", StringComparison.Ordinal)
                || evidence["runId"]?.Type != JTokenType.String
                || string.IsNullOrWhiteSpace(evidence.Value<string>("runId"))
                || !logs.Any(LogHasBatchPassMarker))
                throw new InvalidOperationException("Unity batch run did not leave bounded PASS evidence and terminal marker.");
        }

        private static bool LogHasBatchPassMarker(string logPath)
        {
            using (var reader = new StreamReader(File.OpenRead(logPath)))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    if (line.IndexOf("PHASE185_BATCH_GENERATOR_PASS", StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        private static JObject ParseStrictJson(string path, string label)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Required " + label + " file is missing: " + path);
            try
            {
                return JObject.Parse(File.ReadAllText(path), new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(label + " evidence must be strict JSON.", ex);
            }
        }

        private static bool FileBytesEqual(string left, string right)
            => File.Exists(left) && File.Exists(right) && File.ReadAllBytes(left).SequenceEqual(File.ReadAllBytes(right));

        private static string RepoPath(string root, string relativePath)
            => Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static McapChannel MakeChannel(string topic, ushort id, ushort schemaId, string encoding, string direction)
        {
            var channel = new McapChannel { Id = id, SchemaId = schemaId, Topic = topic, MessageEncoding = encoding };
            if (direction != null) channel.Metadata[McapRecorder.DataDirectionMetadataKey] = direction;
            return channel;
        }

        private static string BuildTerunProbeReport(string topic, byte[] remoteA, byte[] localB)
            => new JObject
            {
                ["version"] = 1,
                ["verdict"] = "PASS",
                ["selectedContract"] = new JObject { ["topic"] = topic, ["messageEncoding"] = "msgpack", ["schemaName"] = "", ["wireSchemaName"] = "" },
                ["remoteInput"] = new JObject { ["identity"] = "A", ["payloadHex"] = ToHex(remoteA) },
                ["canonicalOutput"] = new JObject
                {
                    ["identity"] = "B", ["topic"] = topic, ["directionMetadataKey"] = McapRecorder.DataDirectionMetadataKey,
                    ["direction"] = "output", ["messageEncoding"] = "msgpack", ["schemaName"] = "",
                    ["expectedSchemaId"] = 0, ["payloadHex"] = ToHex(localB), ["count"] = 1, ["remoteEcho"] = false
                }
            }.ToString(Formatting.None);

        private static byte[] MapPayload(params object[] values)
        {
            using (var writer = new FoxgloveMsgPackWriter())
            {
                writer.WriteMapHeader(values.Length / 2);
                for (var i = 0; i < values.Length; i += 2)
                {
                    writer.WriteString((string)values[i]);
                    switch (values[i + 1])
                    {
                        case int integer: writer.WriteInt32(integer); break;
                        case bool boolean: writer.WriteBool(boolean); break;
                        case string text: writer.WriteString(text); break;
                        case byte[] bytes: writer.WriteBinary(bytes); break;
                        default: throw new InvalidOperationException("Unsupported fixture value: " + values[i + 1]?.GetType());
                    }
                }
                return writer.ToArray();
            }
        }

        private static string ToHex(byte[] bytes)
            => string.Concat(bytes.Select(v => v.ToString("x2", CultureInfo.InvariantCulture)));

        private static void AssertInvalidData(Action action, string expectedSubstring)
        {
            var ex = Assert.Throws<InvalidDataException>(action);
            Assert.Contains(expectedSubstring, ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
