// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Reflection;
using Foxglove.Schemas;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class PointCloudQosSamplingTests
    {
        /// <summary>PointCloudQoS computes packed strides, enforces byte/point budgets, and performs uniform and voxel sampling.</summary>
        [Fact]
        public void PointCloudQoSStrideBudgetUniformAndVoxelSamplingHold()
        {
            var xyz = new PointCloudFrame();
            xyz.Points.Add(new PointCloudPoint(1, 2, 3));
            Assert.Equal(12, PointCloudQoS.ComputePackedStride(xyz));

            var optional = new PointCloudFrame();
            optional.Points.Add(new PointCloudPoint(1, 2, 3) { Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.001f });
            Assert.Equal(26, PointCloudQoS.ComputePackedStride(optional));

            var mixed = new PointCloudFrame();
            mixed.Points.Add(new PointCloudPoint(1, 2, 3));
            mixed.Points.Add(new PointCloudPoint(4, 5, 6) { Ring = 2 });
            Assert.Equal(14, PointCloudQoS.ComputePackedStride(mixed));

            var absTime = new PointCloudFrame { EmitAbsoluteTimeNs = true };
            absTime.Points.Add(new PointCloudPoint(1, 2, 3) { TimeOffsetSeconds = 0.001f });
            Assert.Equal(PointCloudPackedDataBuilder.BuildLayout(absTime).Stride, (uint)PointCloudQoS.ComputePackedStride(absTime));

            Assert.Equal(1000, PointCloudQoS.ComputeEffectivePointBudget(1000, 4096, 0, 12));
            Assert.Equal(4096, PointCloudQoS.ComputeEffectivePointBudget(5000, 4096, 0, 12));
            Assert.Equal(100, PointCloudQoS.ComputeEffectivePointBudget(5000, 4096, 1200, 12));
            Assert.Equal(50, PointCloudQoS.ComputeEffectivePointBudget(5000, 50, 1200, 12));
            Assert.Equal(0, PointCloudQoS.ComputeEffectivePointBudget(10, 4096, 11, 12));

            Assert.Equal(new[] { 0, 3, 6, 9 }, PointCloudQoS.BuildUniformSampleIndices(10, 4));
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, PointCloudQoS.BuildUniformSampleIndices(5, 5));
            Assert.Equal(new[] { 0 }, PointCloudQoS.BuildUniformSampleIndices(5, 1));
            Assert.Empty(PointCloudQoS.BuildUniformSampleIndices(0, 4));

            Assert.Equal(2, (int)PointCloudSamplingMode.VoxelGrid);
            var voxelFrame = new PointCloudFrame();
            voxelFrame.Points.Add(new PointCloudPoint(0.01f, 0.01f, 0.01f) { Intensity = 0.75f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.001f });
            voxelFrame.Points.Add(new PointCloudPoint(0.09f, 0.09f, 0.09f) { Intensity = 0.1f, Ring = 8 });
            voxelFrame.Points.Add(new PointCloudPoint(0.11f, 0.01f, 0.01f));
            var indices = PointCloudQoS.BuildVoxelSampleIndices(voxelFrame, 0.1f);
            Assert.Equal(new[] { 0, 2 }, indices);
            Assert.Equal(0.75f, voxelFrame.Points[indices[0]].Intensity);

            var negative = new PointCloudFrame();
            negative.Points.Add(new PointCloudPoint(-0.01f, 0f, 0f));
            negative.Points.Add(new PointCloudPoint(0f, 0f, 0f));
            Assert.Equal(new[] { 0, 1 }, PointCloudQoS.BuildVoxelSampleIndices(negative, 0.1f));
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, PointCloudQoS.BuildVoxelSampleIndices(
                new PointCloudFrame { Points = { new PointCloudPoint(0, 0, 0), new PointCloudPoint(1, 0, 0), new PointCloudPoint(2, 0, 0), new PointCloudPoint(3, 0, 0), new PointCloudPoint(4, 0, 0) } },
                0f));
        }

        [Fact]
        public void QoSAbsoluteTimeAndPackedStrideCompactionHold()
        {
            var absFrame = new PointCloudFrame { UnixNs = 123UL, FrameId = "os_lidar", EmitAbsoluteTimeNs = true };
            absFrame.Points.Add(new PointCloudPoint(0f, 0f, 0f) { TimeOffsetSeconds = 0.00f });
            absFrame.Points.Add(new PointCloudPoint(1f, 0f, 0f) { TimeOffsetSeconds = 0.01f });
            absFrame.Points.Add(new PointCloudPoint(2f, 0f, 0f) { TimeOffsetSeconds = 0.02f });
            var reduced = new PointCloudQoSReducer().PrepareFrameForQoS(
                absFrame, 456UL, "fallback", maxPoints: 2, maxPackedBytes: 0, PointCloudSamplingMode.FirstPoints, 0f, false, out var layout);
            Assert.NotNull(reduced);
            Assert.True(reduced.EmitAbsoluteTimeNs);
            Assert.True(layout.HasAbsoluteTime && layout.Fields.Any(f => f.Name == "t"));

            var nativePts = new[]
            {
                new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.05f, IsValid = 1 },
                new VirtualLidarPointData { X = 9f, Y = 9f, Z = 9f, IsValid = 0, TimeOffsetSeconds = 9f },
                new VirtualLidarPointData { X = 4f, Y = 5f, Z = 6f, Intensity = 0.75f, Reflectivity = 0.5f, Ring = 8, TimeOffsetSeconds = 0.075f, IsValid = 1 }
            };
            var packed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(nativePts, emitAbsoluteTimeNs: true);
            Assert.Equal(60, packed.Data.Length);
            Assert.Equal(0.05f, BitConverter.ToSingle(packed.Data, 22));
            Assert.Equal((uint)Math.Round((double)0.05f * 1_000_000_000d, MidpointRounding.AwayFromZero), BitConverter.ToUInt32(packed.Data, 26));
            Assert.Equal(0.075f, BitConverter.ToSingle(packed.Data, 52));
            Assert.Equal((uint)Math.Round((double)0.075f * 1_000_000_000d, MidpointRounding.AwayFromZero), BitConverter.ToUInt32(packed.Data, 56));

            var managed = new PointCloudFrame { EmitAbsoluteTimeNs = true };
            managed.Points.Add(new PointCloudPoint(1f, 2f, 3f) { Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.05f });
            managed.Points.Add(new PointCloudPoint(4f, 5f, 6f) { Intensity = 0.75f, Reflectivity = 0.5f, Ring = 8, TimeOffsetSeconds = 0.075f });
            var managedPacked = PointCloudPackedDataBuilder.Build(managed);
            Assert.Equal(BitConverter.ToUInt32(managedPacked.Data, 26), BitConverter.ToUInt32(packed.Data, 26));
            Assert.Equal(BitConverter.ToUInt32(managedPacked.Data, 56), BitConverter.ToUInt32(packed.Data, 56));

            var toNs = typeof(PointCloudPackedDataBuilder).GetMethod("TimeOffsetSecondsToNanoseconds", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(toNs);
            Assert.Equal(1u, (uint)toNs.Invoke(null, new object[] { 0.0000000006f }));
            Assert.Equal((uint)Math.Round(1.2345678f * 1_000_000_000d, MidpointRounding.AwayFromZero), (uint)toNs.Invoke(null, new object[] { 1.2345678f }));
            Assert.Equal((uint)Math.Round(4.294967f * 1_000_000_000d, MidpointRounding.AwayFromZero), (uint)toNs.Invoke(null, new object[] { 4.294967f }));
            Assert.Equal(uint.MaxValue, (uint)toNs.Invoke(null, new object[] { 10.0f }));
            Assert.Equal(0u, (uint)toNs.Invoke(null, new object[] { float.NaN }));
        }
    }
}
