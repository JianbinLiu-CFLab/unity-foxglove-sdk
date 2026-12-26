// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Attributes
// Purpose: Direction-aware Terun update policy.

using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Declares when an eligible Terun value crosses its Unity boundary.
    /// The same policy governs both independently scheduled halves of an
    /// explicit <see cref="TerunFlow.PublishAndSubscribe"/> declaration.
    /// </summary>
    public enum TerunPolicy
    {
        /// <summary>Move a fresh value at the eligible fixed cadence.</summary>
        FixedRate = 1,

        /// <summary>Move the first value and later semantic changes.</summary>
        Change = 2,

        // Numeric value 3 is retired permanently. Do not reuse it for a new
        // public policy because serialized declarations may still contain it.

        /// <summary>Move a value only through a generated explicit trigger.</summary>
        Trigger = 4
    }
}
