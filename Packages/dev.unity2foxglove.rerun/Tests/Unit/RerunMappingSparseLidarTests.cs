// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingSparseLidarTests
    {
        private static PackedPointCloudFrame LidarSlots(int validCount, bool dense, params float[] xyz)
        {
            var bytes = new byte[xyz.Length * sizeof(float)];
            Buffer.BlockCopy(xyz, 0, bytes, 0, bytes.Length);
            return new PackedPointCloudFrame(101, "lidar", 1, (uint)(xyz.Length / 3), new[]
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("y", 4, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("z", 8, PointCloudPackedNumericType.Float32)
            }, 12, bytes, dense, validCount: validCount);
        }

        [Fact]
        public void VirtualLidarSkipsOnlyDeclaredMissingRaysAndKeepsLaterReturns()
        {
            var output = new RerunTransportSession(7, "lidar", Path.Combine(Path.GetTempPath(), "sparse.rrd"), 64, 4, 5000);
            try
            {
                using (output)
                {
                    using var cloud = LidarSlots(2, false, 1, 2, 3, float.NaN, float.NaN, float.NaN, 4, 5, 6);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, cloud, 1).Accepted);
                    using var underreported = LidarSlots(1, false, 1, 2, 3, 4, 5, 6);
                    using var overreported = LidarSlots(2, false,
                        1, 2, 3, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
                    using var malformed = LidarSlots(1, false, 1, 2, 3, float.NaN, 0, 0);
                    using var dense = LidarSlots(1, true, 1, 2, 3, float.NaN, float.NaN, float.NaN);
                    foreach (var invalid in new[] { underreported, overreported, malformed, dense })
                        Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, invalid, 2).Rejected);
                    Assert.False(RerunPointCloudIngressMapper.TryConvert(cloud, 4096, out _, out _));
                }
                var row = Assert.Single(RerunIngressRecording.Decode(output.RecordingPath));
                Assert.Equal(new float[] { -2, 3, -1, -5, 6, -4 }, row.Values);
                Assert.Equal(101, row.Time);
                RerunMappingRangeSensorTests.RetainRangeSensorEvidence(output.RecordingPath);
            }
            finally
            {
                File.Delete(output.RecordingPath);
            }
        }
    }
}
