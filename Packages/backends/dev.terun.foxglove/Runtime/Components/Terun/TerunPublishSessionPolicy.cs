// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Immutable Provider-neutral publish-session policy.

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    public sealed class TerunPublishSessionPolicy
    {
        private readonly IReadOnlyList<TerunTransportId>
            _publishTransportIds;

        internal TerunPublishSessionPolicy(
            ulong sessionGeneration,
            bool sessionActive,
            IEnumerable<TerunTransportId> publishTransportIds,
            TerunEncoding webSocketEncoding,
            float defaultPublishRateHz,
            TerunDeliveryPolicy defaultDeliveryPolicy)
        {
            SessionGeneration = sessionGeneration;
            SessionActive = sessionActive;
            _publishTransportIds = Array.AsReadOnly(
                (publishTransportIds
                 ?? Enumerable.Empty<TerunTransportId>())
                .OrderBy(id => id.Value, StringComparer.Ordinal)
                .ToArray());
            WebSocketEncoding = webSocketEncoding;
            DefaultPublishRateHz = defaultPublishRateHz;
            DefaultDeliveryPolicy = defaultDeliveryPolicy;
        }

        public ulong SessionGeneration { get; }
        public bool SessionActive { get; }
        public IReadOnlyList<TerunTransportId>
            PublishTransportIds => _publishTransportIds;
        public TerunEncoding WebSocketEncoding { get; }
        public float DefaultPublishRateHz { get; }
        public TerunDeliveryPolicy DefaultDeliveryPolicy { get; }

        internal static TerunPublishSessionPolicy Disabled(
            ulong generation)
            => new TerunPublishSessionPolicy(
                generation,
                false,
                Array.Empty<TerunTransportId>(),
                TerunEncoding.Protobuf,
                10f,
                TerunDeliveryPolicy.ProviderDefault);
    }

    internal sealed class TerunPublishSessionState
    {
        internal TerunPublishSessionState(
            ulong initialGeneration = 0)
        {
            Current =
                TerunPublishSessionPolicy.Disabled(
                    initialGeneration);
        }

        internal TerunPublishSessionPolicy Current
        {
            get;
            private set;
        }

        internal TerunPublishSessionPolicy BeginIfNeeded(
            IEnumerable<TerunTransportId> publishTransportIds,
            TerunEncoding webSocketEncoding,
            float defaultPublishRateHz,
            TerunDeliveryPolicy defaultDeliveryPolicy)
        {
            if (Current.SessionActive)
                return Current;
            if (Current.SessionGeneration == ulong.MaxValue)
            {
                throw new InvalidOperationException(
                    "Terun publish session generation is exhausted.");
            }

            Current = new TerunPublishSessionPolicy(
                Current.SessionGeneration + 1UL,
                true,
                publishTransportIds,
                TerunEncodingResolver.ValidateProfileDefault(
                    webSocketEncoding),
                NormalizeRate(defaultPublishRateHz),
                defaultDeliveryPolicy);
            return Current;
        }

        internal TerunPublishSessionPolicy End()
        {
            if (Current.SessionActive)
            {
                Current =
                    TerunPublishSessionPolicy.Disabled(
                        Current.SessionGeneration);
            }

            return Current;
        }

        private static float NormalizeRate(float rateHz)
            => float.IsNaN(rateHz)
               || float.IsInfinity(rateHz)
               || rateHz <= 0f
                ? 10f
                : rateHz;
    }
}
