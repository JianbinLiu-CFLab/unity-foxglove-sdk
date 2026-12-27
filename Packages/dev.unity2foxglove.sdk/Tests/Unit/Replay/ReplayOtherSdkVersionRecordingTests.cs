// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Collection("TerunSchemaRegistry")]
    public sealed class ReplayOtherSdkVersionRecordingTests
    {
        private const string OtherVersionRecord = "unity2foxglove.earlier.schema";
        private const string OtherVersionJson =
            "{\"schemaMetadataVersion\":4,\"globalManifestHash\":\"earlier-hash\",\"manifestHash\":\"x\",\"contracts\":[]}";
        private const string UnrelatedRecord = "unity2foxglove.myplugin.schema";

        [Theory]
        [InlineData(SchemaIdentityMode.Strict, true, false)]
        [InlineData(SchemaIdentityMode.Compatible, true, false)]
        [InlineData(SchemaIdentityMode.Warn, false, false)]
        [InlineData(SchemaIdentityMode.Strict, true, true)]
        [InlineData(SchemaIdentityMode.Warn, false, true)]
        public void SchemaRecordOfAnotherSdkVersionIsAMismatch(SchemaIdentityMode mode, bool blocked, bool matchingSdkHash)
        {
            WithRecording(
                recorder =>
                {
                    recorder.WriteMetadata(OtherVersionRecord, OtherVersionJson);
                    if (matchingSdkHash)
                        WriteMatchingSdkRecord(recorder);
                },
                path =>
                {
                    using var engine = new McapReplayEngine();
                    engine.Load(path);
                    var guard = ReplaySchemaGuard.EvaluateWithMode(engine, mode, new DefaultSchemaRegistry());
                    Assert.Equal(TerunReplaySchemaGuardState.Mismatch, guard.State);
                    Assert.Equal(blocked, guard.IsBlocking);
                    Assert.Equal("earlier-hash", guard.RecordedGlobalManifestHash);
                });
        }

        [Theory]
        [InlineData(SchemaIdentityMode.Strict, false, true)]
        [InlineData(SchemaIdentityMode.Warn, true, true)]
        [InlineData(SchemaIdentityMode.Off, true, false)]
        public void ReplayControllerAppliesTheIdentityModeToAnotherSdkVersion(
            SchemaIdentityMode mode, bool enabled, bool mismatch)
        {
            WithRecording(
                recorder =>
                {
                    recorder.WriteMetadata(OtherVersionRecord, OtherVersionJson);
                    WriteMatchingSdkRecord(recorder);
                },
                path =>
                {
                    using var controller = new ReplayController(new ConsoleLogger(), null, null, new DefaultSchemaRegistry());
                    controller.Enable(path, mode);
                    Assert.Equal(enabled, controller.IsEnabled);
                    Assert.Equal(mismatch, controller.LastEnableHadSchemaMismatch);
                    Assert.Equal(!enabled, controller.LastEnableBlockedBySchemaMismatch);
                });
        }

        [Theory]
        [InlineData("{\"schemaMetadataVersion\":1,\"globalManifestHash\":\"earlier-hash\",\"manifestHash\":\"x\",\"contracts\":[{\"topic\":\"/a\"}]}")]
        [InlineData("{\"schemaMetadataVersion\":2,\"globalManifestHash\":\"earlier-hash\",\"manifestHash\":\"x\",\"contracts\":[{\"topic\":\"/a\",\"fields\":[]}]}")]
        [InlineData("{\"schemaMetadataVersion\":3,\"globalManifestHash\":\"earlier-hash\",\"manifestHash\":\"x\",\"contracts\":[],\"sdkWireSchemaHash\":\"y\"}")]
        public void SchemaRecordsOfAllEarlierFormatsAreRecognized(string json)
        {
            WithRecording(
                recorder => recorder.WriteMetadata(OtherVersionRecord, json),
                path =>
                {
                    using var engine = new McapReplayEngine();
                    engine.Load(path);
                    var guard = ReplaySchemaGuard.EvaluateWithMode(engine, SchemaIdentityMode.Strict);
                    Assert.True(guard.IsBlocking);
                    Assert.Equal("earlier-hash", guard.RecordedGlobalManifestHash);
                });
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("not json")]
        [InlineData("{\"schemaMetadataVersion\":4,\"contracts\":[]}")]
        [InlineData("{\"globalManifestHash\":\"hash\",\"manifestHash\":\"x\",\"contracts\":[]}")]
        public void UnrelatedMetadataWithASimilarNameDoesNotAffectReplay(string value)
        {
            WithRecording(
                recorder => recorder.WriteMetadata(UnrelatedRecord, value),
                path =>
                {
                    foreach (var mode in new[] { SchemaIdentityMode.Strict, SchemaIdentityMode.Compatible, SchemaIdentityMode.Warn })
                    {
                        using var controller = new ReplayController(new ConsoleLogger(), null, null, new DefaultSchemaRegistry());
                        controller.Enable(path, mode);
                        Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                        Assert.False(controller.LastEnableHadSchemaMismatch);
                    }

                    using var loader = new McapDataLoader(path);
                    Assert.Contains(loader.Initialize().Problems, problem => problem.Code == "TerunSchemaMetadataMissing");
                });
        }

        [Fact]
        public void UnrelatedMetadataDoesNotHideASchemaRecordOfAnotherSdkVersion()
        {
            WithRecording(
                recorder =>
                {
                    recorder.WriteMetadata(UnrelatedRecord, "{}");
                    recorder.WriteMetadata(OtherVersionRecord, OtherVersionJson);
                },
                path =>
                {
                    using var engine = new McapReplayEngine();
                    engine.Load(path);
                    Assert.True(ReplaySchemaGuard.EvaluateWithMode(engine, SchemaIdentityMode.Strict).IsBlocking);

                    using var loader = new McapDataLoader(path);
                    Assert.Contains(loader.Initialize().Problems, problem => problem.Code == "TerunSchemaMetadataMismatch");
                });
        }

        [Fact]
        public void SchemaRecordOfAnotherSdkVersionIsFoundWithoutAMetadataIndex()
        {
            var path = TempPath();
            try
            {
                using (var stream = File.Create(path))
                using (var writer = new McapWriter(stream))
                {
                    writer.WriteMagic();
                    writer.WriteHeader("", "unity2foxglove");
                    writer.WriteMetadata(UnrelatedRecord, new Dictionary<string, string> { ["key"] = "x" });
                    writer.WriteMetadata(OtherVersionRecord, new Dictionary<string, string> { ["value"] = OtherVersionJson });
                    writer.WriteDataEnd();
                    var summary = new McapFileSummary { Statistics = new McapStatistics { MetadataCount = 2 } };
                    McapSummarySerializer.WriteSummaryAndFooter(writer, summary, true, true);
                    writer.WriteMagic();
                    writer.Flush();
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                Assert.True(ReplaySchemaGuard.EvaluateWithMode(engine, SchemaIdentityMode.Strict).IsBlocking);

                using var loader = new McapDataLoader(path);
                Assert.Contains(loader.Initialize().Problems, problem => problem.Code == "TerunSchemaMetadataMismatch");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void RecordingOfAnotherProgramKeepsReplayingInStrictMode()
        {
            WithRecording(
                recorder =>
                {
                    recorder.WriteMetadata("example.robot.schema", "{}");
                    recorder.WriteMetadata("foxglove.parameters", "{}");
                },
                path =>
                {
                    using (var engine = new McapReplayEngine())
                    {
                        engine.Load(path);
                        var guard = ReplaySchemaGuard.EvaluateWithMode(engine, SchemaIdentityMode.Strict);
                        Assert.Equal(TerunReplaySchemaGuardState.MissingRecorded, guard.State);
                        Assert.False(guard.IsBlocking);
                    }

                    using var controller = new ReplayController(new ConsoleLogger(), null, null, new DefaultSchemaRegistry());
                    controller.Enable(path, SchemaIdentityMode.Strict);
                    Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                    Assert.False(controller.LastEnableHadSchemaMismatch);
                });
        }

        [Theory]
        [InlineData(OtherVersionRecord, "TerunSchemaMetadataMismatch")]
        [InlineData("example.robot.schema", "TerunSchemaMetadataMissing")]
        public void DataLoaderReportsASchemaRecordOfAnotherSdkVersion(string recordName, string expectedCode)
        {
            WithRecording(
                recorder => recorder.WriteMetadata(recordName, OtherVersionJson),
                path =>
                {
                    using var loader = new McapDataLoader(path);
                    var codes = loader.Initialize().Problems.Select(problem => problem.Code)
                        .Where(code => code != null && code.StartsWith("TerunSchemaMetadata", StringComparison.Ordinal));
                    Assert.Equal(new[] { expectedCode }, codes);
                });
        }

        private static void WriteMatchingSdkRecord(McapRecorder recorder)
        {
            Assert.True(SdkWireSchemaIdentity.TryCompute(new DefaultSchemaRegistry(), Array.Empty<McapSchema>(), out var hash));
            Assert.True(SdkWireSchemaMcapMetadata.TryCreateJson(hash, out var json));
            recorder.WriteMetadata(SdkWireSchemaMcapMetadata.MetadataName, json);
        }

        private static void WithRecording(Action<McapRecorder> writeMetadata, Action<string> verify)
        {
            var path = TempPath();
            try
            {
                using (var stream = File.Create(path))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, "/robot/state", "msgpack", "", "", "");
                    recorder.WriteMessage(1, 10UL, new byte[] { 0x80 });
                    writeMetadata(recorder);
                    recorder.Close();
                }

                verify(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string TempPath()
            => Path.Combine(Path.GetTempPath(), "u2f-other-version-" + Guid.NewGuid().ToString("N") + ".mcap");
    }
}
