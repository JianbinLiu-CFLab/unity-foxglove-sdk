// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class TimeBroadcasterConcurrencyTests
    {
        [Fact]
        public async Task SessionTimeBroadcasterAllowsAtMostOneConcurrentReservationPerInterval()
        {
            var broadcaster = new SessionTimeBroadcaster();
            var results = Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => broadcaster.TryReserveBroadcast(TimeSpan.TicksPerSecond, 10f)))
                .ToArray();

            await Task.WhenAll(results);

            Assert.Equal(1, results.Count(task => task.Result));
        }
    }
}
