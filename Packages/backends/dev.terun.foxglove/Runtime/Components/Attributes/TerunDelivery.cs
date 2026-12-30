// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Attributes
// Purpose: The delivery options of a Terun declaration.

namespace Terun
{
    /// <summary>How a transport delivers messages.</summary>
    public enum TerunDeliveryReliability
    {
        ProviderDefault = 0,
        Reliable = 1,
        BestEffort = 2,
        SystemDefault = 3
    }

    /// <summary>Whether a late subscriber gets earlier messages.</summary>
    public enum TerunDeliveryDurability
    {
        ProviderDefault = 0,
        Volatile = 1,
        TransientLocal = 2,
        SystemDefault = 3
    }

    /// <summary>How many messages a transport keeps.</summary>
    public enum TerunDeliveryHistory
    {
        ProviderDefault = 0,
        KeepLast = 1,
        KeepAll = 2,
        SystemDefault = 3
    }
}
