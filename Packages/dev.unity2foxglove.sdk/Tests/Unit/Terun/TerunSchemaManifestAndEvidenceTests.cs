// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for aggregate SDK schema manifest, replay identity modes, sidecar staging, dual-codec JSON guards, subscription catalog projection, and schema/sensor review fixes.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Foxglove.Schemas;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers neutral aggregate schema manifest, replay schema identity policy, sidecar atomic staging, dual-codec JSON domain, catalog projection, and schema/sensor hardening.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunSchemaManifestAndEvidenceTests
    {
        private const string ExpectedGlobalFixtureHash = "d4b1d5be368cc422c55cae737d4960f478c0a1e7d76d970ac0ba21d8b7cd19e0";
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";
        private const string MismatchedHash = "0000000000000000000000000000000000000000000000000000000000000000";

        /// <summary>Aggregate SDK schema manifest contains only neutral sections, deterministic hashes, and omits ROS/CDR members.</summary>
        [Fact]
        public void AggregateSchemaManifestIsNeutralDeterministicAndWritesMatchingHash()
        {
            var manifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember("Fixture", "Telemetry", "Speed", "field", "System.Single", true, false, string.Empty, "/fixture/speed", 20f, "fixture.Telemetry", (int)TerunPolicy.FixedRate, 0f, jsonFieldName: "speed", flow: (int)TerunFlow.Publish, encoding: (int)TerunEncoding.Protobuf, publishTransportIds: new[] { FoxgloveWebSocketTransport.Id })
            });
            var aggregate = Unity2FoxgloveSchemaManifestBuilder.Build(manifest);
            var json = Unity2FoxgloveSchemaManifestJsonWriter.WriteCanonical(aggregate);
            var parsed = JObject.Parse(json);

            Assert.Equal(2, aggregate.ManifestVersion);
            Assert.Equal("Unity2Foxglove", aggregate.Package);
            Assert.Equal(new[] { "terun", "protobufRegistry", "sdkTypedPublishers" }, ((JObject)parsed["sections"]).Properties().Select(p => p.Name));
            Assert.Null(parsed["sections"]["ros2MsgRegistry"]);
            Assert.True(aggregate.Sections.Terun.Present);
            Assert.Equal(1, aggregate.Sections.Terun.ContractCount);
            Assert.Equal(aggregate.Sections.ProtobufRegistry.Entries.Count, aggregate.Sections.ProtobufRegistry.EntryCount);
            Assert.Equal(64, aggregate.SectionHashes.Terun.Length);
            Assert.Equal(64, aggregate.SectionHashes.ProtobufRegistry.Length);
            Assert.Equal(64, aggregate.SectionHashes.SdkTypedPublishers.Length);
            Assert.Equal(64, aggregate.SdkSchemaManifestHash.Length);
            var typedPublishers = aggregate.Sections.SdkTypedPublishers;
            Assert.Equal(typedPublishers.Entries.Count, typedPublishers.EntryCount);
            Assert.Equal(FoxgloveSdkPublisherCatalog.Entries.Count, typedPublishers.Entries.Count);
            Assert.All(typedPublishers.Entries, entry =>
            {
                Assert.True(entry.SupportsJson || entry.SupportsProtobuf || entry.SupportsMsgPack);
                Assert.False(string.IsNullOrWhiteSpace(entry.PublisherTypeFullName));
            });
            Assert.Equal(
                typedPublishers.Entries.Select(e => e.PublisherTypeFullName).OrderBy(v => v, StringComparer.Ordinal),
                typedPublishers.Entries.Select(e => e.PublisherTypeFullName));
            Assert.Equal(json, Unity2FoxgloveSchemaManifestJsonWriter.WriteCanonical(Unity2FoxgloveSchemaManifestBuilder.Build(manifest)));
            Assert.Equal(aggregate.SdkSchemaManifestHash, parsed["sdkSchemaManifestHash"]?.ToString());

            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var memberNames = typeof(Unity2FoxgloveSchemaManifestBuilder).GetMembers(flags)
                .Concat(typeof(Unity2FoxgloveSchemaManifest).GetMembers(flags))
                .Concat(typeof(Unity2FoxgloveSchemaManifestSections).GetMembers(flags))
                .Concat(typeof(Unity2FoxgloveSchemaManifestSectionHashes).GetMembers(flags))
                .Select(m => m.Name);
            Assert.DoesNotContain(memberNames, n => n.Contains("Ros2", StringComparison.Ordinal) || n.Contains("cdr", StringComparison.OrdinalIgnoreCase));

            var root = CreateTempDir("agg-manifest");
            try
            {
                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(root, aggregate, "2026-07-29T00:00:00.0000000Z", Array.Empty<string>());
                Assert.Equal(aggregate.SdkSchemaManifestHash, File.ReadAllText(Path.Combine(root, Unity2FoxgloveSchemaManifestWriter.ManifestHashFileName), Encoding.ASCII).Trim());
                Assert.True(File.Exists(Path.Combine(root, Unity2FoxgloveSchemaManifestWriter.ManifestJsonFileName)));
            }
            finally { TryDeleteDir(root); }
        }

        /// <summary>Replay identity modes enforce Off/Warn/Strict/legacy semantics, and sidecar writer stages/publishes atomically while rejecting hostile debug overlay objects.</summary>
        [Fact]
        public void ReplayIdentityModesSidecarStagingAndDebugOverlayHostileGuardsHold()
        {
            Assert.Equal(0, (int)SchemaIdentityMode.Off);
            Assert.Equal(1, (int)SchemaIdentityMode.Warn);
            Assert.Equal(2, (int)SchemaIdentityMode.Strict);

            var root = CreateTempDir("identity-sidecar");
            try
            {
                var current = CreateRuntimeInfo(ExpectedTerunFixtureHash);
                TerunSchemaMcapMetadata.TryCreateJson(current, out var matchingJson);
                TerunSchemaMcapMetadata.TryCreateJson(CreateRuntimeInfo(MismatchedHash), out var mismatchedJson);
                var matchingPath = CreateTempMcap(root, "matching.mcap", matchingJson);
                var mismatchPath = CreateTempMcap(root, "mismatch.mcap", mismatchedJson);

                TerunSchemaInfoRegistry.ClearForTests();
                TerunSchemaInfoRegistry.RegisterGenerated(current);
                try
                {
                    var legacyLogger = new CaptureLogger();
                    using (var legacy = new ReplayController(legacyLogger))
                    {
                        legacy.Enable(mismatchPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false);
                        Assert.False(legacy.IsEnabled);
                        Assert.True(legacy.LastEnableBlockedBySchemaMismatch);
                        Assert.Contains("Replay blocked.", legacy.LastEnableFailureMessage, StringComparison.Ordinal);
                    }

                    var offLogger = new CaptureLogger();
                    using (var off = new ReplayController(offLogger))
                    {
                        off.Enable(mismatchPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false, identityMode: SchemaIdentityMode.Off);
                        Assert.True(off.IsEnabled);
                        Assert.False(off.LastEnableHadSchemaMismatch);
                        Assert.Empty(offLogger.Warnings);
                        Assert.Empty(offLogger.Errors);
                    }

                    var warnLogger = new CaptureLogger();
                    using (var warn = new ReplayController(warnLogger))
                    {
                        warn.Enable(mismatchPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false, identityMode: SchemaIdentityMode.Warn);
                        Assert.True(warn.IsEnabled);
                        Assert.True(warn.LastEnableHadSchemaMismatch);
                        Assert.False(warn.LastEnableBlockedBySchemaMismatch);
                        Assert.Contains(warnLogger.Warnings, w => w.Contains("Terun replay schema mismatch.", StringComparison.Ordinal)
                            && w.Contains("Recorded: 000000000000", StringComparison.Ordinal)
                            && w.Contains("Current:  b35e6b56c8dd", StringComparison.Ordinal));
                    }

                    var strictLogger = new CaptureLogger();
                    using (var strict = new ReplayController(strictLogger))
                    {
                        strict.Enable(mismatchPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false, identityMode: SchemaIdentityMode.Strict);
                        Assert.False(strict.IsEnabled);
                        Assert.True(strict.LastEnableBlockedBySchemaMismatch);
                        Assert.Contains(strictLogger.Errors, e => e.Contains("Replay blocked.", StringComparison.Ordinal));
                    }

                    var matchLogger = new CaptureLogger();
                    using (var match = new ReplayController(matchLogger))
                    {
                        match.Enable(matchingPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false, identityMode: SchemaIdentityMode.Warn);
                        Assert.True(match.IsEnabled);
                        Assert.False(match.LastEnableHadSchemaMismatch);
                    }
                }
                finally { TerunSchemaInfoRegistry.ClearForTests(); }

                var currentRoot = Path.Combine(root, "current");
                WriteEvidence(currentRoot, includeAggregateHash: false, includeDescriptor: false);
                var mcapPath = Path.Combine(root, "rec.mcap");
                File.WriteAllText(mcapPath, "mcap");
                var sidecarRoot = Path.ChangeExtension(mcapPath, ".schema");
                var strictIncomplete = SchemaEvidenceSidecarWriter.StageSidecar(mcapPath, currentRoot, SchemaIdentityMode.Strict, requireComplete: true);
                Assert.False(strictIncomplete.Success);
                Assert.False(strictIncomplete.Complete);
                Assert.False(Directory.Exists(sidecarRoot));
                Assert.Empty(Directory.EnumerateDirectories(root, "*.tmp-*"));
                Assert.Contains(strictIncomplete.Warnings, w => w.Contains("unity2foxglove.schema-manifest.hash", StringComparison.Ordinal));

                var incompleteWarn = SchemaEvidenceSidecarWriter.WriteSidecar(mcapPath, currentRoot, SchemaIdentityMode.Warn, requireComplete: false);
                Assert.True(incompleteWarn.Success);
                Assert.False(incompleteWarn.Complete);
                Assert.Contains(incompleteWarn.Warnings, w => w.Contains("unity2foxglove.schema-manifest.hash", StringComparison.Ordinal));
                Directory.Delete(sidecarRoot, recursive: true);

                var incompleteStrictWrite = SchemaEvidenceSidecarWriter.WriteSidecar(mcapPath, currentRoot, SchemaIdentityMode.Strict, requireComplete: true);
                Assert.False(incompleteStrictWrite.Success);
                Assert.False(incompleteStrictWrite.Complete);
                Assert.Contains(incompleteStrictWrite.Warnings, w => w.Contains("unity2foxglove.schema-manifest.hash", StringComparison.Ordinal));

                Directory.CreateDirectory(sidecarRoot);
                var sentinel = Path.Combine(sidecarRoot, "sentinel.txt");
                File.WriteAllText(sentinel, "previous");
                Assert.False(SchemaEvidenceSidecarWriter.StageSidecar(mcapPath, currentRoot, SchemaIdentityMode.Strict, requireComplete: true).Success);
                Assert.Equal("previous", File.ReadAllText(sentinel));

                WriteEvidence(currentRoot, includeAggregateHash: true, includeDescriptor: false);
                var strictOptionalMissing = SchemaEvidenceSidecarWriter.StageSidecar(mcapPath, currentRoot, SchemaIdentityMode.Strict, requireComplete: true);
                Assert.True(strictOptionalMissing.Success && strictOptionalMissing.Complete);
                Assert.Contains(strictOptionalMissing.Warnings, w => w.Contains("Optional schema evidence file missing", StringComparison.Ordinal));
                Assert.True(File.Exists(sentinel));
                if (!string.IsNullOrEmpty(strictOptionalMissing.TemporaryDirectory) && Directory.Exists(strictOptionalMissing.TemporaryDirectory))
                    Directory.Delete(strictOptionalMissing.TemporaryDirectory, recursive: true);

                var staged = SchemaEvidenceSidecarWriter.StageSidecar(mcapPath, currentRoot, SchemaIdentityMode.Warn, requireComplete: false);
                Assert.True(staged.Success && staged.Complete);
                Assert.Contains(staged.Warnings, w => w.Contains("Optional schema evidence file missing", StringComparison.Ordinal));
                Assert.True(File.Exists(sentinel));
                Assert.True(SchemaEvidenceSidecarWriter.PublishStagedSidecar(staged, out _));
                Assert.False(File.Exists(sentinel));
                var index = JObject.Parse(File.ReadAllText(Path.Combine(sidecarRoot, "schema-evidence.json")));
                Assert.Equal(1, (int)index["version"]);
                Assert.Equal(Path.GetFileName(mcapPath), (string)index["mcapFile"]);
                Assert.Equal("Warn", (string)index["identityMode"]);
                Assert.True((bool)index["complete"]);
                Assert.Equal(ExpectedTerunFixtureHash, (string)index["terun"]["globalManifestHash"]);
                Assert.Equal(MismatchedHash, (string)index["unity2Foxglove"]["sdkSchemaManifestHash"]);
            }
            finally { TryDeleteDir(root); }

            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/hostile", "test", "bad", new HostileObject(), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/hostile", "test", "bad", new ThrowingEnumerable(), null, out _));
            var fixedManifest = TerunManifestBuilder.Build(new[] { new TerunManifestMember("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", 10f, "", 1, 0.001f) });
            Assert.Equal(ExpectedGlobalFixtureHash, fixedManifest.GlobalManifestHash);
        }

        /// <summary>Dual-codec JSON rejects non-finite/undeclared/overflowing values, directional policy migration stays idempotent, and subscription catalog projects unambiguous providers.</summary>
        [Fact]
        public void DualCodecJsonDirectionalPolicyMigrationAndCatalogProjectionHold()
        {
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"value\":1e400}"), "value", out double _, out _));
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"value\":1,\"unexpected\":2}"), "value", out double _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"state\":{\"Reading\":1.25,\"Ratio\":2.5},\"unexpected\":2}"), "state", out FloatingProbe _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"state\":{\"Reading\":1.25,\"Ratio\":2.5,\"unexpected\":2}}"), "state", out FloatingProbe _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"state\":{\"Reading\":\"NaN\",\"Ratio\":\"Infinity\"}}"), "state", out FloatingProbe _, out _));
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"position\":{\"x\":1,\"y\":2,\"z\":3,\"unexpected\":4}}"), "position", out UnityEngine.Vector3 _, out _));

            var sb = new StringBuilder();
            TerunInboundJson.AppendObject(sb, new FloatingProbe { Reading = float.NaN, Ratio = double.PositiveInfinity });
            var encoded = sb.ToString();
            Assert.Contains("\"Reading\":null", encoded, StringComparison.Ordinal);
            Assert.Contains("\"Ratio\":null", encoded, StringComparison.Ordinal);

            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"sec\":1,\"nsec\":1500000000}}"), "value", out FoxgloveTime t1, out _));
            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"nsec\":1500000000,\"sec\":1}}"), "value", out FoxgloveTime t2, out _));
            Assert.Equal(2UL, t1.Sec);
            Assert.Equal(500_000_000U, t1.Nsec);
            Assert.Equal(t1.Sec, t2.Sec);
            Assert.Equal(t1.Nsec, t2.Nsec);
            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"sec\":-1,\"nsec\":2500000000}}"), "value", out FoxgloveDuration d1, out _));
            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"nsec\":2500000000,\"sec\":-1}}"), "value", out FoxgloveDuration d2, out _));
            Assert.Equal(1L, d1.Sec);
            Assert.Equal(500_000_000U, d1.Nsec);
            Assert.Equal(d1.Sec, d2.Sec);
            Assert.Equal(d1.Nsec, d2.Nsec);
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"sec\":18446744073709551615,\"nsec\":1000000000}}"), "value", out FoxgloveTime _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"nsec\":1000000000,\"sec\":18446744073709551615}}"), "value", out FoxgloveTime _, out _));

            var version = 0; var pub = TerunEncoding.Protobuf; var sub = TerunEncoding.Protobuf;
            TerunEncodingPolicyMigration.Migrate(ref version, TerunEncoding.JSON, ref pub, ref sub);
            Assert.Equal(1, version); Assert.Equal(TerunEncoding.JSON, pub); Assert.Equal(TerunEncoding.JSON, sub);
            TerunEncodingPolicyMigration.Migrate(ref version, TerunEncoding.Protobuf, ref pub, ref sub);
            Assert.Equal(TerunEncoding.JSON, pub); Assert.Equal(TerunEncoding.JSON, sub);

            var state = new TerunSubscriptionSessionState();
            var provider = new TerunTransportId("unity2foxglove.policy");
            var delivery = new TerunDeliveryPolicy(TerunDeliveryReliability.Reliable, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepLast, 7);
            var snapshot = state.BeginIfNeeded(provider, TerunEncoding.MessagePack, delivery, 120, 37, 8 * 1024 * 1024);
            Assert.True(snapshot.SubscriptionsEnabled);
            Assert.Equal(provider, snapshot.DefaultProvider);
            Assert.Equal(TerunEncoding.MessagePack, snapshot.WebSocketEncoding);
            Assert.Equal(37, snapshot.DefaultSubscribeRateHz);

            const string archiveId = "demo.archive";
            var wsId = FoxgloveWebSocketTransport.Id;
            var pubIds = new[] { archiveId, wsId };
            var fields = new[] { new TerunSchemaFieldInfo("value", "_value", "field", "int32", false, false, false, 1) };
            JArray Project(string defaultId, params (string Enc, string Pid)[] variants)
            {
                var contracts = variants.Select(v => new TerunSchemaContractInfo("Demo.Input", "/input", "input", v.Enc, "c", "b", "p", "FixedRate", 10f, 0f, fields, flow: "PublishAndSubscribe", publishTransportIds: pubIds, subscribeTransportId: v.Pid)).ToArray();
                var m = new TerunSchemaManifestInfo(5, "Unity2Foxglove", "Terun", 5, "g", "t", new[] { new TerunSchemaTypeInfo("Demo.Input", contracts) }, "s", new[] { new TerunSchemaSubscriptionBindingInfo("Demo.Input", "_value", "/input", "PublishAndSubscribe", null, wsId, "inherit", "inherit", "inherit", 0, supportsWebSocket: true) });
                return (JArray)TerunSubscriptionCatalog.BuildResponse(m, true, TerunEncoding.JSON, TerunEncoding.JSON, defaultId, 60, "/input", includeDescriptor: false)["contracts"];
            }
            Assert.Single(Project(wsId, ("json", null)));
            Assert.Single(Project(archiveId, ("json", wsId)));
            Assert.Empty(Project(archiveId, ("json", null)));
            Assert.Empty(Project(wsId, ("json", archiveId)));
            Assert.Throws<ArgumentException>(() => Project("invalid provider", ("json", null)));
        }

        /// <summary>Descriptor ordering, cached IMU descriptor bytes, PointCloud2 overflow/layout caching, case-insensitive registry lookup, raw image trim, and Draco null rejection hold.</summary>
        [Fact]
        public void DescriptorOrderingSchemaRegistryAndSensorHardeningHold()
        {
            var registry = ProtobufSchemaRegistryLoader.FromDefault(new DefaultSchemaRegistry());
            var checkedSubsets = 0;
            foreach (var name in registry.SchemaNames)
            {
                var bytes = registry.GetFileDescriptorSet(name);
                if (bytes == null || bytes.Length == 0) continue;
                var subset = FileDescriptorSet.Parser.ParseFrom(bytes);
                var positions = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < subset.File.Count; i++)
                    Assert.True(positions.TryAdd(subset.File[i].Name, i));
                foreach (var file in subset.File)
                    foreach (var dep in file.Dependency)
                        if (positions.TryGetValue(dep, out var depIdx))
                            Assert.True(depIdx < positions[file.Name], $"Dependency {dep} must precede {file.Name} in {name}");
                checkedSubsets++;
            }
            Assert.True(checkedSubsets >= 40);

            Assert.Same(ImuSchema.FileDescriptorSetData, ImuSchema.FileDescriptorSetData);
            var overflowEx = Assert.Throws<ArgumentOutOfRangeException>(() => new PackedPointCloudFrame(0UL, "map", 1U, uint.MaxValue, Array.Empty<PointCloudPackedField>(), 2U, Array.Empty<byte>(), true));
            Assert.Equal("width", overflowEx.ParamName);

            var pts = new[] { new VirtualLidarPointData { IsValid = 1 } };
            var first = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(pts, emitAbsoluteTimeNs: false);
            var second = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(pts, emitAbsoluteTimeNs: false);
            var timed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(pts, emitAbsoluteTimeNs: true);
            Assert.Same(first.Fields, second.Fields);
            Assert.False(first.Fields is PointCloudPackedField[]);
            Assert.Equal(7, first.Fields.Count);
            Assert.Equal(8, timed.Fields.Count);

            var schemaReg = new DefaultSchemaRegistry();
            schemaReg.Register(new SchemaEntry { Name = "mixed.Encoding", Encoding = "ProToBuF" });
            Assert.True(schemaReg.TryGetSchema("mixed.Encoding", "PROTOBUF", out var entry));
            Assert.Equal("protobuf", entry.Encoding);

            Assert.Equal("rgb8", new SensorRawImageFrame(0UL, "camera", 1, 1, new byte[3], " RGB8 ").Encoding);
            Assert.False(DracoPointCloudNativeEncoder.TryEncode(null, out var payload, out var error));
            Assert.Null(payload);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        private static TerunSchemaManifestInfo CreateRuntimeInfo(string terunHash)
            => new TerunSchemaManifestInfo(1, "Unity2Foxglove", "Terun", 1, terunHash, terunHash, Array.Empty<TerunSchemaTypeInfo>());

        private static string CreateTempMcap(string dir, string name, string metadataJson)
        {
            var path = Path.Combine(dir, name);
            using var fs = File.Create(path);
            using var rec = new McapRecorder(fs, leaveOpen: true);
            rec.AddChannel(1, "/schema/test", "json", "Test.Msg", "jsonschema", "{\"type\":\"object\"}");
            rec.WriteMessage(1, 10UL, Encoding.UTF8.GetBytes("{}"));
            rec.WriteMetadata(TerunSchemaMcapMetadata.MetadataName, metadataJson);
            rec.Close();
            return path;
        }

        private static void WriteEvidence(string root, bool includeAggregateHash, bool includeDescriptor)
        {
            var terun = Path.Combine(root, "Terun");
            var agg = Path.Combine(root, "Unity2Foxglove");
            Directory.CreateDirectory(terun);
            Directory.CreateDirectory(agg);
            File.WriteAllText(Path.Combine(terun, "terun.manifest.json"), "{}");
            File.WriteAllText(Path.Combine(terun, "terun.manifest.hash"), ExpectedTerunFixtureHash + "\n");
            File.WriteAllText(Path.Combine(terun, "terun.manifest.report.json"), "{}");
            File.WriteAllText(Path.Combine(terun, "TerunSchemaInfo.g.cs"), "// info\n");
            if (includeDescriptor) File.WriteAllText(Path.Combine(terun, "terun.generation-descriptor.json"), "{}");
            File.WriteAllText(Path.Combine(agg, "unity2foxglove.schema-manifest.json"), "{}");
            if (includeAggregateHash) File.WriteAllText(Path.Combine(agg, "unity2foxglove.schema-manifest.hash"), MismatchedHash + "\n");
            File.WriteAllText(Path.Combine(agg, "unity2foxglove.schema-manifest.report.json"), "{}");
        }

        private static string CreateTempDir(string tag)
        {
            var path = Path.Combine(Path.GetTempPath(), $"u2f-w4c2-{tag}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TryDeleteDir(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }

        private sealed class FloatingProbe { public float Reading { get; set; } public double Ratio { get; set; } }
        private sealed class HostileObject { public string Value => throw new InvalidOperationException("must not be read"); }
        private sealed class ThrowingEnumerable : IEnumerable { public IEnumerator GetEnumerator() => throw new InvalidOperationException("must not throw"); }
        private sealed class FixedClock : IFoxgloveClock { private readonly ulong _ns; public FixedClock(ulong ns) => _ns = ns; public ulong NowNs => _ns; }
        private sealed class CaptureLogger : IFoxgloveLogger
        {
            public readonly List<string> Warnings = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public void LogInfo(string message) { }
            public void LogWarning(string message) => Warnings.Add(message);
            public void LogError(string message) => Errors.Add(message);
        }
    }
}
