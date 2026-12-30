// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Immutable Provider-neutral subscription-session policy.

using System;
using Terun;
using Unity.FoxgloveSDK.Schemas.MsgPack;

namespace Unity.FoxgloveSDK.Components
{
    public sealed class TerunSubscriptionSessionPolicy
    {
        internal TerunSubscriptionSessionPolicy(
            ulong sessionGeneration,
            bool subscriptionsEnabled,
            TerunTransportId defaultProvider,
            TerunEncoding webSocketSubscriptionEncoding,
            TerunDeliveryPolicy defaultDeliveryPolicy,
            int transportAdmissionRateLimitHz,
            int defaultSubscribeRateHz,
            int maxPayloadBytes)
        {
            SessionGeneration = sessionGeneration;
            SubscriptionsEnabled = subscriptionsEnabled;
            DefaultProvider = defaultProvider;
            WebSocketEncoding = webSocketSubscriptionEncoding;
            DefaultDeliveryPolicy = defaultDeliveryPolicy;
            TransportAdmissionRateLimitHz =
                transportAdmissionRateLimitHz;
            DefaultSubscribeRateHz = defaultSubscribeRateHz;
            MaxPayloadBytes = maxPayloadBytes;
            MessagePackReadLimits =
                FoxgloveMsgPackReadLimits.ForPayloadBytes(
                    maxPayloadBytes);
        }

        public ulong SessionGeneration { get; }
        public bool SubscriptionsEnabled { get; }
        public TerunTransportId DefaultProvider { get; }
        public TerunEncoding WebSocketEncoding { get; }
        public TerunDeliveryPolicy DefaultDeliveryPolicy { get; }
        public int TransportAdmissionRateLimitHz { get; }
        public int DefaultSubscribeRateHz { get; }
        public int MaxPayloadBytes { get; }
        public FoxgloveMsgPackReadLimits MessagePackReadLimits { get; }

        internal static TerunSubscriptionSessionPolicy Disabled(
            ulong generation)
            => new TerunSubscriptionSessionPolicy(
                generation,
                false,
                FoxgloveWebSocketTransport.TransportId,
                TerunEncoding.Protobuf,
                TerunDeliveryPolicy.ProviderDefault,
                1,
                1,
                64 * 1024);
    }

    internal sealed class TerunSubscriptionSessionState
    {
        internal TerunSubscriptionSessionState(
            ulong initialGeneration = 0)
        {
            Current =
                TerunSubscriptionSessionPolicy.Disabled(
                    initialGeneration);
        }

        internal TerunSubscriptionSessionPolicy Current
        {
            get;
            private set;
        }

        internal TerunSubscriptionSessionPolicy BeginIfNeeded(
            TerunTransportId defaultProvider,
            TerunEncoding webSocketSubscriptionEncoding,
            TerunDeliveryPolicy defaultDeliveryPolicy,
            int transportAdmissionRateLimitHz,
            int defaultSubscribeRateHz,
            int maxPayloadBytes = 64 * 1024)
        {
            if (Current.SubscriptionsEnabled)
                return Current;
            if (Current.SessionGeneration == ulong.MaxValue)
            {
                throw new InvalidOperationException(
                    "Terun subscription session generation is exhausted.");
            }

            Current = new TerunSubscriptionSessionPolicy(
                Current.SessionGeneration + 1UL,
                true,
                defaultProvider,
                TerunEncodingResolver.ValidateProfileDefault(
                    webSocketSubscriptionEncoding),
                defaultDeliveryPolicy,
                Math.Max(1, transportAdmissionRateLimitHz),
                Math.Max(1, defaultSubscribeRateHz),
                Math.Max(1, maxPayloadBytes));
            return Current;
        }

        internal TerunSubscriptionSessionPolicy End()
        {
            if (Current.SubscriptionsEnabled)
            {
                Current =
                    TerunSubscriptionSessionPolicy.Disabled(
                        Current.SessionGeneration);
            }

            return Current;
        }
    }
}
