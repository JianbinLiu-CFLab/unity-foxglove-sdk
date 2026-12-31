// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class TimeBroadcasterRateTests
    {
        [Fact]
        public void SessionTimeBroadcasterInvalidRatesUseTenHertzBoundary()
        {
            var broadcaster = new SessionTimeBroadcaster();
            var startTicks = TimeSpan.TicksPerSecond * 3L;
            var defaultWindow = TimeSpan.TicksPerSecond / 10;

            Assert.True(broadcaster.TryReserveBroadcast(startTicks, float.NegativeInfinity));
            Assert.False(broadcaster.TryReserveBroadcast(startTicks + defaultWindow - 1, float.NegativeInfinity));
            Assert.True(broadcaster.TryReserveBroadcast(startTicks + defaultWindow, float.NegativeInfinity));
        }
    }
}
