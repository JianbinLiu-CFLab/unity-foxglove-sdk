// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class ReplaySchemaIdentityTests
    {
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";
        private const string MismatchedHash = "0000000000000000000000000000000000000000000000000000000000000000";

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

        /// <summary>Replay identity modes enforce Off/Warn/Strict/legacy semantics, and sidecar writer stages/publishes atomically while rejecting hostile debug overlay objects.</summary>
        [Fact]
        public void ReplayIdentityModesAndSidecarStagingEnforcePolicy()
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
