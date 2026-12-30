// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed class TerunPublishSessionPolicyTests
    {
        private static readonly TerunTransportId WebSocket =
            FoxgloveWebSocketTransport.TransportId;
        private static readonly TerunTransportId Provider =
            new TerunTransportId("unity2foxglove.test");
        private static readonly TerunDeliveryPolicy Delivery =
            new TerunDeliveryPolicy(
                TerunDeliveryReliability.BestEffort,
                TerunDeliveryDurability.TransientLocal,
                TerunDeliveryHistory.KeepAll,
                0);

        [Fact]
        public void InitialStateIsAnInertNonNullSnapshot()
        {
            var state = new TerunPublishSessionState();

            Assert.False(state.Current.SessionActive);
            Assert.Equal(0UL, state.Current.SessionGeneration);
            Assert.Empty(state.Current.PublishTransportIds);
            Assert.Equal(
                TerunDeliveryPolicy.ProviderDefault,
                state.Current.DefaultDeliveryPolicy);
        }

        [Fact]
        public void BeginCapturesCanonicalProviderOrderAndDirectionalDefaults()
        {
            var state = new TerunPublishSessionState();

            var policy = state.BeginIfNeeded(
                new[] { Provider, WebSocket },
                TerunEncoding.MessagePack,
                defaultPublishRateHz: 25f,
                Delivery);

            Assert.True(policy.SessionActive);
            Assert.Equal(1UL, policy.SessionGeneration);
            Assert.Equal(
                new[] { WebSocket, Provider },
                policy.PublishTransportIds);
            Assert.Equal(
                TerunEncoding.MessagePack,
                policy.WebSocketEncoding);
            Assert.Equal(25f, policy.DefaultPublishRateHz);
            Assert.Equal(Delivery, policy.DefaultDeliveryPolicy);
        }

        [Fact]
        public void RepeatedBeginFreezesUntilEndThenRecaptures()
        {
            var state = new TerunPublishSessionState();
            var first = state.BeginIfNeeded(
                new[] { WebSocket },
                TerunEncoding.Protobuf,
                10f,
                TerunDeliveryPolicy.ProviderDefault);

            var repeated = state.BeginIfNeeded(
                new[] { Provider },
                TerunEncoding.JSON,
                90f,
                Delivery);
            Assert.Same(first, repeated);

            state.End();
            var second = state.BeginIfNeeded(
                new[] { Provider },
                TerunEncoding.JSON,
                90f,
                Delivery);

            Assert.Equal(first.SessionGeneration + 1UL, second.SessionGeneration);
            Assert.Equal(new[] { Provider }, second.PublishTransportIds);
            Assert.Equal(TerunEncoding.JSON, second.WebSocketEncoding);
            Assert.Equal(Delivery, second.DefaultDeliveryPolicy);
        }

        [Fact]
        public void BeginningAfterMaxGenerationFailsClosed()
        {
            var state = new TerunPublishSessionState(ulong.MaxValue);

            Assert.Throws<InvalidOperationException>(() =>
                state.BeginIfNeeded(
                    new[] { WebSocket },
                    TerunEncoding.Protobuf,
                    10f,
                    TerunDeliveryPolicy.ProviderDefault));
            Assert.False(state.Current.SessionActive);
            Assert.Equal(ulong.MaxValue, state.Current.SessionGeneration);
        }
    }
}
