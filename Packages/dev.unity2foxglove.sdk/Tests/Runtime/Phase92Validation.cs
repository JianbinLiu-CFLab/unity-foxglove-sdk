// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 92 validation for productized ROS2 publisher delivery.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Unity2Foxglove.Ros2Bridge;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase92Validation.
    /// </summary>
    public static partial class Phase92Validation
    {
        private const ulong SampleTimeNs = 1_700_092_000_000_000_000UL;
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 92: ROS2 Productization And Delivery ===");
            _passed = 0;

            VerifyPlannedSourceFilesExist();
            VerifyEncodingPolicy();
            VerifyManagerProductPath();
            VerifyPublisherIntegration();
            VerifyInspectorUx();
            VerifyWebSocketMcapAndReplay();
            VerifyDocsAndBoundaries();

            Console.WriteLine($"Phase 92: {_passed} checks passed.");
        }

        /// <summary>
        /// Validation method for GenerateRos2ProductMcap.
        /// </summary>
        /// <param name="outputPath">Path where the validation output is written.</param>
        public static void GenerateRos2ProductMcap(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output path is required.", nameof(outputPath));

            var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var registry = new DefaultSchemaRegistry();
            Ros2MsgSchemasSetup.RegisterSchemas(registry);
            using var stream = File.Create(outputPath);
            using var recorder = new McapRecorder(stream);
            using var session = new FoxgloveSession("phase92-mcap", new Phase92FakeTransport(), schemaRegistry: registry);
            session.SetRecorder(recorder);

            var samples = BuildProductSamples();
            for (var i = 0; i < samples.Count; i++)
            {
                var channelId = (uint)(i + 1);
                session.RegisterRos2MsgSchemaChannel(channelId, samples[i].Topic, samples[i].SchemaName);
                session.PublishRos2Cdr(channelId, samples[i].Payload, SampleTimeNs + (ulong)i);
            }

            session.SetRecorder(null);
            recorder.Close();
        }

        private static void VerifyPlannedSourceFilesExist()
        {
            var files = new[]
            {
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Publishing/Ros2PublisherSchemaNames.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase92Validation.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/PublisherEncodingEditorLabels.cs",
            };

            foreach (var file in files)
                Check(!string.IsNullOrEmpty(ReadRepoText(file)), "92A-1: source exists " + Path.GetFileName(file));
        }

        private static void VerifyEncodingPolicy()
        {
            Check((int)GlobalEncoding.Json == 0
                  && (int)GlobalEncoding.Protobuf == 1
                  && (int)GlobalEncoding.MsgPack == 3,
                "92B-1: core encoding policy contains only Foxglove wire encodings");
            Check((int)PublisherEncodingOverride.UseManager == 0
                  && (int)PublisherEncodingOverride.Json == 1
                  && (int)PublisherEncodingOverride.Protobuf == 2
                  && (int)PublisherEncodingOverride.MsgPack == 4,
                "92B-2: per-publisher overrides contain only Foxglove wire encodings");
            Check((int)PublisherEffectiveEncoding.Json == 0
                  && (int)PublisherEffectiveEncoding.Protobuf == 1
                  && (int)PublisherEffectiveEncoding.Unsupported == 2
                  && (int)PublisherEffectiveEncoding.MsgPack == 4,
                "92B-3: effective encoding preserves Unsupported and MsgPack values");

            Check(Ros2BridgeMcapCodecs.MessageEncoding == "cdr"
                  && Ros2BridgeMcapCodecs.SchemaEncoding == "ros2msg",
                "92B-4: Bridge owns its CDR and schema labels");

            var msgPackSupported = PublisherEncodingPolicy.Resolve(
                GlobalEncoding.MsgPack,
                allowPublisherOverride: false,
                PublisherEncodingOverride.Json,
                supportsJson: true,
                supportsProtobuf: true,
                supportsMsgPack: true);
            Check(msgPackSupported.Effective == PublisherEffectiveEncoding.MsgPack && !msgPackSupported.FellBack,
                "92B-5: global MessagePack resolves when supported");

            var unsupportedMsgPack = PublisherEncodingPolicy.Resolve(
                GlobalEncoding.MsgPack,
                allowPublisherOverride: false,
                PublisherEncodingOverride.Json,
                supportsJson: false,
                supportsProtobuf: true,
                supportsMsgPack: false);
            Check(unsupportedMsgPack.Requested == PublisherEffectiveEncoding.MsgPack
                  && unsupportedMsgPack.Effective == PublisherEffectiveEncoding.Unsupported
                  && !unsupportedMsgPack.FellBack,
                "92B-6: unsupported MessagePack fails closed without fallback");

            var jsonFallback = PublisherEncodingPolicy.Resolve(
                GlobalEncoding.Protobuf,
                allowPublisherOverride: false,
                PublisherEncodingOverride.Json,
                supportsJson: true,
                supportsProtobuf: false,
                supportsMsgPack: false);
            Check(jsonFallback.Effective == PublisherEffectiveEncoding.Json && jsonFallback.EffectiveLabel == "JSON",
                "92B-7: unsupported Protobuf falls back to JSON");

            var overrideMsgPack = PublisherEncodingPolicy.Resolve(
                GlobalEncoding.Protobuf,
                allowPublisherOverride: true,
                PublisherEncodingOverride.MsgPack,
                supportsJson: true,
                supportsProtobuf: true,
                supportsMsgPack: true);
            Check(overrideMsgPack.Requested == PublisherEffectiveEncoding.MsgPack
                  && overrideMsgPack.Effective == PublisherEffectiveEncoding.MsgPack,
                "92B-8: per-publisher MessagePack override resolves");
        }

        private static void VerifyManagerProductPath()
        {
            var managerProviders = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            var managerServer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var bridgeProvider = ReadRepoText("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs");
            Check(!bridgeProvider.Contains("payload ??="),
                "92C-5: Bridge Provider preserves strict CDR payload validation");
            Check(!managerServer.Contains("\"cdr\"")
                  && !managerServer.Contains("Ros2Bridge")
                  && !managerProviders.Contains("Ros2Bridge"),
                "92C-7: core Manager keeps Bridge CDR out of its default session");
            Check(!managerServer.Contains("RegisterRos2InteractivePublishTargetChannels")
                  && !managerProviders.Contains("Ros2InteractivePublishSchemas"),
                "92C-8: manager does not add fake ROS navigation publish topics");
        }

        private static void VerifyPublisherIntegration()
        {
        }

        private static void VerifyInspectorUx()
        {
            var labels = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/PublisherEncodingEditorLabels.cs");
            Check(!labels.Contains("\"ROS2\"")
                  && !labels.Contains("\"CDR\""),
                "92E-1: core encoding labels expose only Foxglove wire encodings");

            var cameraEditor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var pointCloudEditor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            Check(!cameraEditor.Contains("ROS2")
                  && !cameraEditor.Contains("cdr"),
                "92E-3: camera inspector exposes Provider-neutral payload controls");
            Check(!pointCloudEditor.Contains("ROS2"),
                "92E-4: point-cloud inspector advertises Provider-neutral handoff");
        }

        private static void VerifyWebSocketMcapAndReplay()
        {
            var samples = BuildProductSamples();
            Check(samples.Count == 7, "92F-1: product smoke contains seven ROS2 publisher samples");

            var registry = new DefaultSchemaRegistry();
            Ros2MsgSchemasSetup.RegisterSchemas(registry);
            var transport = new Phase92FakeTransport();
            using var session = new FoxgloveSession("phase92-session", transport, schemaRegistry: registry);
            session.EnableRos2BridgeSchemas();
            transport.SimulateConnect(1);

            for (var i = 0; i < samples.Count; i++)
            {
                var channelId = (uint)(i + 1);
                session.RegisterRos2MsgSchemaChannel(channelId, samples[i].Topic, samples[i].SchemaName);
                var channel = FirstAdvertisedChannel(transport.LastBroadcastText);
                Check(channel?["encoding"]?.ToString() == "cdr"
                      && channel?["schemaEncoding"]?.ToString() == "ros2msg"
                      && channel?["schemaName"]?.ToString() == samples[i].SchemaName,
                    "92F-2: WebSocket advertises product ROS2 channel " + samples[i].SchemaName);
                transport.SimulateText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":" + (200 + i) + ",\"channelId\":" + channelId + "}]}");
                session.PublishRos2Cdr(channelId, samples[i].Payload, SampleTimeNs + (ulong)i);
            }

            Check(transport.SentBinaries.Count == samples.Count,
                "92F-3: WebSocket publishes one binary frame per product ROS2 sample");

            using var stream = new MemoryStream();
            WriteProductMcap(stream, samples, registry);
            stream.Position = 0;
            using var indexed = new McapIndexedReader(stream, leaveOpen: true);
            Check(indexed.Schemas.Count == 7
                  && indexed.Schemas.All(schema => schema.Encoding == "ros2msg")
                  && indexed.Channels.Count == 7
                  && indexed.Channels.All(channel => channel.MessageEncoding == "cdr")
                  && indexed.ReadMessages().Count == 7,
                "92F-4: MCAP preserves seven ros2msg+cdr product channels");

            var tempPath = Path.Combine(Path.GetTempPath(), "phase92_ros2_product_" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                GenerateRos2ProductMcap(tempPath);
                var replayTransport = new Phase92FakeTransport();
                using var runtime = new FoxgloveRuntime(replayTransport, new SystemClock(), new DefaultSchemaRegistry());
                runtime.EnableReplay(tempPath);
                runtime.Start("phase92-replay", "127.0.0.1", 9292);
                var replayChannels = FindAdvertisedChannels(replayTransport.SentTexts);
                Check(replayChannels.Count == 7
                      && replayChannels.All(ch => ch["encoding"]?.ToString() == "cdr")
                      && replayChannels.All(ch => ch["schemaEncoding"]?.ToString() == "ros2msg"),
                    "92F-5: replay pass-through re-advertises ros2msg+cdr channels");
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }
    }
}
