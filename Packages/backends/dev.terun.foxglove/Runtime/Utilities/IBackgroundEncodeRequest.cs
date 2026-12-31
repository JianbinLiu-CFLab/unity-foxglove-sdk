// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Utilities
// Purpose: Extracted from BackgroundEncodePipeline.cs (IBackgroundEncodeRequest).

using System;

namespace Unity.FoxgloveSDK.Util
{
    /// <summary>Request contract for generation-guarded background encode pipelines.</summary>
    internal interface IBackgroundEncodeRequest
    {
        int Generation { get; set; }
    }
}
