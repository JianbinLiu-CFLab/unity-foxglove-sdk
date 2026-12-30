// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit/Terun
// Purpose: Locks production discovery scans to double-precision monotonic deadlines.

using System;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Terun
{
    [Trait("Phase", "187")]
    [Trait("Domain", "LongUptime")]
    public sealed class LongUptimeScanTimerTests
    {
        [Fact]
        public void GeneratedSourceGateRetainsHalfSecondCadenceAtFloatPrecisionBoundary()
        {
            const double start = 8_388_608D;
            var nextScanAt = 0D;

            Assert.True(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start, ref nextScanAt));
            Assert.Equal(start + 0.5D, nextScanAt);
            Assert.False(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start + 0.25D, ref nextScanAt));
            Assert.True(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start + 0.5D, ref nextScanAt));
            Assert.Equal(start + 1D, nextScanAt);
            Assert.False(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start + 0.75D, ref nextScanAt));
        }
    }
}
