// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Registries
// Purpose: Extracted from SubscriptionRegistry.cs (SubscriptionRegistryChange).

using System;

namespace Unity.FoxgloveSDK.Core
{
    public readonly struct SubscriptionRegistryChange
    {

        public SubscriptionRegistryChange(
            uint subscriptionId,
            uint channelId,
            bool hadPrevious,
            uint previousChannelId)
        {
            SubscriptionId = subscriptionId;
            ChannelId = channelId;
            HadPrevious = hadPrevious;
            PreviousChannelId = previousChannelId;
        }

        public uint SubscriptionId { get; }

        public uint ChannelId { get; }

        public bool HadPrevious { get; }

        public uint PreviousChannelId { get; }
    }
}
