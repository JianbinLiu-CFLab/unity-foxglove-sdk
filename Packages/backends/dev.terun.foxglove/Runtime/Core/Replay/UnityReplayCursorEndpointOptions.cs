// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Replay
// Purpose: Extracted from UnityReplayCursorEndpoint.cs (UnityReplayCursorEndpointOptions).

using System;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    public readonly partial struct UnityReplayCursorEndpointOptions
    {
        private static readonly string[] DefaultAllowedCorsOrigins =
        {
            "https://app.foxglove.dev",
            "https://studio.foxglove.dev"
        };

        /// <summary>Default disabled, loopback-only endpoint settings.</summary>
        public static readonly UnityReplayCursorEndpointOptions Default =
            new UnityReplayCursorEndpointOptions(false, "127.0.0.1", 8892, "/v1/replay-cursor", string.Empty, 2048);
    }
}
