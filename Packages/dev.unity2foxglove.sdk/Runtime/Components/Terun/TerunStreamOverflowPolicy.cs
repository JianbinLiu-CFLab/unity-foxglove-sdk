// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Closed overflow vocabulary for bounded Terun input streams.

using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Determines which owned sample is discarded when a stream is full.</summary>
    public enum TerunStreamOverflowPolicy
    {
        DropOldest = 1,
        DropNewest = 2
    }
}
