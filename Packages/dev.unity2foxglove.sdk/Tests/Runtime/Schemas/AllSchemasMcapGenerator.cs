// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests
// Purpose: Writes one protobuf sample per official Foxglove schema into an MCAP file.

using System;
using System.Collections.Generic;
using System.IO;
using Foxglove.Schemas;
using Google.Protobuf;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Manual tool behind <c>--phase44-all-schemas-mcap</c>: records one sample message per
    /// official Foxglove protobuf schema so the file can be opened in Foxglove Desktop.
    /// </summary>
    internal static class AllSchemasMcapGenerator
    {
        /// <summary>Writes the all-schemas MCAP file to <paramref name="outputPath"/>.</summary>
        /// <param name="outputPath">Destination MCAP path; its directory is created when missing.</param>
        internal static void Generate(string outputPath)
        {
            if (string.IsNullOrEmpty(outputPath))
                throw new ArgumentException("Output path is required.", nameof(outputPath));

            var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var schemaRegistry = new DefaultSchemaRegistry();
            ProtobufSchemasSetup.RegisterSchemas(schemaRegistry);
            var samples = FoxgloveProtoSampleFactory.CreateAll();

            using var fs = File.Create(outputPath);
            using var recorder = new McapRecorder(fs);
            WriteSamples(recorder, schemaRegistry, samples);
            recorder.Close();
        }

        /// <summary>Adds one protobuf channel and one message per sample to <paramref name="recorder"/>.</summary>
        /// <param name="recorder">Recorder that receives the channels and messages.</param>
        /// <param name="schemaRegistry">Registry holding the protobuf schema for every sample.</param>
        /// <param name="samples">Samples to record, one channel each.</param>
        internal static void WriteSamples(McapRecorder recorder, DefaultSchemaRegistry schemaRegistry, IReadOnlyList<FoxgloveProtoSample> samples)
        {
            uint channelId = 1;
            foreach (var sample in samples)
            {
                if (!schemaRegistry.TryGetSchema(sample.SchemaName, "protobuf", out var schema))
                    throw new InvalidOperationException($"Schema not registered: {sample.SchemaName}");

                recorder.AddChannel(channelId, $"/phase44/{sample.SchemaName}", "protobuf", sample.SchemaName, "protobuf", schema.Content);
                recorder.WriteMessage(channelId, 1_000_000_000UL + channelId, sample.Message.ToByteArray());
                channelId++;
            }
        }
    }
}
