// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Reflection;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class PointCloudPublishPolicyTests
    {
        [Fact]
        public void PointCloudPublishStateWarnsOncePerSourceDrivenCycle()
        {
            var state = new PointCloudPublishState();
            state.MarkSourceDriven();
            Assert.True(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            Assert.True(state.ShouldLogTransformFallbackSuppressedWarning());
            Assert.False(state.ShouldLogTransformFallbackSuppressedWarning());

            state.ResetSourceDriven();
            Assert.False(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            Assert.True(state.ShouldLogTransformFallbackSuppressedWarning());
        }

        [Fact]
        public void PointCloudPackedDataBuilderRejectsPayloadOverBudget()
        {
            var layout = new PointCloudPackedDataBuilder.PointCloudLayout();
            typeof(PointCloudPackedDataBuilder.PointCloudLayout)
                .GetProperty(nameof(PointCloudPackedDataBuilder.PointCloudLayout.Stride))
                .SetValue(layout, 16u);
            var validator = typeof(PointCloudPackedDataBuilder)
                .GetMethod("ValidatePackedDataBudget", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(validator);

            var accepted = (int)validator.Invoke(null, new object[] { 2, layout });
            Assert.Equal(32, accepted);

            var tooManyPoints = (PointCloudPackedDataBuilder.MaxPackedDataBytes / 16) + 1;
            var ex = Assert.Throws<TargetInvocationException>(
                () => validator.Invoke(null, new object[] { tooManyPoints, layout }));
            var inner = Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains(PointCloudPackedDataBuilder.MaxPackedDataBytes.ToString(), inner.Message, StringComparison.Ordinal);
        }
    }
}
