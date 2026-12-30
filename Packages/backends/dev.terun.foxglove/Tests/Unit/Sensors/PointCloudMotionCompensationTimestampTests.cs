// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Numerics;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class PointCloudMotionCompensationTimestampTests
    {
        [Fact]
        public void ScanStartUsesScanStartWhenLeadingSlotsAreInvalid()
        {
            const ulong scanStart = 1_000_000_000UL;
            var source = new[]
            {
                new VirtualLidarPointData { IsValid = 0 },
                new VirtualLidarPointData { IsValid = 1, TimeOffsetSeconds = 0.25f }
            };
            var request = new PointCloudMotionCompensationRequest(
                "deskewed",
                PointCloudMotionCompensationReferenceTime.ScanStart,
                PointCloudMotionCompensationInputConvention.ScanReferenceSensorFrame,
                Array.Empty<SensorMotionPoseSample>());

            var succeeded = PointCloudMotionCompensator.TryCompensateVirtualLidar(
                source, source.Length, scanStart, request, out var result, out var error);

            Assert.True(succeeded, error);
            Assert.Equal(scanStart, result.ReferenceUnixNs);
        }

        [Fact]
        public void DistinctPoseHistoryTransformsAcquisitionPointAndClearsTimingMetadata()
        {
            const ulong scanStart = 1_000_000_000UL;
            var source = new[]
            {
                new VirtualLidarPointData
                {
                    X = 1f,
                    Y = 2f,
                    Z = 3f,
                    AcquisitionX = 1f,
                    AcquisitionY = 2f,
                    AcquisitionZ = 3f,
                    HasAcquisitionFrame = 1,
                    TimeOffsetSeconds = 0.5f,
                    IsValid = 1
                }
            };
            var request = new PointCloudMotionCompensationRequest(
                "deskewed",
                PointCloudMotionCompensationReferenceTime.ScanStart,
                PointCloudMotionCompensationInputConvention.AcquisitionTimeSensorFrame,
                new[]
                {
                    new SensorMotionPoseSample(scanStart, Vector3.Zero, Quaternion.Identity),
                    new SensorMotionPoseSample(scanStart + 1_000_000_000UL, new Vector3(1f, 0f, 0f), Quaternion.Identity)
                });

            var succeeded = PointCloudMotionCompensator.TryCompensateVirtualLidar(
                source, source.Length, scanStart, request, out var result, out var error);

            Assert.True(succeeded, error);
            Assert.InRange(result.Points[0].X, 1.49f, 1.51f);
            Assert.Equal(0f, result.Points[0].TimeOffsetSeconds);
            Assert.Equal(0, result.Points[0].HasAcquisitionFrame);
        }

        /// <summary>Motion compensation defaults, pose history interpolation, moving-wall deskew, negative offset fail-closed, ScanEnd reference, and topic routing hold.</summary>
        [Fact]
        public void MotionCompensationOptionsPoseHistoryMovingWallAndTopicRoutingHold()
        {
            var opts = PointCloudMotionCompensationOptions.CreateDefault();
            Assert.False(opts.Enabled);
            Assert.Equal(PointCloudMotionCompensationOutputPolicy.RawAndDeskewedTopic, opts.OutputPolicy);
            Assert.True(opts.PreserveRawOutput);
            Assert.Equal(PointCloudMotionCompensationOptions.DefaultDeskewedTopic, opts.DeskewedTopic);
            Assert.True(PointCloudMotionCompensationOptions.IsLikelySlamInputTopic("/unity/point_cloud2"));
            Assert.Equal(PointCloudMotionCompensationReferenceTime.ScanStart, opts.ReferenceTime);

            var history = new SensorMotionPoseHistory(capacity: 4, maxAgeNs: 10_000_000_000UL);
            history.Add(100UL, Vector3.Zero, Quaternion.Identity);
            history.Add(200UL, new Vector3(10f, 0f, 0f), Quaternion.Identity);
            Assert.True(SensorMotionPoseHistoryMath.TryInterpolate(history.Snapshot(), 150UL, out var midPose));
            Assert.Equal(5f, midPose.Translation.X, 4);
            Assert.True(history.Covers(100UL, 200UL));
            Assert.False(history.Covers(50UL, 200UL));

            var samplePts = new[]
            {
                new VirtualLidarPointData { X = 0f, AcquisitionX = 0f, TimeOffsetSeconds = 0f, IsValid = 1, HasAcquisitionFrame = 1 },
                new VirtualLidarPointData { X = 99f, AcquisitionX = 1f, Intensity = 0.5f, Reflectivity = 0.25f, TimeOffsetSeconds = 0.1f, Ring = 7, IsValid = 1, HasAcquisitionFrame = 1 }
            };
            var poses = new[]
            {
                new SensorMotionPoseSample(1_000_000_000UL, Vector3.Zero, Quaternion.Identity),
                new SensorMotionPoseSample(1_200_000_000UL, new Vector3(2f, 0f, 0f), Quaternion.Identity)
            };
            var acqReq = new PointCloudMotionCompensationRequest("/deskewed", PointCloudMotionCompensationReferenceTime.ScanStart, PointCloudMotionCompensationInputConvention.AcquisitionTimeSensorFrame, poses);
            Assert.True(PointCloudMotionCompensator.TryCompensateVirtualLidar(samplePts, samplePts.Length, 1_000_000_000UL, acqReq, out var acqRes, out var acqErr), acqErr);
            Assert.Equal(2f, acqRes.Points[1].X, 4);
            Assert.Equal(0f, acqRes.Points[1].TimeOffsetSeconds);
            Assert.Equal(0.5f, acqRes.Points[1].Intensity);
            Assert.Equal(0.25f, acqRes.Points[1].Reflectivity);
            Assert.Equal((ushort)7, acqRes.Points[1].Ring);
            Assert.Equal(0, acqRes.Points[1].HasAcquisitionFrame);

            var rawPacked = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(samplePts, samplePts.Length, emitAbsoluteTimeNs: false, useAcquisitionFrameCoordinates: true);
            Assert.Equal(1f, BitConverter.ToSingle(rawPacked.Data, 26), 4);
            var refPacked = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(samplePts, samplePts.Length, emitAbsoluteTimeNs: false);
            Assert.Equal(99f, BitConverter.ToSingle(refPacked.Data, 26), 4);

            var midReq = new PointCloudMotionCompensationRequest("/deskewed", PointCloudMotionCompensationReferenceTime.ScanMidpoint, PointCloudMotionCompensationInputConvention.ScanReferenceSensorFrame, Array.Empty<SensorMotionPoseSample>());
            Assert.True(PointCloudMotionCompensator.TryCompensateVirtualLidar(samplePts, samplePts.Length, 1_000_000_000UL, midReq, out var midRes, out _));
            Assert.Equal(99f, midRes.Points[1].X, 4);
            Assert.Equal(1_050_000_000UL, midRes.ReferenceUnixNs);
            Assert.Equal(0f, midRes.Points[1].TimeOffsetSeconds);

            var endPts = new[]
            {
                new VirtualLidarPointData { X = 1f, TimeOffsetSeconds = 0f, IsValid = 1, HasAcquisitionFrame = 1 },
                new VirtualLidarPointData { X = 2f, TimeOffsetSeconds = 1f, IsValid = 1, HasAcquisitionFrame = 1 }
            };
            var endReq = new PointCloudMotionCompensationRequest("/deskewed", PointCloudMotionCompensationReferenceTime.ScanEnd, PointCloudMotionCompensationInputConvention.ScanReferenceSensorFrame, Array.Empty<SensorMotionPoseSample>());
            Assert.True(PointCloudMotionCompensator.TryCompensateVirtualLidar(endPts, endPts.Length, 1_000_000_000UL, endReq, out var endRes, out var endErr), endErr);
            Assert.Equal(2_000_000_000UL, endRes.ReferenceUnixNs);
            Assert.Equal(2f, endRes.Points[1].X);
            Assert.Equal(0f, endRes.Points[1].TimeOffsetSeconds);
            Assert.Equal(0, endRes.Points[1].HasAcquisitionFrame);

            var invalidOnly = new[] { new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, IsValid = 0, TimeOffsetSeconds = 0.05f } };
            Assert.True(PointCloudMotionCompensator.TryCompensateVirtualLidar(invalidOnly, 1, 1_000_000_000UL, acqReq, out var invRes, out var invErr), invErr);
            Assert.Equal(1, invRes.PointCount);
            Assert.Equal(1_000_000_000UL, invRes.ReferenceUnixNs);
            Assert.Equal(0, invRes.Points[0].IsValid);

            var negPts = new[] { new VirtualLidarPointData { X = 1f, TimeOffsetSeconds = -0.01f, IsValid = 1 } };
            var negReq = new PointCloudMotionCompensationRequest("/deskewed", PointCloudMotionCompensationReferenceTime.ScanStart, PointCloudMotionCompensationInputConvention.ScanReferenceSensorFrame, Array.Empty<SensorMotionPoseSample>());
            Assert.False(PointCloudMotionCompensator.TryCompensateVirtualLidar(negPts, 1, 1_000_000_000UL, negReq, out var negRes, out var negErr));
            Assert.Null(negRes);
            Assert.Contains("non-negative", negErr, StringComparison.Ordinal);

            const ulong scanStartNs = 1_000_000_000UL;
            const float velocity = 1.0f;
            const float scanSeconds = 0.1f;
            var wall = new VirtualLidarPointData[11];
            for (var i = 0; i < wall.Length; i++)
            {
                var t = scanSeconds * i / (wall.Length - 1);
                wall[i] = new VirtualLidarPointData { X = 5f, Y = 0.1f * i, AcquisitionX = 5f - velocity * t, AcquisitionY = 0.1f * i, TimeOffsetSeconds = t, IsValid = 1, HasAcquisitionFrame = 1 };
            }
            Assert.True(SpreadX(wall, useAcquisition: true) > 0.05f);
            Assert.True(SpreadX(wall, useAcquisition: false) < 0.001f);
            var wallReq = new PointCloudMotionCompensationRequest("/deskewed", PointCloudMotionCompensationReferenceTime.ScanStart, PointCloudMotionCompensationInputConvention.AcquisitionTimeSensorFrame, new[]
            {
                new SensorMotionPoseSample(scanStartNs, Vector3.Zero, Quaternion.Identity),
                new SensorMotionPoseSample(scanStartNs + (ulong)(scanSeconds * 1_000_000_000d), new Vector3(velocity * scanSeconds, 0f, 0f), Quaternion.Identity)
            });
            Assert.True(PointCloudMotionCompensator.TryCompensateVirtualLidar(wall, wall.Length, scanStartNs, wallReq, out var deskewed, out var deskewErr), deskewErr);
            Assert.True(SpreadX(deskewed.Points, useAcquisition: false) < 0.001f);

            var routed = new PackedPointCloudFrame(1UL, "os_lidar", 1U, 1U, new[] { new PointCloudPackedField("x", 0U, PointCloudPackedNumericType.Float32) }, 4U, new byte[4], true, "/unity/point_cloud2_deskewed", true);
            Assert.Equal("/unity/point_cloud2_deskewed", routed.Topic);
            Assert.True(routed.IsMotionCompensatedVisualization);
        }

        private static float SpreadX(VirtualLidarPointData[] points, bool useAcquisition)
        {
            var min = float.MaxValue;
            var max = float.MinValue;
            foreach (var p in points)
            {
                if (p.IsValid == 0) continue;
                var x = useAcquisition && p.HasAcquisitionFrame != 0 ? p.AcquisitionX : p.X;
                if (x < min) min = x;
                if (x > max) max = x;
            }
            return max - min;
        }
    }
}
