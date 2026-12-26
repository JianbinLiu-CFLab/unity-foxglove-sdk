// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Neutral runtime contracts shared by Terun transport providers.

using System;
using System.Collections.Generic;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    [Flags]
    public enum TerunTransportCapabilities
    {
        Publish = 1,
        Subscribe = 2
    }

    public enum TerunTransportLifecycleState
    {
        Unavailable = 0,
        Available = 1,
        Starting = 2,
        Active = 3,
        Stopping = 4,
        Faulted = 5
    }

    public enum TerunTransportDirection
    {
        Publish = 1,
        Subscribe = 2
    }

    /// <summary>
    /// Provider-neutral observed state. This is deliberately separate from
    /// <see cref="TerunTransportLifecycleState"/>, which only gates whether
    /// a new frozen session may be captured.
    /// </summary>
    public enum TerunTransportObservedState : byte
    {
        Stopped = 0,
        Starting = 1,
        Ready = 2,
        Degraded = 3,
        Reconnecting = 4,
        Failed = 5
    }

    /// <summary>One stable, bounded Provider runtime diagnostic.</summary>
    public readonly struct TerunTransportDiagnostic :
        IEquatable<TerunTransportDiagnostic>
    {
        public const int MaximumCodeChars = 64;
        public const int MaximumMessageChars = 512;

        public TerunTransportDiagnostic(string code, string message)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException(
                    "Transport diagnostic code cannot be empty.",
                    nameof(code));
            var normalizedCode = code.Trim();
            if (normalizedCode.Length > MaximumCodeChars)
            {
                throw new ArgumentException(
                    "Transport diagnostic code exceeds the stable bound.",
                    nameof(code));
            }

            Code = normalizedCode;
            Message = BoundMessage(message);
        }

        public string Code { get; }
        public string Message { get; }

        public bool Equals(TerunTransportDiagnostic other)
            => string.Equals(Code, other.Code, StringComparison.Ordinal)
               && string.Equals(
                   Message,
                   other.Message,
                   StringComparison.Ordinal);

        public override bool Equals(object obj)
            => obj is TerunTransportDiagnostic other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((Code == null
                            ? 0
                            : StringComparer.Ordinal.GetHashCode(Code))
                        * 397)
                       ^ (Message == null
                           ? 0
                           : StringComparer.Ordinal.GetHashCode(Message));
            }
        }

        private static string BoundMessage(string message)
        {
            var value = string.IsNullOrWhiteSpace(message)
                ? "Unspecified transport diagnostic."
                : message.Trim();
            return value.Length <= MaximumMessageChars
                ? value
                : value.Substring(0, MaximumMessageChars);
        }
    }

    /// <summary>Observed readiness for one selected Provider direction.</summary>
    public readonly struct TerunTransportDirectionStatus
    {
        public TerunTransportDirectionStatus(
            TerunTransportDirection direction,
            bool selected,
            TerunTransportObservedState state,
            int observedContractCount,
            int readyContractCount,
            int failedContractCount,
            TerunTransportDiagnostic? diagnostic = null)
        {
            ValidateDirection(direction);
            ValidateState(state);
            if (observedContractCount < 0)
                throw new ArgumentOutOfRangeException(nameof(observedContractCount));
            if (readyContractCount < 0
                || readyContractCount > observedContractCount)
                throw new ArgumentOutOfRangeException(nameof(readyContractCount));
            if (failedContractCount < 0
                || failedContractCount > observedContractCount
                || failedContractCount
                > observedContractCount - readyContractCount)
                throw new ArgumentOutOfRangeException(nameof(failedContractCount));
            if (!selected
                && (state != TerunTransportObservedState.Stopped
                    || observedContractCount != 0
                    || readyContractCount != 0
                    || failedContractCount != 0
                    || diagnostic.HasValue))
            {
                throw new ArgumentException(
                    "An unselected transport direction must be an empty Stopped observation.",
                    nameof(selected));
            }

            Direction = direction;
            Selected = selected;
            State = state;
            ObservedContractCount = observedContractCount;
            ReadyContractCount = readyContractCount;
            FailedContractCount = failedContractCount;
            Diagnostic = diagnostic;
        }

        public TerunTransportDirection Direction { get; }
        public bool Selected { get; }
        public TerunTransportObservedState State { get; }
        public int ObservedContractCount { get; }
        public int ReadyContractCount { get; }
        public int FailedContractCount { get; }
        public TerunTransportDiagnostic? Diagnostic { get; }
        public bool IsReady => Selected && State == TerunTransportObservedState.Ready;

        public static TerunTransportDirectionStatus Unselected(
            TerunTransportDirection direction)
            => new TerunTransportDirectionStatus(
                direction,
                selected: false,
                TerunTransportObservedState.Stopped,
                0,
                0,
                0);

        private static void ValidateDirection(TerunTransportDirection direction)
        {
            if (direction != TerunTransportDirection.Publish
                && direction != TerunTransportDirection.Subscribe)
                throw new ArgumentOutOfRangeException(nameof(direction));
        }

        private static void ValidateState(TerunTransportObservedState state)
        {
            if (state < TerunTransportObservedState.Stopped
                || state > TerunTransportObservedState.Failed)
                throw new ArgumentOutOfRangeException(nameof(state));
        }
    }

    /// <summary>
    /// Immutable status captured from one frozen Provider session. Diagnostic
    /// codes are unique and the collection is always bounded.
    /// </summary>
    public readonly struct TerunTransportStatusSnapshot
    {
        public const int MaximumDiagnostics = 8;
        private readonly IReadOnlyList<TerunTransportDiagnostic> _diagnostics;

        public TerunTransportStatusSnapshot(
            TerunTransportId providerId,
            ulong generation,
            TerunTransportDirectionStatus publish,
            TerunTransportDirectionStatus subscribe,
            IEnumerable<TerunTransportDiagnostic> diagnostics = null)
        {
            _ = new TerunTransportId(providerId.Value);
            if (publish.Direction != TerunTransportDirection.Publish)
                throw new ArgumentException(
                    "Publish observation has the wrong direction.",
                    nameof(publish));
            if (subscribe.Direction != TerunTransportDirection.Subscribe)
                throw new ArgumentException(
                    "Subscribe observation has the wrong direction.",
                    nameof(subscribe));

            ProviderId = providerId;
            Generation = generation;
            Publish = publish;
            Subscribe = subscribe;
            State = Combine(publish, subscribe);

            var values = new List<TerunTransportDiagnostic>(
                MaximumDiagnostics);
            var codes = new HashSet<string>(StringComparer.Ordinal);
            AddDiagnostic(values, codes, publish.Diagnostic);
            AddDiagnostic(values, codes, subscribe.Diagnostic);
            if (diagnostics != null)
            {
                foreach (var diagnostic in diagnostics)
                {
                    if (values.Count >= MaximumDiagnostics)
                        break;
                    AddDiagnostic(values, codes, diagnostic);
                }
            }
            _diagnostics = Array.AsReadOnly(values.ToArray());
        }

        public TerunTransportId ProviderId { get; }
        public ulong Generation { get; }
        public TerunTransportObservedState State { get; }
        public TerunTransportDirectionStatus Publish { get; }
        public TerunTransportDirectionStatus Subscribe { get; }
        public IReadOnlyList<TerunTransportDiagnostic> Diagnostics =>
            _diagnostics ?? Array.Empty<TerunTransportDiagnostic>();

        private static void AddDiagnostic(
            ICollection<TerunTransportDiagnostic> values,
            ISet<string> codes,
            TerunTransportDiagnostic? candidate)
        {
            if (!candidate.HasValue)
                return;
            AddDiagnostic(values, codes, candidate.Value);
        }

        private static void AddDiagnostic(
            ICollection<TerunTransportDiagnostic> values,
            ISet<string> codes,
            TerunTransportDiagnostic candidate)
        {
            if (values.Count >= MaximumDiagnostics
                || string.IsNullOrEmpty(candidate.Code)
                || !codes.Add(candidate.Code))
                return;
            values.Add(candidate);
        }

        private static TerunTransportObservedState Combine(
            TerunTransportDirectionStatus publish,
            TerunTransportDirectionStatus subscribe)
        {
            var selected = 0;
            var ready = 0;
            var hasDegraded = false;
            var hasReconnecting = false;
            var hasStarting = false;
            var hasFailed = false;
            Observe(publish);
            Observe(subscribe);

            if (selected == 0)
                return TerunTransportObservedState.Stopped;
            if (ready == selected)
                return TerunTransportObservedState.Ready;
            if (hasDegraded || ready != 0)
                return TerunTransportObservedState.Degraded;
            if (hasFailed)
                return TerunTransportObservedState.Failed;
            if (hasReconnecting)
                return TerunTransportObservedState.Reconnecting;
            if (hasStarting)
                return TerunTransportObservedState.Starting;
            return TerunTransportObservedState.Stopped;

            void Observe(TerunTransportDirectionStatus direction)
            {
                if (!direction.Selected)
                    return;
                selected++;
                switch (direction.State)
                {
                    case TerunTransportObservedState.Ready:
                        ready++;
                        break;
                    case TerunTransportObservedState.Degraded:
                        hasDegraded = true;
                        break;
                    case TerunTransportObservedState.Reconnecting:
                        hasReconnecting = true;
                        break;
                    case TerunTransportObservedState.Starting:
                        hasStarting = true;
                        break;
                    case TerunTransportObservedState.Failed:
                        hasFailed = true;
                        break;
                }
            }
        }
    }

    public enum TerunTransportRouteResultState
    {
        Accepted = 1,
        Rejected = 2,
        Unavailable = 3,
        Failed = 4
    }

    public enum TerunDeliveryReliability
    {
        ProviderDefault = 0,
        Reliable = 1,
        BestEffort = 2,
        SystemDefault = 3
    }

    public enum TerunDeliveryDurability
    {
        ProviderDefault = 0,
        Volatile = 1,
        TransientLocal = 2,
        SystemDefault = 3
    }

    public enum TerunDeliveryHistory
    {
        ProviderDefault = 0,
        KeepLast = 1,
        KeepAll = 2,
        SystemDefault = 3
    }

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

    public interface ITerunTransportSubscriptionLease : IDisposable
    {
        TerunTransportId Id { get; }
        ulong Generation { get; }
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

    /// <summary>A frozen provider implementation used only by one Manager session.</summary>
    public interface ITerunTransportSession : IDisposable
    {
        TerunTransportId Id { get; }
        TerunTransportCapabilities Capabilities { get; }
        ulong Generation { get; }
        TerunTransportPublishResult Publish(in TerunTransportPublishRoute route);
        TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route);
    }

    /// <summary>
    /// Optional observed-state surface for a frozen session. The Manager
    /// supplies the exact directions selected for that session.
    /// </summary>
    public interface ITerunTransportStatusSource
    {
        TerunTransportStatusSnapshot CaptureStatus(
            TerunTransportCapabilities selectedDirections);
    }

    /// <summary>Freeze configuration without opening outputs during registry acquisition.</summary>
    public interface ITerunDeferredSessionProvider : ITerunTransportProvider
    {
        bool TryFreezeSession(
            ulong generation,
            out ITerunTransportSession session,
            out string reason);
    }

    /// <summary>Start after acquisition. Report output failures through session status.</summary>
    public interface ITerunDeferredTransportSession : ITerunTransportSession
    {
        void StartOutput();
    }

    /// <summary>Manager-local registration endpoint implemented by provider companions.</summary>
    public interface ITerunTransportProvider
    {
        TerunTransportId Id { get; }
        TerunTransportCapabilities Capabilities { get; }
        TerunTransportLifecycleState LifecycleState { get; }

        bool TryCaptureSession(
            ulong generation,
            out ITerunTransportSession session,
            out string reason);
    }
}
