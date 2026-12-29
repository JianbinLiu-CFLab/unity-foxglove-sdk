// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tools/terun_dev_cli
// Purpose: Sends representative ROS 2 CDR smoke messages to a local bridge sidecar.

using System;
using System.Collections.Generic;
using Foxglove;
using Google.Protobuf;
using Unity2Foxglove.Ros2Bridge;

namespace Terun.DevCli
{
    /// <summary>Sends representative FrameTransform, LaserScan, and PointCloud frames over TCP.</summary>
    internal static class Ros2BridgeSendSmokeTool
    {
        private const ulong SampleTimeNs = 1_700_094_000_000_000_000UL;

        /// <summary>Connects to the ROS 2 bridge listener and publishes 20 samples per topic.</summary>
        public static void Run(string host, int port)
        {
            using var sink = new Ros2BridgeTcpClient();
            sink.Connect(host, port, timeoutMs: 3000);
            Console.WriteLine($"[bridge-send] connected {host}:{port}");

            var publisher = new Ros2BridgePublisher(sink);
            foreach (var sample in BuildSamples())
            {
                for (var i = 0; i < 20; i++)
                    publisher.Publish(sample.Topic, sample.SchemaName, sample.Message, SampleTimeNs + (ulong)i);
                Console.WriteLine($"[bridge-send] sent {sample.Topic} {sample.SchemaName} count=20");
            }

            Console.WriteLine("[bridge-send] PASS bridge send smoke");
        }

        private static IReadOnlyList<BridgeSample> BuildSamples()
        {
            return new[]
            {
                new BridgeSample("/unity/tf", "foxglove_msgs/msg/FrameTransform", CreateFrameTransformSample()),
                new BridgeSample("/unity/laser_scan", "foxglove_msgs/msg/LaserScan", CreateLaserScanSample()),
                new BridgeSample("/unity/point_cloud", "foxglove_msgs/msg/PointCloud", CreatePointCloudSample())
            };
        }

        private static FrameTransform CreateFrameTransformSample()
        {
            return new FrameTransform
            {
                Timestamp = new Google.Protobuf.WellKnownTypes.Timestamp { Seconds = 1_700_094_000L, Nanos = 123_000_000 },
                ParentFrameId = "world",
                ChildFrameId = "base_link",
                Translation = new Vector3 { X = 1, Y = 2, Z = 3 },
                Rotation = new Quaternion { W = 1 }
            };
        }

        private static LaserScan CreateLaserScanSample()
        {
            var scan = new LaserScan
            {
                Timestamp = new Google.Protobuf.WellKnownTypes.Timestamp { Seconds = 1_700_094_000L, Nanos = 456_000_000 },
                FrameId = "laser",
                Pose = new Pose
                {
                    Position = new Vector3(),
                    Orientation = new Quaternion { W = 1 }
                },
                StartAngle = -1.57,
                EndAngle = 1.57
            };
            scan.Ranges.Add(new[] { 1.0, 1.5, 2.0 });
            scan.Intensities.Add(new[] { 10.0, 20.0, 30.0 });
            return scan;
        }

        private static PointCloud CreatePointCloudSample()
        {
            var cloud = new PointCloud
            {
                Timestamp = new Google.Protobuf.WellKnownTypes.Timestamp { Seconds = 1_700_094_000L, Nanos = 789_000_000 },
                FrameId = "lidar",
                Pose = new Pose
                {
                    Position = new Vector3(),
                    Orientation = new Quaternion { W = 1 }
                },
                PointStride = 12,
                Data = ByteString.CopyFrom(new byte[]
                {
                    0, 0, 128, 63, 0, 0, 0, 64, 0, 0, 64, 64,
                    0, 0, 128, 64, 0, 0, 160, 64, 0, 0, 192, 64
                })
            };
            cloud.Fields.Add(new PackedElementField { Name = "x", Offset = 0, Type = PackedElementField.Types.NumericType.Float32 });
            cloud.Fields.Add(new PackedElementField { Name = "y", Offset = 4, Type = PackedElementField.Types.NumericType.Float32 });
            cloud.Fields.Add(new PackedElementField { Name = "z", Offset = 8, Type = PackedElementField.Types.NumericType.Float32 });
            return cloud;
        }

        private sealed class BridgeSample
        {
            public BridgeSample(string topic, string schemaName, IMessage message)
            {
                Topic = topic;
                SchemaName = schemaName;
                Message = message;
            }

            public string Topic { get; }
            public string SchemaName { get; }
            public IMessage Message { get; }
        }
    }
}
