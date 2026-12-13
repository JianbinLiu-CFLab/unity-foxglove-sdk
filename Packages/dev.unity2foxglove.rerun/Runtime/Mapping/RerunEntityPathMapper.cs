// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Mapping
// Purpose: Maps FoxRun topics to deterministic Rerun entity paths.

using System;
using Unity.RerunSDK.Core;

namespace Unity.FoxgloveSDK.Rerun
{
    public static class RerunEntityPathMapper
    {
        public static string MapTopic(string topic)
        {
            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));
            var normalized = topic.Trim('/');
            if (normalized.Length == 0)
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));
            return new RerunEntityPath("telemetry/" + normalized).Value;
        }
    }
}
