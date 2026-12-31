// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportContracts.cs (TerunDeliveryPolicy, TerunTransportPublishRoute, TerunTransportSubscribeRoute, TerunTransportPublishResult, TerunTransportSubscribeResult).

using System;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Portable delivery intent; providers reject unsupported axes.</summary>
    public readonly struct TerunDeliveryPolicy : IEquatable<TerunDeliveryPolicy>
    {
        public TerunDeliveryPolicy(
            TerunDeliveryReliability reliability,
            TerunDeliveryDurability durability,
            TerunDeliveryHistory history,
            int depth)
        {
            if (!Enum.IsDefined(typeof(TerunDeliveryReliability), reliability))
                throw new ArgumentOutOfRangeException(nameof(reliability));
            if (!Enum.IsDefined(typeof(TerunDeliveryDurability), durability))
                throw new ArgumentOutOfRangeException(nameof(durability));
            if (!Enum.IsDefined(typeof(TerunDeliveryHistory), history))
                throw new ArgumentOutOfRangeException(nameof(history));
            if (depth < 0)
                throw new ArgumentOutOfRangeException(nameof(depth));
            if (history != TerunDeliveryHistory.KeepLast && depth != 0)
                throw new ArgumentException(
                    "Depth is valid only with KeepLast history.",
                    nameof(depth));
            if (history == TerunDeliveryHistory.KeepLast && depth == 0)
                throw new ArgumentException(
                    "KeepLast history requires a positive depth.",
                    nameof(depth));

            Reliability = reliability;
            Durability = durability;
            History = history;
            Depth = depth;
        }

        public TerunDeliveryReliability Reliability { get; }
        public TerunDeliveryDurability Durability { get; }
        public TerunDeliveryHistory History { get; }
        public int Depth { get; }

        public static TerunDeliveryPolicy ProviderDefault { get; } =
            new TerunDeliveryPolicy(
                TerunDeliveryReliability.ProviderDefault,
                TerunDeliveryDurability.ProviderDefault,
                TerunDeliveryHistory.ProviderDefault,
                0);

        public bool Equals(TerunDeliveryPolicy other)
            => Reliability == other.Reliability
               && Durability == other.Durability
               && History == other.History
               && Depth == other.Depth;

        public override bool Equals(object obj)
            => obj is TerunDeliveryPolicy other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Reliability;
                hash = (hash * 397) ^ (int)Durability;
                hash = (hash * 397) ^ (int)History;
                return (hash * 397) ^ Depth;
            }
        }
    }

    /// <summary>Immutable provider-neutral route for one outbound payload.</summary>
    public readonly struct TerunTransportPublishRoute
    {
        public TerunTransportPublishRoute(
            string stableMemberId,
            string topic,
            string logicalSchemaName,
            ReadOnlyMemory<byte> payload,
            ulong logTimeNs,
            ulong sequence,
            TerunDeliveryPolicy deliveryPolicy,
            string messageEncoding = "",
            string schemaEncoding = "")
        {
            StableMemberId = Require(stableMemberId, nameof(stableMemberId));
            Topic = Require(topic, nameof(topic));
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            Payload = payload;
            LogTimeNs = logTimeNs;
            Sequence = sequence;
            DeliveryPolicy = deliveryPolicy;
            MessageEncoding = messageEncoding ?? string.Empty;
            SchemaEncoding = schemaEncoding ?? string.Empty;
        }

        public string StableMemberId { get; }
        public string Topic { get; }
        public string LogicalSchemaName { get; }
        public ReadOnlyMemory<byte> Payload { get; }
        public ulong LogTimeNs { get; }
        public ulong Sequence { get; }
        public TerunDeliveryPolicy DeliveryPolicy { get; }
        public string MessageEncoding { get; }
        public string SchemaEncoding { get; }

        private static string Require(string value, string parameter)
            => string.IsNullOrWhiteSpace(value)
                ? throw new ArgumentException("Value cannot be empty.", parameter)
                : value;
    }

    /// <summary>Immutable provider-neutral route for one inbound binding.</summary>
    public readonly struct TerunTransportSubscribeRoute
    {
        public TerunTransportSubscribeRoute(
            string stableMemberId,
            string topic,
            string logicalSchemaName,
            int maxPayloadBytes,
            TerunDeliveryPolicy deliveryPolicy,
            Action<ReadOnlyMemory<byte>, ulong, ulong> onPayload,
            string messageEncoding = "")
        {
            if (string.IsNullOrWhiteSpace(stableMemberId))
                throw new ArgumentException("Stable member ID cannot be empty.", nameof(stableMemberId));
            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));
            if (maxPayloadBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxPayloadBytes));

            StableMemberId = stableMemberId;
            Topic = topic;
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            MaxPayloadBytes = maxPayloadBytes;
            DeliveryPolicy = deliveryPolicy;
            OnPayload = onPayload ?? throw new ArgumentNullException(nameof(onPayload));
            MessageEncoding = messageEncoding ?? string.Empty;
        }

        public string StableMemberId { get; }
        public string Topic { get; }
        public string LogicalSchemaName { get; }
        public int MaxPayloadBytes { get; }
        public TerunDeliveryPolicy DeliveryPolicy { get; }
        public Action<ReadOnlyMemory<byte>, ulong, ulong> OnPayload { get; }
        public string MessageEncoding { get; }
    }

    public readonly struct TerunTransportPublishResult
    {
        private TerunTransportPublishResult(
            TerunTransportRouteResultState state,
            string reason)
        {
            State = state;
            Reason = reason ?? string.Empty;
        }

        public TerunTransportRouteResultState State { get; }
        public string Reason { get; }

        public static TerunTransportPublishResult Accepted()
            => new TerunTransportPublishResult(
                TerunTransportRouteResultState.Accepted,
                string.Empty);

        public static TerunTransportPublishResult Rejected(string reason)
            => CreateFailure(TerunTransportRouteResultState.Rejected, reason);

        public static TerunTransportPublishResult Unavailable(string reason)
            => CreateFailure(TerunTransportRouteResultState.Unavailable, reason);

        public static TerunTransportPublishResult Failed(string reason)
            => CreateFailure(TerunTransportRouteResultState.Failed, reason);

        private static TerunTransportPublishResult CreateFailure(
            TerunTransportRouteResultState state,
            string reason)
            => new TerunTransportPublishResult(
                state,
                string.IsNullOrWhiteSpace(reason) ? "Unspecified transport failure." : reason);
    }

    public readonly struct TerunTransportSubscribeResult
    {
        private TerunTransportSubscribeResult(
            TerunTransportRouteResultState state,
            ITerunTransportSubscriptionLease lease,
            string reason)
        {
            if (state == TerunTransportRouteResultState.Accepted && lease == null)
                throw new ArgumentNullException(nameof(lease));
            if (state != TerunTransportRouteResultState.Accepted && lease != null)
                throw new ArgumentException("Rejected subscription cannot return a lease.", nameof(lease));

            State = state;
            Lease = lease;
            Reason = reason ?? string.Empty;
        }

        public TerunTransportRouteResultState State { get; }
        public ITerunTransportSubscriptionLease Lease { get; }
        public string Reason { get; }

        public static TerunTransportSubscribeResult Accepted(
            ITerunTransportSubscriptionLease lease)
            => new TerunTransportSubscribeResult(
                TerunTransportRouteResultState.Accepted,
                lease,
                string.Empty);

        public static TerunTransportSubscribeResult Rejected(string reason)
            => Failure(TerunTransportRouteResultState.Rejected, reason);

        public static TerunTransportSubscribeResult Unavailable(string reason)
            => Failure(TerunTransportRouteResultState.Unavailable, reason);

        public static TerunTransportSubscribeResult Failed(string reason)
            => Failure(TerunTransportRouteResultState.Failed, reason);

        private static TerunTransportSubscribeResult Failure(
            TerunTransportRouteResultState state,
            string reason)
            => new TerunTransportSubscribeResult(
                state,
                null,
                string.IsNullOrWhiteSpace(reason) ? "Unspecified transport failure." : reason);
    }
}
