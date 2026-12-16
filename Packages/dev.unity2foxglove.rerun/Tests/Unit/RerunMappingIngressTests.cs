// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingIngressTests
    {
        private static readonly FoxRunTransportId Source = new FoxRunTransportId("ros2.native");
        private static readonly FoxRunTransportId Origin = new FoxRunTransportId("unity2foxglove.r2fu");

        [Fact]
        public void OnlyInheritedCurrentReceiversSeeOwnedFramesAndNeitherOriginCanEcho()
        {
            var router = new FoxRunIngressRouter(Source, Origin);
            var source = new IngressObserver(Source);
            var native = new IngressObserver(Origin);
            var explicitOnly = new IngressObserver(new FoxRunTransportId("test.explicit"));
            var observer = new IngressObserver(new FoxRunTransportId("test.observer"));
            var stale = new IngressObserver(new FoxRunTransportId("test.old"), 8);
            var faulty = new IngressObserver(new FoxRunTransportId("test.faulty")) { Throw = true };
            var sessions = new IFoxRunTransportSession[] { source, native, explicitOnly, stale, faulty, observer };
            using var snapshot = new FoxRunTransportSessionSnapshot(9, sessions, null, sessions);
            var ids = new[] { source.Id, native.Id, observer.Id, stale.Id, faulty.Id };
            new FoxRunTransportCoordinator().SetSession(snapshot, ids);
            var bytes = new byte[] { 12, 13 };
            var image = new SensorCompressedImageFrame(42, "camera", bytes, "jpeg");
            Assert.Equal(2, router.Publish(snapshot, "/camera", image, 1).Rejected);
            Assert.Empty(observer.Seen);
            var result = router.Publish(snapshot, "/camera", image, 2);
            Assert.Equal(1, result.Failed);
            Assert.Equal(1, result.Accepted);
            bytes[0] = 17;
            var recorded = Assert.Single(observer.Seen);
            Assert.Equal(12, recorded.Image.Data[0]);
            Assert.Equal(Source, recorded.SourceTransportId);
            Assert.Equal(Origin, recorded.OriginProviderId);
            Assert.Equal(FoxRunIngressTimeDomain.RosHeader, recorded.TimeDomain);
            Assert.Equal("camera", recorded.FrameId);
            Assert.Equal(42UL, recorded.SourceTimeNs);
            Assert.Equal(9UL, recorded.Generation);
            Assert.Empty(source.Seen);
            Assert.Empty(native.Seen);
            Assert.Empty(stale.Seen);
            Assert.Empty(explicitOnly.Seen);
            snapshot.Dispose();
            Assert.Equal(0, router.Publish(snapshot, "/camera", image, 2).Matched);
        }

        [Fact]
        public void ReusedPointBytesCannotChangeOwnedSamplesOrTheRecording()
        {
            var router = new FoxRunIngressRouter(Source, Origin);
            var output = OpenIngressOutput();
            var observer = new IngressObserver(new FoxRunTransportId("test.observer"));
            var sessions = new IFoxRunTransportSession[] { observer, output };
            try
            {
                using (var snapshot = new FoxRunTransportSessionSnapshot(9, sessions, null, sessions))
                {
                    for (int i = 0; i < 48; i++)
                    {
                        var bytes = PointCloudPackedByteBufferPool.Rent(20);
                        using var cloud = PaddedCloud(bytes, i + 1);
                        Assert.Equal(2, router.Publish(snapshot, cloud, 20).Accepted);
                        cloud.Dispose();
                        var reused = PointCloudPackedByteBufferPool.Rent(20);
                        Assert.Same(bytes, reused);
                        System.Array.Fill(reused, (byte)0xff);
                        PointCloudPackedByteBufferPool.Return(reused);
                    }
                }
                Assert.Equal(48, observer.Seen.Count);
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(48, rows.Count);
                for (int i = 0; i < rows.Count; i++)
                {
                    Assert.Equal(i + 1f, BitConverter.ToSingle(observer.Seen[i].Cloud.Data, 4));
                    Assert.Equal("ros2/lidar/points/frame_laser", rows[i].Entity);
                    Assert.Equal(new float[] { -2, 3, -1f - i }, rows[i].Values);
                    Assert.Equal(new uint[] { 0x123456ff }, rows[i].Colors);
                    Assert.Equal(i, rows[i].Tick);
                    Assert.Equal(1700000000000000123L + i, rows[i].Time);
                }
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void ImageBytesAndAvailableImuFieldsSurviveSessionStopWithoutWebSocket()
        {
            var router = new FoxRunIngressRouter(Source, Origin);
            var output = OpenIngressOutput();
            var sessions = new IFoxRunTransportSession[] { output };
            try
            {
                using var snapshot = new FoxRunTransportSessionSnapshot(9, sessions, null, sessions);
                var bytes = RerunIngressRecording.Png;
                var image = new SensorCompressedImageFrame(144, "optical", bytes, "png");
                Assert.True(router.Publish(snapshot, "/cam", image, bytes.Length).AllAccepted);
                System.Array.Clear(bytes, 0, bytes.Length);
                var imu = new ImuNativeFrame(151, "robot/imu", new Vector3(1, 2, 3),
                    new Vector3(4, 5, 6), new Quaternion(0.5f, -0.5f, 0.5f, 0.5f), true, false, true);
                Assert.True(router.Publish(snapshot, "/imu", imu).AllAccepted);
                output.Dispose();
                Assert.False(router.Publish(snapshot, "/imu", imu).AnyAccepted);
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(5, rows.Count);
                Assert.Equal("ros2/cam/image/frame_optical", rows[0].Entity);
                Assert.Equal("image/png", rows[0].Mime);
                Assert.Equal(RerunIngressRecording.Png, rows[0].Bytes);
                Assert.Equal(144, rows[0].Time);
                var prefix = "ros2/imu/imu/frame_robot_2Fimu/";
                Assert.Equal(-5, rows.Find(x => x.Entity == prefix + "angular_velocity/x").Scalar);
                Assert.Equal(6, rows.Find(x => x.Entity == prefix + "angular_velocity/y").Scalar);
                Assert.Equal(-4, rows.Find(x => x.Entity == prefix + "angular_velocity/z").Scalar);
                Assert.Equal(new[] { 0.5f, 0.5f, -0.5f, 0.5f },
                    rows.Find(x => x.Entity == prefix + "orientation").Values);
                Assert.All(rows.GetRange(1, 4), row => Assert.Equal(151, row.Time));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void InvalidOrientationDoesNotSuppressAvailableAcceleration()
        {
            var router = new FoxRunIngressRouter(Source, Origin);
            var output = OpenIngressOutput();
            var sessions = new IFoxRunTransportSession[] { output };
            try
            {
                using var snapshot = new FoxRunTransportSessionSnapshot(9, sessions, null, sessions);
                var imu = new ImuNativeFrame(222, "imu", Vector3.UnitX, Vector3.Zero, default, true, true, false);
                Assert.True(router.Publish(snapshot, "/imu", imu).AllAccepted);
                var missing = new ImuNativeFrame(223, "imu", Vector3.Zero, Vector3.Zero, default, true, false, false);
                Assert.Equal(1, router.Publish(snapshot, "/imu", missing).Rejected);
                output.Dispose();
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(3, rows.Count);
                Assert.All(rows, row => Assert.StartsWith("ros2/imu/imu/frame_imu/linear_acceleration/", row.Entity));
                Assert.Equal(-1, rows.Find(row => row.Entity.EndsWith("/z", StringComparison.Ordinal)).Scalar);
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void InvalidCoordinatesAndUnsupportedFormatsNeverEnterOutput()
        {
            var router = new FoxRunIngressRouter(Source, Origin);
            var output = OpenIngressOutput();
            var sessions = new IFoxRunTransportSession[] { output };
            try
            {
                using var snapshot = new FoxRunTransportSessionSnapshot(9, sessions, null, sessions);
                using var cloud = PaddedCloud(new byte[20], 1);
                BitConverter.GetBytes(float.NaN).CopyTo(cloud.Data, 4);
                Assert.Equal(1, router.Publish(snapshot, cloud, 20).Rejected);
                var image = new SensorCompressedImageFrame(144, "cam", new byte[] { 1 }, "h264");
                Assert.Equal(1, router.Publish(snapshot, "/cam", image, 100).Rejected);
                var hugeId = new SensorCompressedImageFrame(145, new string('x', 2000), new byte[] { 1 }, "png");
                Assert.Equal(1, router.Publish(snapshot, "/cam", hugeId, 100).Rejected);
                output.Dispose();
                Assert.Empty(RerunIngressRecording.Decode(output.RecordingPath));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        private static RerunTransportSession OpenIngressOutput()
            => new RerunTransportSession(9, "inbound", Path.Combine(Path.GetTempPath(), "ingress.rrd"), 128, 4, 5000);

        private static PackedPointCloudFrame PaddedCloud(byte[] bytes, int x)
        {
            BitConverter.GetBytes((float)x).CopyTo(bytes, 4);
            BitConverter.GetBytes(2f).CopyTo(bytes, 8);
            BitConverter.GetBytes(3f).CopyTo(bytes, 12);
            BitConverter.GetBytes(0x123456u).CopyTo(bytes, 16);
            var fields = new[] {
                new PointCloudPackedField("z", 12, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("x", 4, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("y", 8, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("rgb", 16, PointCloudPackedNumericType.Float32)
            };
            return new PackedPointCloudFrame(1700000000000000122UL + (ulong)x, "laser", 1, 1,
                fields, 20, bytes, true, "/lidar", ownsPooledData: true);
        }

        private sealed class IngressObserver : IFoxRunIngressSession
        {
            public IngressObserver(FoxRunTransportId id, ulong generation = 9)
            {
                Id = id;
                Generation = generation;
            }

            internal readonly List<FoxRunIngressFrame> Seen = new List<FoxRunIngressFrame>();
            internal bool Throw;
            public FoxRunTransportId Id { get; }
            public ulong Generation { get; }
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public FoxRunTransportPublishResult PublishIngress(in FoxRunIngressFrame frame)
            {
                if (Throw) throw new InvalidOperationException("Endpoint offline");
                Seen.Add(frame);
                return FoxRunTransportPublishResult.Accepted();
            }
            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
                => throw new NotSupportedException();
            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => throw new NotSupportedException();
            void IDisposable.Dispose() { }
        }
    }
}
