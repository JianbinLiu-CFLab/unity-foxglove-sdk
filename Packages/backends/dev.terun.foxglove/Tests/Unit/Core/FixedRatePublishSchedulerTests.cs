// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class FixedRatePublishSchedulerTests
    {
        [Fact]
        public void FixedRatePublishSchedulerHonorsDueBoundaries()
        {
            var state = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref state, false));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.05d, 10f, ref state, false));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.1d, 10f, ref state, false));
        }
    }
}
