// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Selects where a publisher takes its publish rate from.

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Selects between the rate set on the RerunManager and the publisher's own rate.
    /// </summary>
    public enum RerunPublishRateSource
    {
        UseManagerDefault,
        OverrideLocal,
    }
}
