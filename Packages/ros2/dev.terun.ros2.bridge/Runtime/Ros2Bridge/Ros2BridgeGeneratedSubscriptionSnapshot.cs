// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: State enum and snapshot struct for generated Bridge subscriptions.

namespace Unity2Foxglove.Ros2Bridge
{
    internal enum Ros2BridgeGeneratedSubscriptionState : byte
    {
        Pending = 1,
        Active = 2,
        Unavailable = 3,
        Rejected = 4,
        Faulted = 5,
        Stopped = 6,
    }

    internal readonly struct Ros2BridgeGeneratedSubscriptionSnapshot
    {
        internal Ros2BridgeGeneratedSubscriptionSnapshot(
            ulong contractId,
            Ros2BridgeGeneratedSubscriptionState state,
            long attempts,
            long acceptedLeases,
            long releasedLeases,
            int activeLeases,
            long receivedFrames,
            long appliedFrames,
            long rejectedAttempts,
            long unavailableAttempts,
            long failedFrames,
            long stateTransitions,
            string lastReason)
        {
            ContractId = contractId;
            State = state;
            Attempts = attempts;
            AcceptedLeases = acceptedLeases;
            ReleasedLeases = releasedLeases;
            ActiveLeases = activeLeases;
            ReceivedFrames = receivedFrames;
            AppliedFrames = appliedFrames;
            RejectedAttempts = rejectedAttempts;
            UnavailableAttempts = unavailableAttempts;
            FailedFrames = failedFrames;
            StateTransitions = stateTransitions;
            LastReason = lastReason ?? string.Empty;
        }

        internal ulong ContractId { get; }
        internal Ros2BridgeGeneratedSubscriptionState State { get; }
        internal long Attempts { get; }
        internal long AcceptedLeases { get; }
        internal long ReleasedLeases { get; }
        internal int ActiveLeases { get; }
        internal long ReceivedFrames { get; }
        internal long AppliedFrames { get; }
        internal long RejectedAttempts { get; }
        internal long UnavailableAttempts { get; }
        internal long FailedFrames { get; }
        internal long StateTransitions { get; }
        internal string LastReason { get; }
    }
}
