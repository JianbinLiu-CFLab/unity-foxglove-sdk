// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunProviderModelTests
    {
        /// <summary>Declaration attributes expose open Provider IDs and neutral delivery axes without legacy ROS/endpoint aliases.</summary>
        [Fact]
        public void DeclarationSurfaceTransportIdentityAndDeliveryPolicyStayNeutralAndStrict()
        {
            var fieldProps = typeof(TerunAttribute).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.DeclaringType == typeof(TerunAttribute)).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            var aggregateProps = typeof(TerunMessageAttribute).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.DeclaringType == typeof(TerunMessageAttribute)).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

            Assert.True(fieldProps.SetEquals(new[] { "Topic", "Hz", "SchemaName", "Policy", "Mode", "PublishTransportIds", "SubscribeTransportId", "Encoding", "Reliability", "Durability", "History", "Depth", "ProtobufFieldNumber", "Tolerance", "OnlyIf" }));
            Assert.True(aggregateProps.SetEquals(new[] { "Topic", "Hz", "SchemaName", "Policy", "PublishTransportIds", "Encoding", "Reliability", "Durability", "History", "Depth", "Tolerance", "OnlyIf" }));
            Assert.Equal(4, Convert.ToInt32(TerunPolicy.Trigger));
            Assert.Equal(new[] { "FixedRate", "Change", "Trigger" }, Enum.GetNames(typeof(TerunPolicy)));

            var ws = new TerunTransportId(FoxgloveWebSocketTransport.Id);
            Assert.Equal(FoxgloveWebSocketTransport.TransportId, ws);
            Assert.Equal("foxglove.websocket", ws.Value);
            Assert.True(TerunTransportId.TryCreate("example.transport", out var custom) && custom.Value == "example.transport");
            Assert.Equal(custom, new TerunTransportId("example.transport"));
            Assert.False(TerunTransportId.TryCreate("Everything", out _));
            Assert.False(TerunTransportId.TryCreate("ros2_native", out _));
            Assert.False(TerunTransportId.TryCreate("Example.Transport", out _));
            Assert.False(TerunTransportId.TryCreate(" example.transport", out _));

            var systemDefault = new TerunDeliveryPolicy(TerunDeliveryReliability.SystemDefault, TerunDeliveryDurability.SystemDefault, TerunDeliveryHistory.SystemDefault, 0);
            Assert.Equal(TerunDeliveryReliability.SystemDefault, systemDefault.Reliability);
            Assert.Equal(TerunDeliveryDurability.SystemDefault, systemDefault.Durability);
            Assert.Equal(TerunDeliveryHistory.SystemDefault, systemDefault.History);
            var explicitPolicy = new TerunDeliveryPolicy(TerunDeliveryReliability.BestEffort, TerunDeliveryDurability.TransientLocal, TerunDeliveryHistory.KeepAll, 0);
            Assert.Equal(TerunDeliveryReliability.BestEffort, explicitPolicy.Reliability);
            Assert.Equal(TerunDeliveryDurability.TransientLocal, explicitPolicy.Durability);
            Assert.Equal(TerunDeliveryHistory.KeepAll, explicitPolicy.History);
            Assert.Equal(TerunDeliveryReliability.ProviderDefault, TerunDeliveryPolicy.ProviderDefault.Reliability);
            Assert.Equal(TerunDeliveryDurability.ProviderDefault, TerunDeliveryPolicy.ProviderDefault.Durability);
            Assert.Equal(TerunDeliveryHistory.ProviderDefault, TerunDeliveryPolicy.ProviderDefault.History);
            Assert.Equal(0, TerunDeliveryPolicy.ProviderDefault.Depth);
            Assert.Throws<ArgumentException>(() => new TerunDeliveryPolicy(TerunDeliveryReliability.Reliable, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepAll, 1));
            Assert.Throws<ArgumentException>(() => new TerunDeliveryPolicy(TerunDeliveryReliability.Reliable, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepLast, 0));

            var assembly = typeof(TerunAttribute).Assembly;
            foreach (var retiredType in new[]
            {
                "Unity.FoxgloveSDK.Components.TerunEndpoint",
                "Unity.FoxgloveSDK.Components.TerunResolvedQos",
                "Unity.FoxgloveSDK.Components.TerunQosProfile",
                "Unity.FoxgloveSDK.Components.TerunQosReliability",
                "Unity.FoxgloveSDK.Components.TerunQosDurability",
                "Unity.FoxgloveSDK.Components.TerunQosHistory"
            })
            {
                Assert.Null(assembly.GetType(retiredType, false));
            }
            Assert.Equal(assembly, typeof(TerunDeliveryPolicy).Assembly);
            Assert.Equal(assembly, typeof(TerunTransportId).Assembly);
        }

        /// <summary>Directional publish and subscribe session states freeze canonical snapshots, recapture on new generation, and clamp admission bounds.</summary>
        [Fact]
        public void PublishAndSubscribeSessionsFreezeSnapshotsAndClampBounds()
        {
            var delivery = new TerunDeliveryPolicy(TerunDeliveryReliability.BestEffort, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepLast, 5);
            var publishState = new TerunPublishSessionState();
            var firstPub = publishState.BeginIfNeeded(new[] { new TerunTransportId("z.provider"), FoxgloveWebSocketTransport.TransportId, new TerunTransportId("a.provider") }, TerunEncoding.MessagePack, 30f, delivery);
            var repeatedPub = publishState.BeginIfNeeded(new[] { new TerunTransportId("other.provider") }, TerunEncoding.JSON, 5f, TerunDeliveryPolicy.ProviderDefault);
            Assert.Same(firstPub, repeatedPub);
            Assert.Equal(1UL, firstPub.SessionGeneration);
            Assert.Equal(new[] { "a.provider", "foxglove.websocket", "z.provider" }, firstPub.PublishTransportIds.Select(id => id.Value));
            Assert.Equal(TerunEncoding.MessagePack, firstPub.WebSocketEncoding);
            Assert.True(firstPub.DefaultDeliveryPolicy.Equals(delivery));

            var endedPub = publishState.End();
            Assert.False(endedPub.SessionActive);
            var secondPub = publishState.BeginIfNeeded(new[] { FoxgloveWebSocketTransport.TransportId }, TerunEncoding.Protobuf, float.NaN, TerunDeliveryPolicy.ProviderDefault);
            Assert.True(secondPub.SessionActive);
            Assert.Equal(2UL, secondPub.SessionGeneration);
            Assert.Equal(10f, secondPub.DefaultPublishRateHz);

            var subState = new TerunSubscriptionSessionState();
            var firstSub = subState.BeginIfNeeded(new TerunTransportId("example.source"), TerunEncoding.JSON, TerunDeliveryPolicy.ProviderDefault, 0, -1, 0);
            var repeatedSub = subState.BeginIfNeeded(FoxgloveWebSocketTransport.TransportId, TerunEncoding.Protobuf, TerunDeliveryPolicy.ProviderDefault, 100, 100, 1024);
            Assert.Same(firstSub, repeatedSub);
            Assert.Equal("example.source", firstSub.DefaultProvider.Value);
            Assert.Equal(1, firstSub.TransportAdmissionRateLimitHz);
            Assert.Equal(1, firstSub.DefaultSubscribeRateHz);
            Assert.Equal(1, firstSub.MaxPayloadBytes);

            var endedSub = subState.End();
            Assert.False(endedSub.SubscriptionsEnabled);
            Assert.Equal(1UL, endedSub.SessionGeneration);
            Assert.Equal(FoxgloveWebSocketTransport.TransportId, endedSub.DefaultProvider);
        }
    }
}
