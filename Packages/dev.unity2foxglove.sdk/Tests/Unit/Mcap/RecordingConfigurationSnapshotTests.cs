// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Runtime recording configuration, parameter metadata and stop finalization.

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.UnitTests.Core.Session;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Records runtime sessions with the latest configuration and finalizes them on stop.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class RecordingConfigurationSnapshotTests
    {
        /// <summary>Parameter changes are recorded as metadata with the stable name, type, value and timestamp fields.</summary>
        [Fact]
        public void ParameterChangesAreRecordedWithTheStableMetadataFields()
        {
            RunRecordingScenario((runtime, directory) =>
            {
                var path = Path.Combine(directory, "parameters.mcap");
                runtime.RegisterParameter("/snapshot/gain", 1, "number", writable: true);
                runtime.EnableRecording(path);
                runtime.Start("snapshot-parameters", port: 0);

                Assert.True(runtime.TrySetParameter("/snapshot/gain", 7));
                runtime.Stop();

                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                var entries = reader.MetadataIndexes
                    .Where(index => index.Name == "foxglove.parameters")
                    .Select(index => reader.ReadMetadata(index))
                    .ToArray();
                var entry = Assert.Single(entries);
                var json = JObject.Parse(Assert.Single(entry.Metadata.Values));
                Assert.Equal(
                    new[] { "name", "type", "value", "timestamp" },
                    json.Properties().Select(property => property.Name).ToArray());
                Assert.Equal("/snapshot/gain", (string)json["name"]);
                Assert.Equal("number", (string)json["type"]);
                Assert.Equal(7, (int)json["value"]);
                Assert.True((ulong)json["timestamp"] > 0);
            });
        }

        /// <summary>The latest enable call supplies the path, writer options and coordinate modes of the next recording.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LatestEnableSuppliesPathOptionsAndCoordinateModesTogether(bool singleCoordinateMode)
        {
            var transport = new FoxgloveSessionWireTests.WireSessionTransport();
            RunRecordingScenario((runtime, directory) =>
            {
                var firstPath = Path.Combine(directory, "first.mcap");
                var latestPath = Path.Combine(directory, "latest.mcap");
                runtime.EnableRecording(firstPath, new McapWriterOptions { Compression = "" }, "first-output", "first-input");
                var options = new McapWriterOptions { Compression = "lz4" };
                if (singleCoordinateMode)
                    runtime.EnableRecording(latestPath, options, "latest-output");
                else
                    runtime.EnableRecording(latestPath, options, "latest-output", "latest-input");
                runtime.Start("snapshot-configuration", port: 0);
                runtime.RegisterRecordingOnlyChannel(new AdvertiseChannel
                {
                    Id = 1,
                    Topic = "/snapshot/output",
                    Encoding = "json",
                    SchemaName = "",
                    SchemaEncoding = "",
                    Schema = ""
                });
                Assert.True(runtime.PublishRecordingOnly(1, new byte[] { 0x7b, 0x7d }, 10));
                transport.ConnectWireClient(7);
                transport.ReceiveWireText(7, "{\"op\":\"advertise\",\"channels\":[{\"id\":2,\"topic\":\"/snapshot/input\",\"encoding\":\"json\"}]}");
                transport.ReceiveWireBinary(7, new byte[] { ClientOpcode.MessageData, 2, 0, 0, 0, 0x7b, 0x7d });

                runtime.Stop();

                Assert.False(File.Exists(firstPath));
                using var reader = McapIndexedReader.OpenRead(latestPath, McapSequentialReadLimits.UnlimitedForTests);
                var channel = Assert.Single(reader.Summary.Channels, candidate => candidate.Topic == "/snapshot/output");
                Assert.Equal("latest-output", channel.Metadata[McapRecorder.CoordinateModeMetadataKey]);
                var input = Assert.Single(reader.Summary.Channels, candidate => candidate.Topic == "/snapshot/input");
                Assert.Equal("input", input.Metadata[McapRecorder.DataDirectionMetadataKey]);
                Assert.Equal(singleCoordinateMode ? "latest-output" : "latest-input", input.Metadata[McapRecorder.CoordinateModeMetadataKey]);
                Assert.NotEmpty(reader.Summary.ChunkIndexes);
                Assert.All(reader.Summary.ChunkIndexes, chunk => Assert.Equal("lz4", chunk.Compression));
            }, transport);
        }

        /// <summary>The latest enable call replaces both coordinate modes of the recording controller.</summary>
        [Fact]
        public void LatestEnableReplacesBothCoordinateModes()
        {
            using var controller = new RecordingController(null);

            controller.Enable("first.mcap", new McapWriterOptions(), "first-output", "first-input");
            controller.Enable("latest.mcap", new McapWriterOptions(), "latest-output", "latest-input");

            Assert.Equal("latest-output", controller.OutputCoordinateMode);
            Assert.Equal("latest-input", controller.InputCoordinateMode);
        }

        /// <summary>Stopping the runtime finalizes an active recording with its messages and summary.</summary>
        [Fact]
        public void RuntimeStopFinalizesTheActiveRecording()
        {
            RunRecordingScenario((runtime, directory) =>
            {
                var path = Path.Combine(directory, "stop.mcap");
                runtime.EnableRecording(path);
                runtime.Start("snapshot-stop", port: 0);
                runtime.RegisterRecordingOnlyChannel(new AdvertiseChannel
                {
                    Id = 1,
                    Topic = "/snapshot/stop",
                    Encoding = "json",
                    SchemaName = "",
                    SchemaEncoding = "",
                    Schema = ""
                });
                Assert.True(runtime.PublishRecordingOnly(1, new byte[] { 0x7b, 0x7d }, 10));

                runtime.Stop();

                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                Assert.NotNull(reader.Summary.Statistics);
                Assert.Equal(1UL, reader.Summary.Statistics.MessageCount);
            });
        }

        private static void RunRecordingScenario(Action<FoxgloveRuntime, string> scenario, IFoxgloveTransport transport = null)
        {
            var directory = Path.Combine(Path.GetTempPath(), "u2f-recording-snapshot-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var runtime = transport == null ? new FoxgloveRuntime() : new FoxgloveRuntime(transport, null, new DefaultSchemaRegistry());
            try
            {
                scenario(runtime, directory);
            }
            finally
            {
                ((IDisposable)runtime).Dispose();
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
