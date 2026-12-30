// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Linq;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class SubscriptionDemandTests
    {
        [Fact]
        public void CopySubscribersForChannelIsolatesCallerAndTracksDemand()
        {
            var registry = new SubscriptionRegistry();
            Assert.False(registry.HasSubscribersForChannel(7));

            var sub = new[] { ((uint)11, (uint)7) };
            Assert.True(registry.TryAddSubscriptions(1, sub, out _, out var error));
            Assert.Null(error);
            Assert.True(registry.HasSubscribersForChannel(7));

            var target = new List<(uint clientId, uint subscriptionId)> { (99u, 99u) };
            registry.CopySubscribersForChannel(7, target);
            var copied = Assert.Single(target);
            Assert.Equal((1u, 11u), copied);

            registry.RemoveClient(1);
            Assert.False(registry.HasSubscribersForChannel(7));
            Assert.Single(target);
        }

        [Fact]
        public void SubscriptionRegistryRejectsExceedingPerClientLimit()
        {
            var registry = new SubscriptionRegistry();
            var subs = Enumerable.Range(1, SubscriptionRegistry.MaxSubscriptionsPerClient + 1)
                .Select(i => ((uint)i, (uint)i))
                .ToArray();

            Assert.False(registry.TryAddSubscriptions(1, subs, out _, out var error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.False(registry.HasSubscribersForChannel(1));
        }
    }
}
