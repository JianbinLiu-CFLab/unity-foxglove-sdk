// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Generated Provider-neutral publish declaration metadata.

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    public readonly struct FoxgloveLogTopicInfo
    {
        public FoxgloveLogTopicInfo(
            string topic,
            float hz)
            : this(
                topic,
                hz,
                TerunPolicy.FixedRate,
                0f,
                TerunFlow.Publish,
                null,
                null,
                0,
                false,
                TerunDeliveryPolicy.ProviderDefault,
                false,
                true)
        {
        }

        public FoxgloveLogTopicInfo(
            string topic,
            float hz,
            TerunPolicy policy,
            float tolerance,
            TerunFlow flow,
            IReadOnlyList<string> publishTransportIds,
            string subscribeTransportId,
            TerunEncoding declaredEncoding,
            bool hasExplicitEncoding,
            TerunDeliveryPolicy deliveryPolicy,
            bool hasExplicitDeliveryPolicy,
            bool hasExplicitHz = true)
        {
            Topic = topic ?? string.Empty;
            Hz = hz;
            Policy = policy;
            Tolerance = tolerance < 0f ? 0f : tolerance;
            Flow = flow;
            PublishTransportIds = publishTransportIds == null
                ? null
                : Array.AsReadOnly(
                    publishTransportIds
                        .OrderBy(
                            value => value,
                            StringComparer.Ordinal)
                        .ToArray());
            SubscribeTransportId = subscribeTransportId;
            DeclaredEncoding = declaredEncoding;
            HasExplicitEncoding = hasExplicitEncoding;
            DeliveryPolicy = deliveryPolicy;
            HasExplicitDeliveryPolicy =
                hasExplicitDeliveryPolicy;
            HasExplicitHz = hasExplicitHz;
        }

        public string Topic { get; }
        public float Hz { get; }
        public TerunPolicy Policy { get; }
        public float Tolerance { get; }
        public TerunFlow Flow { get; }
        public IReadOnlyList<string> PublishTransportIds { get; }
        public string SubscribeTransportId { get; }
        public TerunEncoding DeclaredEncoding { get; }
        public bool HasExplicitEncoding { get; }
        public TerunDeliveryPolicy DeliveryPolicy { get; }
        public bool HasExplicitDeliveryPolicy { get; }
        public bool HasExplicitHz { get; }
    }
}
