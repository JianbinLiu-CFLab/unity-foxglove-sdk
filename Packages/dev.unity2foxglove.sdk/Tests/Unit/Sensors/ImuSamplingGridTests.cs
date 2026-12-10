// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: IMU sample timing across physics ticks and queue capacity defaults.

using System.Collections.Generic;
using Unity.FoxgloveSDK.Sensors.Imu;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>Verifies the timing grid and queue capacity for virtual IMU samples.</summary>
    [Trait("Domain", "Sensors")]
    public sealed class ImuSamplingGridTests
    {
        /// <summary>Sampling stays on the requested grid above and below the physics tick rate.</summary>
        [Theory]
        [InlineData(200, 12)]
        [InlineData(50, 10)]
        public void TickPlansProduceUniformSampleSpacing(int targetRateHz, int tickCount)
        {
            const double physicsStepSeconds = 1.0 / 60.0;
            const double toleranceSeconds = 1e-9;
            var times = new List<double>();
            var nextIndex = 0L;
            var tickEnd = 0.0;

            for (var tick = 0; tick < tickCount; tick++)
            {
                var tickStart = tickEnd;
                tickEnd += physicsStepSeconds;
                var plan = ImuSubStep.PlanTickSamples(tickStart, tickEnd, targetRateHz, nextIndex, 512);
                for (var offset = 0; offset < plan.SampleCount; offset++)
                {
                    Assert.True(ImuSubStep.TryGetSampleTime(targetRateHz, plan.FirstSampleIndex + offset, out var time));
                    times.Add(time);
                }

                nextIndex = plan.NextSampleIndex;
            }

            Assert.True(times.Count > 1);
            Assert.True(times[0] >= 0);
            var period = 1.0 / targetRateHz;
            for (var index = 1; index < times.Count; index++)
            {
                Assert.True(times[index] > times[index - 1]);
                Assert.InRange(times[index] - times[index - 1], period - toleranceSeconds, period + toleranceSeconds);
            }
        }

        /// <summary>At 200 Hz, each sample advances the timestamp by exactly five milliseconds.</summary>
        [Theory]
        [InlineData(0, 0UL)]
        [InlineData(1, 5_000_000UL)]
        [InlineData(2, 10_000_000UL)]
        [InlineData(10, 50_000_000UL)]
        public void TimestampUsesTheSampleGrid(long sampleIndex, ulong offsetNs)
        {
            const ulong epochNs = 1_000_000_000UL;
            Assert.Equal(epochNs + offsetNs, ImuSubStep.SampleTimestampNs(epochNs, sampleIndex, 200));
        }

        /// <summary>Queue capacity follows the sampling rate within the configured bounds.</summary>
        [Theory]
        [InlineData(200, 40)]
        [InlineData(0, 8)]
        [InlineData(5000, 512)]
        public void QueueCapacityFollowsRateWithBounds(int targetRateHz, int capacity)
        {
            Assert.Equal(capacity, ImuSubStep.ComputeQueueCapacity(targetRateHz, 8, 512));
        }
    }
}
