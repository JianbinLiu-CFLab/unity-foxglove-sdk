using System.Collections.Generic;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core.Session
{
    public sealed class SubscriptionRegistrySharedChannelDemandTests
    {
        [Fact]
        public void DisconnectingOneClientPreservesSharedChannelDemandAndRecipient()
        {
            const uint channelId = 43;
            var registry = new SubscriptionRegistry();
            registry.AddSubscription(clientId: 11, subscriptionId: 21, channelId: channelId);
            registry.AddSubscription(clientId: 12, subscriptionId: 22, channelId: channelId);

            var disconnected = registry.RemoveClientPreservingData(12);

            Assert.Equal((22u, channelId), Assert.Single(disconnected));
            Assert.True(registry.HasSubscribersForChannel(channelId));
            var recipients = new List<(uint clientId, uint subscriptionId)>();
            registry.CopySubscribersForChannel(channelId, recipients);
            Assert.Equal((11u, 21u), Assert.Single(recipients));

            registry.RemoveClientPreservingData(11);

            Assert.False(registry.HasSubscribersForChannel(channelId));
            registry.CopySubscribersForChannel(channelId, recipients);
            Assert.Empty(recipients);
        }
    }
}
