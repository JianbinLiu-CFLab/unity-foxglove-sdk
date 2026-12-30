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

        [Fact]
        public void DemandTracksSubscribeUnsubscribeRemoveClientRebindAndChannelRemoval()
        {
            var registry = new SubscriptionRegistry();
            Assert.False(registry.HasSubscribersForChannel(42));

            registry.AddSubscription(clientId: 10, subscriptionId: 20, channelId: 42);
            Assert.True(registry.HasSubscribersForChannel(42));

            registry.RemoveSubscriptions(10, new[] { 20u });
            Assert.False(registry.HasSubscribersForChannel(42));

            registry.AddSubscription(clientId: 10, subscriptionId: 20, channelId: 42);
            registry.AddSubscription(clientId: 11, subscriptionId: 21, channelId: 43);
            registry.RemoveClient(10);
            Assert.False(registry.HasSubscribersForChannel(42));
            Assert.True(registry.HasSubscribersForChannel(43));

            Assert.False(registry.TryAddSubscription(11, 21, 44, out _));
            Assert.True(registry.HasSubscribersForChannel(43));
            Assert.False(registry.HasSubscribersForChannel(44));

            var copied = new List<(uint clientId, uint subscriptionId)>();
            registry.CopySubscribersForChannel(43, copied);
            Assert.Equal((11u, 21u), Assert.Single(copied));

            var removed = registry.RemoveChannel(43);
            Assert.Single(removed);
            Assert.False(registry.HasSubscribersForChannel(43));
        }
    }
}
