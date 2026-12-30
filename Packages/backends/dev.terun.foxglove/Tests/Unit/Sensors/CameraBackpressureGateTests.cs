// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class CameraBackpressureGateTests
    {
        [Fact]
        public void BackpressureGateWarnsOnceWhenStatsUnsupportedAndBlocksOnDrops()
        {
            var gate = new CameraBackpressureGate();

            Assert.True(gate.AllowCapture(
                enabled: true,
                statsSupported: false,
                totalDroppedDataFrames: 0,
                currentTimeSec: 1.0,
                cooldownSeconds: 2.0f,
                logSkips: true,
                out var firstWarning));
            Assert.Contains("transport does not support drop stats; adaptation is inactive", firstWarning, StringComparison.Ordinal);

            Assert.True(gate.AllowCapture(
                enabled: true,
                statsSupported: false,
                totalDroppedDataFrames: 0,
                currentTimeSec: 1.5,
                cooldownSeconds: 2.0f,
                logSkips: true,
                out var repeatWarning));
            Assert.Null(repeatWarning);

            gate.Reset();
            Assert.True(gate.AllowCapture(
                enabled: true,
                statsSupported: false,
                totalDroppedDataFrames: 0,
                currentTimeSec: 2.0,
                cooldownSeconds: 2.0f,
                logSkips: true,
                out var afterResetWarning));
            Assert.NotNull(afterResetWarning);

            gate.Reset();
            Assert.True(gate.AllowCapture(
                enabled: true,
                statsSupported: true,
                totalDroppedDataFrames: 5,
                currentTimeSec: 10.0,
                cooldownSeconds: 2.0f,
                logSkips: true,
                out var baselineWarning));
            Assert.Null(baselineWarning);

            Assert.False(gate.AllowCapture(
                enabled: true,
                statsSupported: true,
                totalDroppedDataFrames: 6,
                currentTimeSec: 10.5,
                cooldownSeconds: 2.0f,
                logSkips: true,
                out var cooldownWarning));
            Assert.NotNull(cooldownWarning);
        }
    }
}
