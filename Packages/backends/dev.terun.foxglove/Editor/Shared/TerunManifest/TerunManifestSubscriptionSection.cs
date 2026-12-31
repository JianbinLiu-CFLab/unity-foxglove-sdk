// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunManifest
// Purpose: Extracted from TerunManifestModel.cs (TerunManifestSubscriptionSection, TerunManifestSubscriptionBinding).

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunManifestSubscriptionSection
    {
        public string ManifestHash { get; }
        public IReadOnlyList<TerunManifestSubscriptionBinding>
            Bindings { get; }

        public TerunManifestSubscriptionSection(
            string manifestHash,
            IReadOnlyList<TerunManifestSubscriptionBinding>
                bindings)
        {
            ManifestHash = manifestHash ?? string.Empty;
            Bindings = new List<
                    TerunManifestSubscriptionBinding>(
                    bindings
                    ?? Array.Empty<
                        TerunManifestSubscriptionBinding>())
                .AsReadOnly();
        }
    }

    public sealed class TerunManifestSubscriptionBinding
    {
        public string DeclaringType { get; }
        public string MemberName { get; }
        public string Topic { get; }
        public string Flow { get; }
        public IReadOnlyList<string> PublishTransportIds { get; }
        public string SubscribeTransportId { get; }
        public string Reliability { get; }
        public string Durability { get; }
        public string History { get; }
        public int Depth { get; }
        public bool SupportsWebSocket { get; }
        public bool IsStream { get; }

        public TerunManifestSubscriptionBinding(
            string declaringType,
            string memberName,
            string topic,
            string flow,
            IReadOnlyList<string> publishTransportIds,
            string subscribeTransportId,
            string reliability,
            string durability,
            string history,
            int depth,
            bool supportsWebSocket,
            bool isStream)
        {
            DeclaringType = declaringType ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            Topic = topic ?? string.Empty;
            Flow = flow ?? string.Empty;
            PublishTransportIds = publishTransportIds == null
                ? null
                : Array.AsReadOnly(
                    publishTransportIds
                        .OrderBy(
                            value => value,
                            StringComparer.Ordinal)
                        .ToArray());
            SubscribeTransportId = subscribeTransportId;
            Reliability = reliability ?? "inherit";
            Durability = durability ?? "inherit";
            History = history ?? "inherit";
            Depth = depth;
            SupportsWebSocket = supportsWebSocket;
            IsStream = isStream;
        }
    }
}
