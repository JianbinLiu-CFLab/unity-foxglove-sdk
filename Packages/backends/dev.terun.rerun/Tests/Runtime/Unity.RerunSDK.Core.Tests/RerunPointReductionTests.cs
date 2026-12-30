// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Checks how large point clouds are thinned out before they are encoded.

using System.Linq;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Xunit;

namespace Unity.RerunSDK.Core.Tests
{
    public class RerunPointReductionTests
    {
        private static RerunPoint3D[] PointsAlongX(params float[] x)
            => x.Select((value, index) => new RerunPoint3D(new RerunVec3(value, 0f, 0f), (uint)index, 0.01f)).ToArray();

        private static uint[] KeptPoints(RerunPoint3D[] points, float voxelSize, int maxPoints)
        {
            var count = new RerunPointReduction().Reduce(points, points.Length, voxelSize, maxPoints);
            return points.Take(count).Select(point => point.ColorRgba).ToArray();
        }

        [Fact]
        public void NothingIsRemovedByDefault()
            => Assert.Equal(new uint[] { 0, 1, 2, 3 }, KeptPoints(PointsAlongX(0f, 0f, float.NaN, 5f), 0f, 0));

        [Fact]
        public void VoxelsKeepTheFirstPointOfEachCell()
            => Assert.Equal(
                new uint[] { 0, 2, 3, 5 },
                KeptPoints(PointsAlongX(0.1f, 0.9f, -0.1f, 1.0f, -0.9f, -1.1f), 1f, 0));

        [Fact]
        public void VoxelsRemovePointsWithoutAPosition()
            => Assert.Equal(
                new uint[] { 0, 3 },
                KeptPoints(PointsAlongX(0f, float.NaN, float.PositiveInfinity, 1000000f), 0.0001f, 0));

        [Fact]
        public void VoxelsOfOneCloudDoNotAffectTheNext()
        {
            var reduction = new RerunPointReduction();
            Assert.Equal(1, reduction.Reduce(PointsAlongX(0f, 0.1f), 2, 1f, 0));
            Assert.Equal(1, reduction.Reduce(PointsAlongX(0f, 0.1f), 2, 1f, 0));
        }

        [Theory]
        [InlineData(4, new uint[] { 0, 3, 6, 9 })]
        [InlineData(2, new uint[] { 0, 9 })]
        [InlineData(1, new uint[] { 0 })]
        [InlineData(10, new uint[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })]
        [InlineData(20, new uint[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })]
        public void TheLimitKeepsPointsFromTheWholeCloud(int maxPoints, uint[] expected)
            => Assert.Equal(expected, KeptPoints(PointsAlongX(0, 1, 2, 3, 4, 5, 6, 7, 8, 9), 0f, maxPoints));

        [Fact]
        public void TheLimitAppliesAfterTheVoxels()
            => Assert.Equal(
                new uint[] { 0, 4 },
                KeptPoints(PointsAlongX(0f, 0.1f, 0.2f, 1f, 2f, 2.1f), 1f, 2));
    }
}
