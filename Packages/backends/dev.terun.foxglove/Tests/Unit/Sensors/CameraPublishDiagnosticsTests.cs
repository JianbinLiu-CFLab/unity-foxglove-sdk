// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class CameraPublishDiagnosticsTests
    {
        [Fact]
        public void HealthSkipCountersMapSeparatelyAndResetAfterSummary()
        {
            var diagnostics = new CameraPublishDiagnostics();
            diagnostics.RecordHealthSkip(CameraPipelineHealthSkipReason.ReadbackQueueFull);
            diagnostics.RecordHealthSkip(CameraPipelineHealthSkipReason.EncodeQueueFull);
            diagnostics.RecordHealthSkip(CameraPipelineHealthSkipReason.CompletedQueueFull);
            diagnostics.RecordHealthSkip(CameraPipelineHealthSkipReason.PixelBudgetExceeded);
            diagnostics.RecordHealthSkip(CameraPipelineHealthSkipReason.VideoOutputQueueFull);
            diagnostics.RecordHealthSkip(CameraPipelineHealthSkipReason.RenderPressureCooldown);

            diagnostics.LogCameraIfNeeded(
                enabled: true,
                nowSeconds: 1.0,
                intervalSeconds: 0.5,
                pendingReadbacks: 0,
                encodeQueueDepth: 0,
                completedQueueDepth: 0,
                out var first);

            Assert.NotNull(first);
            Assert.Contains("skips(readback=0,encode=0,completed=0,pixels=0,rateSkip=0,cooldownSkip=1,mainLoopSkip=0)", first, StringComparison.Ordinal);
            Assert.Contains("healthSkips(readback=1,encode=1,completed=1,pixels=1,renderPressureSkip=1,videoOutputSkip=1)", first, StringComparison.Ordinal);

            diagnostics.LogCameraIfNeeded(
                enabled: true,
                nowSeconds: 2.0,
                intervalSeconds: 0.5,
                pendingReadbacks: 0,
                encodeQueueDepth: 0,
                completedQueueDepth: 0,
                out var second);

            Assert.NotNull(second);
            Assert.Contains("cooldownSkip=0", second, StringComparison.Ordinal);
            Assert.Contains("healthSkips(readback=0,encode=0,completed=0,pixels=0,renderPressureSkip=0,videoOutputSkip=0)", second, StringComparison.Ordinal);
        }

        [Fact]
        public void ReadbackTimingRingWrapsWithoutDroppingLatestRequest()
        {
            var timing = new CameraReadbackTiming();
            var oldTicks = System.Diagnostics.Stopwatch.GetTimestamp() - System.Diagnostics.Stopwatch.Frequency / 10;
            for (var i = 1UL; i <= 10UL; i++)
                timing.Remember(i, oldTicks, maxTrackedRequests: 4);

            Assert.Equal(0d, timing.TakeLatencyMs(1UL));
            Assert.True(timing.TakeLatencyMs(9UL) > 0d);
            Assert.True(timing.TakeLatencyMs(10UL) > 0d);
            Assert.Equal(0d, timing.TakeLatencyMs(10UL));
            timing.Clear();
            Assert.Equal(0d, timing.TakeLatencyMs(8UL));
        }
    }
}
