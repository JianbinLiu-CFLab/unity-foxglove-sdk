// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Camera backpressure cooldown and encoded-frame budget decisions.

using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>Verifies whether camera pressure blocks capture and updates the cooldown.</summary>
    [Trait("Domain", "Sensors")]
    public sealed class CameraBackpressurePolicyTests
    {
        /// <summary>Disabled pressure adaptation and unchanged drop counts allow capture.</summary>
        [Theory]
        [InlineData(false, 0)]
        [InlineData(true, 5)]
        public void UnchangedDropsOrDisabledPolicyAllowCapture(bool enabled, long previousDrops)
        {
            var result = CameraBackpressurePolicy.Evaluate(enabled, 10, 5, previousDrops, 5, 0);
            Assert.True(result.AllowCapture);
            Assert.False(result.PressureObserved);
        }

        /// <summary>New drops block capture with positive cooldown and extend it on another drop.</summary>
        [Fact]
        public void AdditionalDropsExtendCameraCooldown()
        {
            var first = CameraBackpressurePolicy.Evaluate(true, 10, 3, 0, 1, 0);
            Assert.False(first.AllowCapture);
            Assert.True(first.SkippedByCooldown);
            Assert.True(first.PressureObserved);
            Assert.Equal(13d, first.NextCooldownUntilSec);
            Assert.Equal(1L, first.NextDropCount);

            var initial = CameraBackpressurePolicy.Evaluate(true, 10, 5, 0, 1, 0);
            var second = CameraBackpressurePolicy.Evaluate(true, 12, 5, initial.NextDropCount, 2, initial.NextCooldownUntilSec);
            Assert.False(second.AllowCapture);
            Assert.Equal(17d, second.NextCooldownUntilSec);
            Assert.Equal(2L, second.NextDropCount);
        }

        /// <summary>With no new drops, capture resumes after the previous cooldown expires.</summary>
        [Theory]
        [InlineData(11, false)]
        [InlineData(16, true)]
        public void ActiveCameraCooldownBlocksCapture(double seconds, bool canCapture)
        {
            var result = CameraBackpressurePolicy.Evaluate(true, seconds, 5, 10, 10, 15);
            Assert.Equal(canCapture, result.AllowCapture);
            Assert.Equal(!canCapture, result.SkippedByCooldown);
        }

        /// <summary>Zero cooldown records backpressure while allowing the current and next captures.</summary>
        [Fact]
        public void ZeroCooldownRecordsPressureWithoutSkippingCapture()
        {
            var first = CameraBackpressurePolicy.Evaluate(true, 10, 0, 0, 1, 0);
            Assert.True(first.AllowCapture);
            Assert.True(first.PressureObserved);

            var second = CameraBackpressurePolicy.Evaluate(true, 10.1, 0, first.NextDropCount, 1, first.NextCooldownUntilSec);
            Assert.True(second.AllowCapture);
        }

        /// <summary>Encoded frame sizes at or below the budget are accepted.</summary>
        [Theory]
        [InlineData(9999, 0, false)]
        [InlineData(null, 0, false)]
        [InlineData(100, 200, false)]
        [InlineData(200, 200, false)]
        [InlineData(201, 200, true)]
        public void CameraBudgetAppliesOnlyToEncodedPayloadBytes(int? length, int budget, bool exceeds)
        {
            var payload = length is int count ? new byte[count] : null;
            Assert.Equal(exceeds, CameraBackpressurePolicy.ExceedsBudget(payload, budget));
        }
    }
}
