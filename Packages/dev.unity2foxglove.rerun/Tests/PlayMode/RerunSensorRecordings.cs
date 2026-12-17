// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using NUnit.Framework;
using Unity.FoxgloveSDK.IO;
using Unity.RerunSDK.IO.Rrd;
using Log = global::Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.PlayModeTests
{
    internal static class RerunSensorRecordings
    {
        private static readonly Dictionary<string, string> Topics = new Dictionary<string, string>
        {
            ["frames/eye"] = "/tf",
            ["frames/eye/optical"] = "/lens",
            ["frames/eye/optical/pinhole"] = "/lens",
            ["frames/eye/optical/pinhole/image/image"] = "/image",
            ["frames/eye/points/points"] = "/points",
            ["frames/eye/scan/scan"] = "/scan",
            ["frames/eye/scene/scene/target/boxes"] = "/scene",
            ["frames/eye/scene/scene/target/lines"] = "/scene",
            ["sensors/imu/eye/imu/orientation"] = "/imu",
            ["sensors/imu/eye/imu/angular_velocity/x"] = "/imu",
            ["sensors/imu/eye/imu/angular_velocity/y"] = "/imu",
            ["sensors/imu/eye/imu/angular_velocity/z"] = "/imu",
            ["sensors/imu/eye/imu/linear_acceleration/x"] = "/imu",
            ["sensors/imu/eye/imu/linear_acceleration/y"] = "/imu",
            ["sensors/imu/eye/imu/linear_acceleration/z"] = "/imu"
        };

        internal static void Verify(string root, bool paired, byte[] nativeImage, ulong nativeImu,
            float[] nativeCloud, ulong nativeCloudTime, bool unityFrame, ulong replacedScanStart)
        {
            var files = Directory.GetFiles(root, "*.mcap");
            Assert.That(files.Length, Is.EqualTo(paired ? 1 : 0));
            var recorded = paired ? ReadSensorsMcap(files.Single()) : null;
            if (paired)
            {
                var scene = global::Foxglove.SceneUpdate.Parser.ParseFrom(recorded["/scene"].Data);
                Assert.That(scene.Entities.Single().FrameLocked, Is.True);
                var size = scene.Entities.Single().Cubes.Single().Size;
                Assert.That(new[] { size.X, size.Y, size.Z }, Is.EqualTo(new[] { 2d, 4d, 6d }));
                var image = global::Foxglove.CompressedImage.Parser.ParseFrom(recorded["/image"].Data);
                Assert.That(image.Data.ToByteArray(), Is.EqualTo(nativeImage));
                Assert.That(recorded["/imu"].LogTime, Is.EqualTo(nativeImu));
                var cloud = global::Foxglove.PointCloud.Parser.ParseFrom(recorded["/points"].Data);
#if RERUN_SENSOR_BRIDGE_TEST
                var cdr = File.ReadAllBytes(Path.Combine(root, "points.cdr"));
                var bridge = Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg.Ros2CdrGeneratedDeserializers.DeserializePointCloud(cdr);
                Assert.That(bridge.FrameId, Is.EqualTo(cloud.FrameId));
                Assert.That(bridge.Timestamp, Is.EqualTo(cloud.Timestamp));
                Assert.That(bridge.PointStride, Is.EqualTo(cloud.PointStride));
                Assert.That(bridge.Data, Is.EqualTo(cloud.Data));
#endif
                nativeCloudTime = recorded["/points"].LogTime;
                nativeCloud = RerunSensorPlayModeTests.CloudPositions(cloud.Data.ToByteArray(), checked((int)cloud.PointStride)).ToArray();
            }

            var entities = new HashSet<string>();
            var opticalTimes = new List<long>();
            long imageTime = 0;
            long lensTime = 0;
            using var input = new BinaryReader(File.OpenRead(Directory.GetFiles(root, "*.rrd").Single()));
            input.BaseStream.Position = RrdConstants.StreamHeaderSize;
            while (true)
            {
                var kind = input.ReadUInt64();
                var bytes = input.ReadBytes(checked((int)input.ReadUInt64()));
                if (kind == RrdConstants.MsgKindEnd) break;
                if (kind != RrdConstants.MsgKindArrowMsg) continue;
                var message = Log.ArrowMsg.Parser.ParseFrom(bytes);
                using var ipc = new ArrowStreamReader(new MemoryStream(message.Payload.ToByteArray()));
                using var row = ipc.ReadNextRecordBatch();
                var path = row.Schema.Metadata["rerun:entity_path"];
                var optical = path == "frames/eye/optical";
                if (optical) entities.Add(path);
                else Assert.That(entities.Add(path), Is.True, path);
                Assert.That(row.Length, Is.EqualTo(1), path);
                var source = ((TimestampArray)row.Column("source_time")).Values[0];
                Assert.That(source, Is.Positive, path);
                Assert.That(((Int64Array)row.Column("log_tick")).Values[0], Is.EqualTo(1), path);
                if (optical)
                {
                    Assert.That(SensorFloats(row, "Transform3D:quaternion"), Is.EqualTo(new[] { 1f, 0f, 0f, 0f }));
                    opticalTimes.Add(source);
                }
                else if (paired)
                    Assert.That((ulong)source, Is.EqualTo(recorded[Topics[path]].LogTime), path);

                switch (Topics[path])
                {
                    case "/tf" when unityFrame:
                        Assert.That(SensorFloats(row, "Transform3D:translation"), Is.EqualTo(new[] { 0f, 0f, -1f }));
                        break;
                    case "/image" when path.EndsWith("/image", StringComparison.Ordinal):
                        imageTime = source;
                        var blob = (ListArray)((ListArray)row.Column("EncodedImage:blob")).Values;
                        var jpeg = ((UInt8Array)blob.Values).Values.ToArray();
                        Assert.That(jpeg.Length, Is.GreaterThan(4));
                        Assert.That(jpeg[0], Is.EqualTo(255));
                        if (paired) Assert.That(jpeg, Is.EqualTo(nativeImage));
                        break;
                    case "/points":
                    case "/scan":
                        var points = SensorFloats(row, "Points3D:positions");
                        Assert.That(points.Length, Is.Positive);
                        if (Topics[path] == "/points" && replacedScanStart != 0)
                            Assert.That((ulong)source, Is.GreaterThan(replacedScanStart));
                        if (Topics[path] == "/points" && nativeCloud != null)
                        {
                            Assert.That((ulong)source, Is.EqualTo(nativeCloudTime));
                            Assert.That(points, Is.EqualTo(nativeCloud));
                        }
                        Assert.That(points.All(value => !float.IsNaN(value) && !float.IsInfinity(value)), Is.True);
                        break;
                    case "/scene" when path.EndsWith("/lines", StringComparison.Ordinal):
                        var strips = (ListArray)row.Column("LineStrips3D:strips");
                        Assert.That(strips.IsValid(0), Is.True);
                        Assert.That(strips.GetValueLength(0), Is.Zero);
                        break;
                    case "/scene":
                        Assert.That(SensorFloats(row, "Boxes3D:half_sizes"), Is.EqualTo(new[] { 1f, 2f, 3f }));
                        break;
                    case "/lens" when path.EndsWith("/pinhole", StringComparison.Ordinal):
                        lensTime = source;
                        Assert.That(SensorFloats(row, "Pinhole:resolution"), Is.EqualTo(new[] { 64f, 48f }));
                        break;
                }
            }
            Assert.That(entities, Is.EquivalentTo(Topics.Keys));
            Assert.That(opticalTimes, Is.EqualTo(imageTime < lensTime
                ? new[] { lensTime, imageTime } : new[] { lensTime }));
        }

        private static float[] SensorFloats(RecordBatch row, string name)
            => ((FloatArray)((FixedSizeListArray)((ListArray)row.Column(name)).Values).Values).Values.ToArray();

        private static Dictionary<string, McapMessage> ReadSensorsMcap(string path)
        {
            using var stream = File.OpenRead(path);
            using var reader = new McapReader(stream);
            var summary = reader.ReadSummary();
            var channels = summary.Channels.ToDictionary(c => c.Id, c => c.Topic);
            var messages = reader.ReadSequentialMessages(summary.DataSectionEndOffset)
                .Where(m => Topics.ContainsValue(channels[m.ChannelId])).ToDictionary(m => channels[m.ChannelId]);
            Assert.That(messages.Keys, Is.EquivalentTo(Topics.Values.Distinct()));
            return messages;
        }
    }
}
