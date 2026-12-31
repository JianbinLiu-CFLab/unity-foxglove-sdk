// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class PublishCadencePolicyTests
    {
        [Fact]
        public void FixedRatePublishSchedulerPublishesOnFirstUseAndRespectsDueBoundary()
        {
            var state = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.05d, 10f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.1d, 10f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.11d, 0f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.12d, 0f, ref state, nonPositivePublishesEveryFrame: true));
        }

        [Fact]
        public void PublisherRatePolicyResolvesManagerDefaultAndLocalOverride()
        {
            Assert.Equal(15f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 15f, 3f, hasManager: true));
            Assert.Equal(3f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 15f, 3f, hasManager: false));
            Assert.Equal(3f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 15f, 3f, hasManager: true));
            Assert.Equal(0f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 15f, 0f, hasManager: true));
        }

        /// <summary>FixedRatePublishScheduler holds target rates across frame rates, avoids burst catch-up after stalls, and resets on rate changes.</summary>
        [Fact]
        public void FixedRatePublishSchedulerMatchesTargetRatesWithoutStallBurst()
        {
            Assert.False(typeof(FixedRatePublishState).IsByRefLike);
            Assert.Equal(200, SimulatePublishes(20f, 60d, 10d, true));
            Assert.InRange(SimulatePublishes(20f, 50d, 10d, true), 195, 205);
            Assert.InRange(SimulatePublishes(20f, 21d, 10d, true), 195, 212);
            Assert.InRange(SimulatePublishes(20f, 15d, 10d, true), 145, 155);

            var stallState = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 20f, ref stallState, true));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(1d, 20f, ref stallState, true));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(1.001d, 20f, ref stallState, true));

            var nonPositiveState = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 0f, ref nonPositiveState, true));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0d, 0f, ref nonPositiveState, false));

            var resetState = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref resetState, true));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.01d, 10f, ref resetState, true));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.01d, 20f, ref resetState, true));
        }

        /// <summary>Stale FixedRatePublishState suppresses publishing after time resets until the state is cleared.</summary>
        [Fact]
        public void FixedRatePublishSchedulerRequiresResetAfterTimeReset()
        {
            var staleState = new FixedRatePublishState
            {
                HasSchedule = true,
                LastRateHz = 10f,
                NextDueSec = 100.1d
            };

            Assert.False(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref staleState, nonPositivePublishesEveryFrame: true));

            staleState = default;
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref staleState, nonPositivePublishesEveryFrame: true));
        }

        private static int SimulatePublishes(float rateHz, double frameHz, double seconds, bool nonPositivePublishesEveryFrame)
        {
            var state = default(FixedRatePublishState);
            var publishes = 0;
            var frames = (int)Math.Ceiling(frameHz * seconds);
            for (var frame = 0; frame < frames; frame++)
            {
                var nowSec = frame / frameHz;
                if (nowSec >= seconds)
                    break;
                if (FixedRatePublishScheduler.ShouldPublish(nowSec, rateHz, ref state, nonPositivePublishesEveryFrame))
                    publishes++;
            }

            return publishes;
        }
    }
}
