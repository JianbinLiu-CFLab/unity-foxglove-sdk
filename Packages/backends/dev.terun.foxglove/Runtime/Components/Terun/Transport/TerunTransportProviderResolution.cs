// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportProviderRegistry.cs (TerunTransportRegistrationResult, TerunTransportProviderResolutionState, TerunTransportProviderResolution, TerunTransportSessionCaptureFailure, TerunTransportSessionCaptureError).

using System;

namespace Unity.FoxgloveSDK.Components
{
    public enum TerunTransportRegistrationResult
    {
        Added = 1,
        AlreadyRegistered = 2,
        Conflict = 3
    }

    public enum TerunTransportProviderResolutionState
    {
        Absent = 1,
        Sole = 2,
        Conflicted = 3,
        CapabilityMismatch = 4,
        Unavailable = 5
    }

    public readonly struct TerunTransportProviderResolution
    {
        internal TerunTransportProviderResolution(
            TerunTransportProviderResolutionState state,
            ITerunTransportProvider provider)
        {
            State = state;
            Provider = provider;
        }

        public TerunTransportProviderResolutionState State { get; }
        public ITerunTransportProvider Provider { get; }
    }

    public enum TerunTransportSessionCaptureFailure
    {
        None = 0,
        Missing = 1,
        Conflict = 2,
        CapabilityMismatch = 3,
        Unavailable = 4,
        ProviderRejected = 5,
        ProviderFailed = 6
    }

    public readonly struct TerunTransportSessionCaptureError
    {
        internal TerunTransportSessionCaptureError(
            TerunTransportSessionCaptureFailure code,
            TerunTransportId transportId,
            string reason)
        {
            Code = code;
            TransportId = transportId;
            Reason = reason ?? string.Empty;
        }

        public TerunTransportSessionCaptureFailure Code { get; }
        public TerunTransportId TransportId { get; }
        public string Reason { get; }
    }
}
