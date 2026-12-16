// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Numerics;
using Google.Protobuf;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;
using Msg = global::Foxglove;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingRangeSensorTests
    {
        [Fact]
        public void AbsoluteImuOrientationDoesNotInheritTheRotatingBodyTransform()
        {
            var output = RangeSensorSession();
            try
            {
                var half = (float)Math.Sqrt(0.5);
                using (output)
                {
                    var body = new Msg.FrameTransform
                    {
                        ParentFrameId = "world", ChildFrameId = "body",
                        Translation = new Msg.Vector3(), Rotation = new Msg.Quaternion { Z = half, W = half }
                    };
                    var imu = new ImuNativeFrame(102, "body", Vector3.Zero, Vector3.Zero,
                        new Quaternion(0, 0, half, half), true, false, false);
                    Assert.Equal(1, RouteMeasurement(output, body, 1).Accepted);
                    Assert.Equal(1, RouteMeasurement(output, imu, 2).Accepted);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(2, rows.Count);
                Assert.Equal("frames/body", rows[0].Entity);
                Assert.Equal("sensors/imu/body/front/orientation", rows[1].Entity);
                Assert.Equal(4, rows[1].Values.Length);
                for (var i = 0; i < 4; i++)
                    Assert.Equal(rows[0].Values[i], rows[1].Values[i], 5);
                Assert.Equal(102, rows[1].Time);
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void UnityTransformCloudUsesTheSourceBasisInsteadOfLidarAxes()
        {
            var output = RangeSensorSession();
            try
            {
                using (output)
                {
                    var bytes = new byte[16];
                    BitConverter.GetBytes(2f).CopyTo(bytes, 0);
                    BitConverter.GetBytes(3f).CopyTo(bytes, 4);
                    BitConverter.GetBytes(4f).CopyTo(bytes, 8);
                    var cloud = RawLidarCloud(bytes);
                    var request = new FoxRunOrdinaryPayloadRequest("sensor", "/front", cloud.GetType().FullName,
                        cloud, 101, 1, FoxRunDeliveryPolicy.ProviderDefault, true);
                    var result = FoxRunOrdinaryTransportFanout.Publish(new IFoxRunTransportSession[] { output }, in request);
                    Assert.Equal(1, result.Accepted);
                }
                var row = Assert.Single(RerunIngressRecording.Decode(output.RecordingPath));
                Assert.Equal(new float[] { 2, 3, -4 }, row.Values);
            }
            finally
            {
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void RawPackedAndLaserUseOneFrameAndPreserveAnglesAcrossMissingReturns()
        {
            var output = RangeSensorSession();
            try
            {
                using (output)
                {
                    var bytes = new byte[16];
                    BitConverter.GetBytes(2f).CopyTo(bytes, 0);
                    BitConverter.GetBytes(80f).CopyTo(bytes, 12);
                    var cloud = RawLidarCloud(bytes);
                    Assert.Equal(1, RouteMeasurement(output, cloud, 1).Accepted);
                    using var packed = new PackedPointCloudFrame(102, "lidar", 1, 1, new[]
                    {
                        new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32),
                        new PointCloudPackedField("y", 4, PointCloudPackedNumericType.Float32),
                        new PointCloudPackedField("z", 8, PointCloudPackedNumericType.Float32),
                        new PointCloudPackedField("intensity", 12, PointCloudPackedNumericType.Float32)
                    }, 16, bytes, true);
                    Assert.Equal(1, RouteMeasurement(output, packed, 2).Accepted);
                    Array.Clear(bytes, 0, bytes.Length);
                    var scan = new Msg.LaserScan
                    {
                        FrameId = "lidar", EndAngle = Math.PI / 2,
                        Ranges = { 2d, double.NaN, -1d, double.PositiveInfinity, 3d }
                    };
                    Assert.Equal(1, RouteMeasurement(output, scan, 3).Accepted);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(3, rows.Count);
                Assert.Equal("frames/lidar/points/front", rows[0].Entity);
                Assert.Equal(rows[0].Entity, rows[1].Entity);
                Assert.Equal(new float[] { 0, 0, -2 }, rows[0].Values);
                Assert.Equal(rows[0].Values, rows[1].Values);
                Assert.Equal(new uint[] { 0x505050ff }, rows[0].Colors);
                Assert.Equal(rows[0].Colors, rows[1].Colors);
                Assert.Equal("frames/lidar/scan/front", rows[2].Entity);
                var positions = rows[2].Values;
                Assert.Equal(6, positions.Length);
                Assert.Equal(new float[] { 0, 0, -2, -3, 0 }, positions[..5]);
                Assert.InRange(Math.Abs(positions[5]), 0, 0.00001f);
                Assert.All(rows, row => Assert.Equal(100 + row.Tick, row.Time));
                RetainRangeSensorEvidence(output.RecordingPath);
            }
            finally
            {
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void BodyAccelerationAndGyroRemainAvailableWithoutOrientation()
        {
            var output = RangeSensorSession();
            try
            {
                using (output)
                {
                    var imu = new ImuNativeFrame(101, "body", new Vector3(1, 2, 3), new Vector3(4, 5, 6),
                        new Quaternion(0.6f, 0, 0, 0.8f), true);
                    Assert.Equal(1, RouteMeasurement(output, imu, 1).Accepted);
                    var missing = new ImuNativeFrame(102, "body", new Vector3(1, 2, 3), Vector3.Zero,
                        Quaternion.Identity, false, true, false);
                    Assert.Equal(1, RouteMeasurement(output, missing, 2).Accepted);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(10, rows.Count);
                Assert.All(rows, row => Assert.StartsWith("sensors/imu/body/front/", row.Entity));
                Assert.All(rows, row => Assert.Equal(100 + row.Tick, row.Time));
                Assert.Equal(-5, rows.Find(r => r.Entity.EndsWith("angular_velocity/x")).Scalar);
                Assert.Equal(3, rows.Find(r => r.Entity.EndsWith("linear_acceleration/y")).Scalar);
                Assert.Equal(-1, rows.Find(r => r.Entity.EndsWith("linear_acceleration/z")).Scalar);
                Assert.Equal(new float[] { 0, 0, -0.6f, 0.8f }, Assert.Single(rows.FindAll(r => r.Values != null)).Values);
                Assert.Equal(3, rows.FindAll(r => r.Tick == 2).Count);
                RetainRangeSensorEvidence(output.RecordingPath);
            }
            finally
            {
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void NonFiniteCloudMalformedStrideAndEmptyScanAreRejectedWithoutWrites()
        {
            var output = RangeSensorSession();
            try
            {
                using (output)
                {
                    var bytes = new byte[16];
                    BitConverter.GetBytes(float.NaN).CopyTo(bytes, 4);
                    Assert.Equal(1, RouteMeasurement(output, RawLidarCloud(bytes), 1).Rejected);
                    Assert.Equal(1, RouteMeasurement(output, RawLidarCloud(new byte[15]), 2).Rejected);
                    var cloud = RawLidarCloud(new byte[16]);
                    cloud.PointStride = 0;
                    Assert.Equal(1, RouteMeasurement(output, cloud, 3).Rejected);
                    var scan = new Msg.LaserScan { FrameId = "lidar", Ranges = { -2d, double.NaN } };
                    Assert.Equal(1, RouteMeasurement(output, scan, 4).Rejected);
                    scan.Ranges.Add(1);
                    scan.EndAngle = double.PositiveInfinity;
                    Assert.Equal(1, RouteMeasurement(output, scan, 5).Rejected);
                }
                Assert.Empty(RerunIngressRecording.Decode(output.RecordingPath));
            }
            finally
            {
                File.Delete(output.RecordingPath);
            }
        }

        private static Msg.PointCloud RawLidarCloud(byte[] bytes)
        {
            var cloud = new Msg.PointCloud { FrameId = "lidar", PointStride = 16, Data = ByteString.CopyFrom(bytes) };
            foreach (var name in new[] { "x", "y", "z", "intensity" })
                cloud.Fields.Add(new Msg.PackedElementField
                {
                    Name = name, Type = Msg.PackedElementField.Types.NumericType.Float32,
                    Offset = (uint)cloud.Fields.Count * 4
                });
            return cloud;
        }

        internal static void RetainRangeSensorEvidence(string path)
        {
            var evidence = Environment.GetEnvironmentVariable("RERUN_SENSOR_EVIDENCE");
            if (!string.IsNullOrEmpty(evidence))
                File.Copy(path, Path.Combine(evidence, Path.GetFileName(path)));
        }

        private static RerunTransportSession RangeSensorSession()
            => new RerunTransportSession(7, "range", Path.Combine(Path.GetTempPath(), "range.rrd"), 64, 4, 5000);

        internal static FoxRunOrdinaryTransportFanoutResult RouteMeasurement(
            RerunTransportSession output, object sample, ulong tick)
            => FoxRunOrdinaryTransportFanout.Publish(new IFoxRunTransportSession[] { output },
                new FoxRunOrdinaryPayloadRequest("sensor", "/front", sample.GetType().FullName,
                    sample, 100 + tick, tick, FoxRunDeliveryPolicy.ProviderDefault));
    }
}
