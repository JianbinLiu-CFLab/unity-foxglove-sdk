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
        [Fact]
        public void LatestEnableSuppliesPathOptionsAndCoordinateModesTogether()
        {
            RunRecordingScenario((runtime, directory) =>
            {
                var firstPath = Path.Combine(directory, "first.mcap");
                var latestPath = Path.Combine(directory, "latest.mcap");
                runtime.EnableRecording(firstPath, new McapWriterOptions { Compression = "" }, "first-output", "first-input");
                runtime.EnableRecording(latestPath, new McapWriterOptions { Compression = "lz4" }, "latest-output", "latest-input");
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

                runtime.Stop();

                Assert.False(File.Exists(firstPath));
                using var reader = McapIndexedReader.OpenRead(latestPath, McapSequentialReadLimits.UnlimitedForTests);
                var channel = Assert.Single(reader.Summary.Channels, candidate => candidate.Topic == "/snapshot/output");
                Assert.Equal("latest-output", channel.Metadata[McapRecorder.CoordinateModeMetadataKey]);
                Assert.NotEmpty(reader.Summary.ChunkIndexes);
                Assert.All(reader.Summary.ChunkIndexes, chunk => Assert.Equal("lz4", chunk.Compression));
            });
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

        private static void RunRecordingScenario(Action<FoxgloveRuntime, string> scenario)
        {
            var directory = Path.Combine(Path.GetTempPath(), "u2f-recording-snapshot-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var runtime = new FoxgloveRuntime(new RecordingSnapshotTransport(), new SystemClock(), new DefaultSchemaRegistry());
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

    /// <summary>Transport that accepts every frame and never reports clients.</summary>
    internal sealed class RecordingSnapshotTransport : IFoxgloveTransport
    {
        public bool IsRunning { get; private set; }

        public event Action<uint> OnClientConnected { add { } remove { } }
        public event Action<uint> OnClientDisconnected { add { } remove { } }
        public event Action<uint, string> OnTextReceived { add { } remove { } }
        public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }

        public void Start(string host, int port) => IsRunning = true;

        public void Stop() => IsRunning = false;

        public void SendText(uint clientId, string json)
        {
        }

        public void SendBinary(uint clientId, byte[] data)
        {
        }

        public void BroadcastText(string json)
        {
        }

        public void BroadcastBinary(byte[] data)
        {
        }

        void IDisposable.Dispose() => IsRunning = false;
    }
}
