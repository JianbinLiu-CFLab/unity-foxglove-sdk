// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Extracted from Ros2BridgeStatsSnapshot.cs (Ros2BridgePublisherObservationSnapshot, Ros2BridgeSubscriptionObservationSnapshot).

using System;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2Bridge
{
    internal readonly struct Ros2BridgePublisherObservationSnapshot
    {
        internal Ros2BridgePublisherObservationSnapshot(
            int observedContracts,
            int readyContracts,
            int pendingContracts,
            int rejectedContracts,
            bool schedulerTerminal,
            string lastReason)
        {
            ValidateCounts(
                observedContracts,
                readyContracts,
                pendingContracts,
                rejectedContracts);
            ObservedContracts = observedContracts;
            ReadyContracts = readyContracts;
            PendingContracts = pendingContracts;
            RejectedContracts = rejectedContracts;
            SchedulerTerminal = schedulerTerminal;
            LastReason = lastReason ?? string.Empty;
        }

        internal static Ros2BridgePublisherObservationSnapshot Empty { get; } =
            new Ros2BridgePublisherObservationSnapshot(
                0,
                0,
                0,
                0,
                schedulerTerminal: false,
                string.Empty);

        internal int ObservedContracts { get; }
        internal int ReadyContracts { get; }
        internal int PendingContracts { get; }
        internal int RejectedContracts { get; }
        internal bool SchedulerTerminal { get; }
        internal string LastReason { get; }

        private static void ValidateCounts(
            int observed,
            int ready,
            int pending,
            int rejected)
        {
            if (observed < 0)
                throw new ArgumentOutOfRangeException(nameof(observed));
            if (ready < 0 || pending < 0 || rejected < 0
                || (long)ready + pending + rejected > observed)
                throw new ArgumentOutOfRangeException(nameof(ready));
        }
    }

    internal readonly struct Ros2BridgeSubscriptionObservationSnapshot
    {
        internal Ros2BridgeSubscriptionObservationSnapshot(
            int observedContracts,
            int activeContracts,
            int pendingContracts,
            int unavailableContracts,
            int rejectedContracts,
            int faultedContracts,
            string lastReason)
        {
            if (observedContracts < 0)
                throw new ArgumentOutOfRangeException(nameof(observedContracts));
            if (activeContracts < 0
                || pendingContracts < 0
                || unavailableContracts < 0
                || rejectedContracts < 0
                || faultedContracts < 0
                || (long)activeContracts
                + pendingContracts
                + unavailableContracts
                + rejectedContracts
                + faultedContracts
                > observedContracts)
            {
                throw new ArgumentOutOfRangeException(nameof(activeContracts));
            }

            ObservedContracts = observedContracts;
            ActiveContracts = activeContracts;
            PendingContracts = pendingContracts;
            UnavailableContracts = unavailableContracts;
            RejectedContracts = rejectedContracts;
            FaultedContracts = faultedContracts;
            LastReason = lastReason ?? string.Empty;
        }

        internal static Ros2BridgeSubscriptionObservationSnapshot Empty { get; } =
            new Ros2BridgeSubscriptionObservationSnapshot(
                0,
                0,
                0,
                0,
                0,
                0,
                string.Empty);

        internal int ObservedContracts { get; }
        internal int ActiveContracts { get; }
        internal int PendingContracts { get; }
        internal int UnavailableContracts { get; }
        internal int RejectedContracts { get; }
        internal int FaultedContracts { get; }
        internal string LastReason { get; }
    }
}
