// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportRetirementOwner.cs (ITerunDetachedRetirementLease, TerunTransportRetirementInfo, TerunTransportRetirementExitInfo).

using System;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// A detached lease contains only worker-reachable resources. It must not
    /// retain a Manager, provider component, user component, or callback.
    /// </summary>
    public interface ITerunDetachedRetirementLease : IDisposable
    {
    }

    public readonly struct TerunTransportRetirementInfo
    {
        internal TerunTransportRetirementInfo(
            TerunTransportId providerId,
            TerunTransportDirection direction,
            ulong generation,
            string workerIdentity,
            long retainedBytes,
            int retainedResources,
            DateTime retiredAtUtc,
            DateTime observedAtUtc)
        {
            ProviderId = providerId;
            Direction = direction;
            Generation = generation;
            WorkerIdentity = workerIdentity ?? string.Empty;
            RetainedBytes = retainedBytes;
            RetainedResources = retainedResources;
            RetiredAtUtc = retiredAtUtc;
            Age = NonNegativeAge(retiredAtUtc, observedAtUtc);
        }

        public TerunTransportId ProviderId { get; }
        public TerunTransportDirection Direction { get; }
        public ulong Generation { get; }
        public string WorkerIdentity { get; }
        public long RetainedBytes { get; }
        public int RetainedResources { get; }
        public DateTime RetiredAtUtc { get; }
        public TimeSpan Age { get; }

        private static TimeSpan NonNegativeAge(
            DateTime startedAtUtc,
            DateTime endedAtUtc)
            => endedAtUtc <= startedAtUtc
                ? TimeSpan.Zero
                : endedAtUtc - startedAtUtc;
    }

    /// <summary>Bounded final outcome for one detached worker.</summary>
    public readonly struct TerunTransportRetirementExitInfo
    {
        internal TerunTransportRetirementExitInfo(
            TerunTransportId providerId,
            TerunTransportDirection direction,
            ulong generation,
            string workerIdentity,
            long retainedBytes,
            int retainedResources,
            DateTime retiredAtUtc,
            DateTime exitedAtUtc,
            Exception failure)
        {
            ProviderId = providerId;
            Direction = direction;
            Generation = generation;
            WorkerIdentity = workerIdentity ?? string.Empty;
            RetainedBytes = retainedBytes;
            RetainedResources = retainedResources;
            RetiredAtUtc = retiredAtUtc;
            ExitedAtUtc = exitedAtUtc;
            Age = exitedAtUtc <= retiredAtUtc
                ? TimeSpan.Zero
                : exitedAtUtc - retiredAtUtc;
            Succeeded = failure == null;
            DiagnosticCode = Succeeded
                ? "FOXTRANSPORTRETIRE001"
                : "FOXTRANSPORTRETIRE002";
            Failure = failure == null
                ? string.Empty
                : Bound(failure.Message);
        }

        public TerunTransportId ProviderId { get; }
        public TerunTransportDirection Direction { get; }
        public ulong Generation { get; }
        public string WorkerIdentity { get; }
        public long RetainedBytes { get; }
        public int RetainedResources { get; }
        public DateTime RetiredAtUtc { get; }
        public DateTime ExitedAtUtc { get; }
        public TimeSpan Age { get; }
        public bool Succeeded { get; }
        public string DiagnosticCode { get; }
        public string Failure { get; }

        private static string Bound(string value)
        {
            value = string.IsNullOrWhiteSpace(value)
                ? "Detached Provider worker cleanup failed."
                : value.Trim();
            return value.Length <= TerunTransportDiagnostic.MaximumMessageChars
                ? value
                : value.Substring(
                    0,
                    TerunTransportDiagnostic.MaximumMessageChars);
        }
    }
}
