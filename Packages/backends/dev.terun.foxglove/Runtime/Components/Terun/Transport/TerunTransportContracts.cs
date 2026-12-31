// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Neutral runtime contracts shared by Terun transport providers.

using System;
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

    public enum TerunTransportRouteResultState
    {
        Accepted = 1,
        Rejected = 2,
        Unavailable = 3,
        Failed = 4
    }

    public interface ITerunTransportSubscriptionLease : IDisposable
    {
        TerunTransportId Id { get; }
        ulong Generation { get; }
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
