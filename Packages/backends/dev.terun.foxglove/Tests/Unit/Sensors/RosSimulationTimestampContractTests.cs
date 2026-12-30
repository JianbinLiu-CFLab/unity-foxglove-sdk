// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using Xunit;

namespace Unity2Foxglove.Ros2ForUnity.Tests
{
    public sealed class RosSimulationTimestampContractTests
    {
        [Fact]
        public void NegativeSecondsAreRejectedAndZeroRemainsValid()
        {
            Assert.False(
                Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityInboundTimestamp
                    .TryCreateUnixNanoseconds(-1, 0, out _));
            Assert.True(
                Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityInboundTimestamp
                    .TryCreateUnixNanoseconds(0, 0, out var zero));
            Assert.Equal(0UL, zero);
        }

        [Fact]
        public void NanosecondsMustStayWithinOneSecond()
        {
            Assert.False(
                Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityInboundTimestamp
                    .TryCreateUnixNanoseconds(0, 1_000_000_000, out _));
            Assert.True(
                Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityInboundTimestamp
                    .TryCreateUnixNanoseconds(1, 999_999_999, out var stamp));
            Assert.Equal(1_999_999_999UL, stamp);
        }
    }
}
#endif
