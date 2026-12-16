// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using Msg = global::Foxglove;
using static Unity.FoxgloveSDK.Rerun.UnitTests.RerunMappingCameraTests;
using static Unity.FoxgloveSDK.Rerun.UnitTests.RerunMappingRangeSensorTests;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingReplacementTests
    {
        private static RerunTransportSession ReplacementOutput()
            => new RerunTransportSession(7, "replace", Path.Combine(Path.GetTempPath(), "replace.rrd"), 32, 4, 5000);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NoReturnsClearOnlyTheCurrentScanUntilHitsResume(bool packed)
        {
            var output = ReplacementOutput();
            try
            {
                using (output)
                {
                    for (ulong tick = 1; tick <= 3; tick++)
                    {
                        bool missed = tick == 2;
                        using var frame = RaySlot(missed ? 0 : 1, false, missed ? float.NaN : 2,
                            missed ? float.NaN : 0, missed ? float.NaN : 0);
                        var scan = new Msg.LaserScan { FrameId = "lidar",
                            Ranges = { missed ? double.PositiveInfinity : 2d, double.NaN } };
                        Assert.Equal(1, RouteMeasurement(output, packed ? (object)frame : scan, tick).Accepted);
                        if (missed)
                            Assert.False(RerunPointCloudIngressMapper.TryConvert(frame, 4096, out _, out _));
                    }
                    using var dense = RaySlot(0, true, float.NaN, float.NaN, float.NaN);
                    using var partial = RaySlot(0, false, float.NaN, float.NaN, 0f);
                    using var finite = RaySlot(0, false, 1f, 2f, 3f);
                    foreach (var invalid in new[] { dense, partial, finite })
                        Assert.Equal(1, RouteMeasurement(output, invalid, 4).Rejected);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(new long[] { 101, 102, 103 }, rows.Select(row => row.Time));
                Assert.All(rows, row => Assert.Equal(packed ? "frames/lidar/points/front" : "frames/lidar/scan/front", row.Entity));
                Assert.Equal(new float[] { 0, 0, -2 }, rows[0].Values);
                Assert.Empty(rows[1].Values);
                Assert.Empty(rows[1].Colors);
                Assert.Equal(rows[0].Values, rows[2].Values);
                RetainRangeSensorEvidence(output.RecordingPath);
            }
            finally { File.Delete(output.RecordingPath); }
        }

        private static PackedPointCloudFrame RaySlot(int valid, bool dense, params float[] xyz)
        {
            var data = new byte[12];
            Buffer.BlockCopy(xyz, 0, data, 0, data.Length);
            return new PackedPointCloudFrame(101, "lidar", 1, 1, new[]
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("y", 4, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("z", 8, PointCloudPackedNumericType.Float32)
            }, 12, data, dense, validCount: valid);
        }

        [Fact]
        public void DelayedCalibrationPreservesTheLaterRestorationOfTheSameLens()
        {
            var output = ReplacementOutput();
            try
            {
                using (output)
                {
                    var lens = new Msg.CameraCalibration
                    {
                        FrameId = "eye", Width = 2, Height = 2, K = { 3, 0, 1, 0, 4, 1, 0, 0, 1 }
                    };
                    Assert.Equal(1, RouteMeasurement(output, lens, 0).Accepted);
                    Assert.Equal(1, RouteMeasurement(output, lens, 100).Accepted);
                    lens.K[0] = 6;
                    Assert.Equal(1, RouteMeasurement(output, lens, 50).Accepted);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Single(rows, row => row.Entity == "frames/eye/optical");
                var lenses = rows.Where(row => row.Entity == "frames/eye/optical/pinhole").ToList();
                Assert.Equal(new long[] { 100, 200, 150 }, lenses.Select(row => row.Time));
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                using var optical = ReadSensorBatch(input);
                var focal = lenses.ToDictionary(row => row.Time, row =>
                {
                    using var batch = ReadSensorBatch(input);
                    return SensorVector(batch, "Pinhole:image_from_camera")[0];
                });
                foreach (long t in new[] { 100, 149, 150, 199, 200, 201 })
                    Assert.Equal(t >= 150 && t < 200 ? 6f : 3f, focal[focal.Keys.Where(k => k <= t).Max()]);
                RetainRangeSensorEvidence(output.RecordingPath);
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void UnitySceneKeepsBoxAxesAndReflectsPosesAndStripVerticesOnce()
        {
            var output = ReplacementOutput();
            try
            {
                var pose = new Msg.Pose
                {
                    Position = new Msg.Vector3 { X = 1, Y = 2, Z = 3 },
                    Orientation = new Msg.Quaternion { X = 1 }
                };
                var entity = new Msg.SceneEntity
                {
                    Id = "box", FrameId = "eye", FrameLocked = true,
                    Cubes = { new Msg.CubePrimitive { Pose = pose, Size = new Msg.Vector3 { X = 2, Y = 4, Z = 6 } } },
                    Lines = { new Msg.LinePrimitive { Pose = pose, Points = { new Msg.Point3(), new Msg.Point3 { Z = 2 } } } }
                };
                var scene = new Msg.SceneUpdate { Entities = { entity } };
                var request = new FoxRunOrdinaryPayloadRequest("sensor", "/scene", scene.GetType().FullName,
                    scene, 101, 1, FoxRunDeliveryPolicy.ProviderDefault, true);
                using (output)
                    Assert.Equal(1, FoxRunOrdinaryTransportFanout.Publish(new IFoxRunTransportSession[] { output }, in request).Accepted);
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                using var box = ReadSensorBatch(input);
                using var line = ReadSensorBatch(input);
                Assert.Equal(new float[] { 1, 2, 3 }, SensorVector(box, "Boxes3D:half_sizes"));
                Assert.Equal(new float[] { 1, 2, -3 }, SensorVector(box, "Boxes3D:centers"));
                Assert.Equal(new float[] { -1, 0, 0, 0 }, SensorVector(box, "Boxes3D:quaternions"));
                Assert.Equal(new float[] { 1, 2, -3, 1, 2, -1 }, SensorVector(line, "LineStrips3D:strips"));
            }
            finally { File.Delete(output.RecordingPath); }
        }
    }
}
