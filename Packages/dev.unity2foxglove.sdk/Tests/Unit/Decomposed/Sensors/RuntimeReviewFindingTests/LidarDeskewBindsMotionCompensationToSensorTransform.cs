// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed partial class RuntimeReviewFindingTests
    {
        [Fact]
        public void LidarDeskewBindsMotionCompensationToSensorTransform()
            => new SensorReviewAndAuthorityContractsTests()
                .SensorClockGenerationLifecycleAndLidarConfigContractsHold();
    }
}
