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
        internal const string GroupedMemberNamespace = "__foxrun_grouped";

        public static string MapTopic(string topic)
        {
            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));
            var normalized = topic.Trim('/');
            if (normalized.Length == 0)
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));
            if (string.Equals(normalized, GroupedMemberNamespace, StringComparison.Ordinal)
                || normalized.StartsWith(GroupedMemberNamespace + "/", StringComparison.Ordinal)
                || normalized.IndexOf(
                    "/" + GroupedMemberNamespace + "/",
                    StringComparison.Ordinal) >= 0
                || normalized.EndsWith("/" + GroupedMemberNamespace, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Topic uses the reserved FoxRun grouped-member namespace.",
                    nameof(topic));
            }
            return new RerunEntityPath("telemetry/" + normalized).Value;
        }

        internal static string MapGroupedMember(string topic, string field)
        {
            if (string.IsNullOrWhiteSpace(field))
                throw new ArgumentException("Grouped member field cannot be empty.", nameof(field));
            var normalizedTopic = topic?.Trim('/');
            if (string.IsNullOrWhiteSpace(normalizedTopic))
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));
            var normalizedField = field.Trim('/');
            if (normalizedField.Length == 0 || normalizedField.Contains("/"))
                throw new ArgumentException("Grouped member field must be one path segment.", nameof(field));
            return new RerunEntityPath(
                "telemetry/" + normalizedTopic + "/" + GroupedMemberNamespace + "/" + normalizedField).Value;
        }
    }
}
