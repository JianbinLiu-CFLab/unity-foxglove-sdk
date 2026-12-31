// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportContracts.cs (TerunTransportDiagnostic, TerunTransportDirectionStatus, TerunTransportStatusSnapshot).

using System;
using System.Collections.Generic;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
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
}
