// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tools/terun_dev_cli
// Purpose: Generates and strictly inspects a full-schema ROS 2 .msg + CDR MCAP smoke file.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity2Foxglove.Ros2Bridge;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;

namespace Terun.DevCli
{
    /// <summary>Generates and validates full-schema ROS 2 CDR smoke MCAP files.</summary>
    internal static class Ros2FullSchemaMcapTool
    {
        private const ulong SampleTimeNs = 1_700_093_000_000_000_000UL;

        /// <summary>Writes one deterministic ROS 2 CDR sample per catalog schema to <paramref name="outputPath"/>.</summary>
        public static void Generate(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output path is required.", nameof(outputPath));

            var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var registry = new DefaultSchemaRegistry();
            Ros2MsgSchemasSetup.RegisterSchemas(registry);
            using var stream = File.Create(outputPath);
            WriteAllSchemaMcap(stream, registry, BuildSamples());
        }

        /// <summary>Strictly verifies that <paramref name="inputPath"/> contains every ROS 2 catalog schema with CDR payloads.</summary>
        public static void Inspect(string inputPath)
        {
            if (string.IsNullOrWhiteSpace(inputPath))
                throw new ArgumentException("Input path is required.", nameof(inputPath));

            var fullPath = Path.GetFullPath(inputPath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("ROS2 full-schema MCAP was not found.", fullPath);

            using var indexed = McapIndexedReader.OpenRead(fullPath);
            var expectedSchemaNames = new HashSet<string>(FoxgloveRos2MsgSchemaCatalog.Entries.Select(e => e.SchemaName));
            var actualSchemaNames = new HashSet<string>(indexed.Schemas.Select(schema => schema.Name));
            var messages = indexed.ReadMessages();

            if (indexed.Schemas.Count != expectedSchemaNames.Count)
                throw new InvalidOperationException($"Expected {expectedSchemaNames.Count} schemas, found {indexed.Schemas.Count}.");
            if (indexed.Channels.Count != expectedSchemaNames.Count)
                throw new InvalidOperationException($"Expected {expectedSchemaNames.Count} channels, found {indexed.Channels.Count}.");
            if (messages.Count != expectedSchemaNames.Count)
                throw new InvalidOperationException($"Expected {expectedSchemaNames.Count} messages, found {messages.Count}.");
            if (!indexed.Schemas.All(schema => schema.Encoding == "ros2msg"))
                throw new InvalidOperationException("Expected every schema to use schemaEncoding ros2msg.");
            if (!indexed.Channels.All(channel => channel.MessageEncoding == "cdr"))
                throw new InvalidOperationException("Expected every channel to use messageEncoding cdr.");
            if (!actualSchemaNames.SetEquals(expectedSchemaNames))
                throw new InvalidOperationException("MCAP schema names do not match the ROS2 schema catalog.");
            if (!messages.All(message => HasCdrHeader(message.Data)))
                throw new InvalidOperationException("Expected every message payload to include the ROS2 CDR encapsulation header.");

            Console.WriteLine($"[phase93] schemas={indexed.Schemas.Count} channels={indexed.Channels.Count} messages={messages.Count}");
            Console.WriteLine("[phase93] schemaEncoding=ros2msg");
            Console.WriteLine("[phase93] messageEncoding=cdr");
            Console.WriteLine("[phase93] PASS ros2 full schema smoke");
        }

        private static List<SchemaSample> BuildSamples()
        {
            return Ros2CdrSerializerRegistry.Entries
                .Select(entry =>
                {
                    var sample = entry.CreateSample();
                    return new SchemaSample("/ros2_full/" + entry.ClrType.Name, entry.SchemaName, entry.Serialize(sample));
                })
                .ToList();
        }

        private static void WriteAllSchemaMcap(Stream stream, DefaultSchemaRegistry registry, IReadOnlyList<SchemaSample> samples)
        {
            using var recorder = new McapRecorder(stream, leaveOpen: true);
            using var session = new FoxgloveSession("ros2-full-mcap", new NullTransport(), schemaRegistry: registry);
            session.SetRecorder(recorder);
            for (var i = 0; i < samples.Count; i++)
            {
                var channelId = (uint)(i + 1);
                session.RegisterRos2MsgSchemaChannel(channelId, samples[i].Topic, samples[i].SchemaName);
                session.PublishRos2Cdr(channelId, samples[i].Payload, SampleTimeNs + (ulong)i);
            }

            session.SetRecorder(null);
            recorder.Close();
        }

        private static bool HasCdrHeader(byte[] payload)
            => payload != null && payload.Length >= 4 && payload[0] == 0 && payload[1] == 1 && payload[2] == 0 && payload[3] == 0;

        private sealed class SchemaSample
        {
            public SchemaSample(string topic, string schemaName, byte[] payload)
            {
                Topic = topic;
                SchemaName = schemaName;
                Payload = payload;
            }

            public string Topic { get; }
            public string SchemaName { get; }
            public byte[] Payload { get; }
        }

        private sealed class NullTransport : IFoxgloveTransport
        {
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }

            public bool IsRunning { get; private set; }
            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() { }
        }
    }
}
