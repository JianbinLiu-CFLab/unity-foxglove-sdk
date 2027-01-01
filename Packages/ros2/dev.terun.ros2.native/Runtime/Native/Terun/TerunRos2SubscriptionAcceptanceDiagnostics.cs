// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Extracted from TerunRos2SubscriptionDiagnostics.cs (TerunRos2SubscriptionAcceptanceSnapshot, TerunRos2AcceptanceArmStatus, TerunRos2AcceptanceAttemptSnapshot, TerunRos2SubscriptionAcceptanceDiagnostics).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Immutable, managed-only acceptance view of one generated subscription.
    /// It contains counters only and never exposes a ROS2 message object.
    /// </summary>
    public readonly struct TerunRos2SubscriptionAcceptanceSnapshot
    {
        internal TerunRos2SubscriptionAcceptanceSnapshot(
            string topic,
            TerunRos2SubscriptionBindingSnapshot snapshot)
        {
            Topic = topic ?? string.Empty;
            SessionGeneration = snapshot.SessionGeneration;
            State = snapshot.State;
            Received = snapshot.Received;
            Replaced = snapshot.Replaced;
            Applied = snapshot.Applied;
            Pending = snapshot.Pending;
            RejectedAfterStop = snapshot.RejectedAfterStop;
            CopyFailed = snapshot.CopyFailed;
            StaleCallbacks = snapshot.StaleCallbacks;
            SameOriginDrops = snapshot.SameOriginDrops;
        }

        public string Topic { get; }
        public long SessionGeneration { get; }
        public TerunRos2SubscriptionBindingState State { get; }
        public long Received { get; }
        public long Replaced { get; }
        public long Applied { get; }
        public int Pending { get; }
        public long RejectedAfterStop { get; }
        public long CopyFailed { get; }
        public long StaleCallbacks { get; }
        /// <summary>Inbound envelopes suppressed because they originated from this Unity process.</summary>
        public long SameOriginDrops { get; }

    }

    public enum TerunRos2AcceptanceArmStatus
    {
        Armed = 0,
        EndpointUnavailable = 1,
        AlreadyArmed = 2,
        PendingNotIdle = 3,
        CallbackInFlight = 4,
        ConcurrentCallbackRace = 5,
        Stopped = 6,
    }

    /// <summary>Managed-only counters for one explicitly armed acceptance epoch.</summary>
    public readonly struct TerunRos2AcceptanceAttemptSnapshot
    {
        internal TerunRos2AcceptanceAttemptSnapshot(
            long epoch,
            bool active,
            long received,
            long replaced,
            long applied,
            int pending,
            int callbacksInFlight)
        {
            Epoch = epoch;
            Active = active;
            Received = received;
            Replaced = replaced;
            Applied = applied;
            Pending = pending;
            CallbacksInFlight = callbacksInFlight;
        }

        public long Epoch { get; }
        public bool Active { get; }
        public long Received { get; }
        public long Replaced { get; }
        public long Applied { get; }
        public int Pending { get; }
        public int CallbacksInFlight { get; }

        public bool IsSingleApplyLatestWinsComplete
            => Active
               && Epoch > 0
               && Received > 1
               && Replaced > 0
               && Applied == 1
               && Pending == 0
               && CallbacksInFlight == 0
               && Received == Replaced + Applied;
    }

    /// <summary>
    /// Diagnostic-only, main-thread acceptance surface for generated native
    /// subscriptions. It is bounded to an exact source component and topic and
    /// returns only immutable counters.
    /// </summary>
    public static class TerunRos2SubscriptionAcceptanceDiagnostics
    {
        public static bool TryGet(
            MonoBehaviour source,
            string topic,
            out TerunRos2SubscriptionAcceptanceSnapshot snapshot)
        {
            if (source == null || string.IsNullOrEmpty(topic))
            {
                snapshot = default;
                return false;
            }
            return TerunRos2SubscriptionHub.TryGetAcceptanceSnapshot(source, topic, out snapshot);
        }

        public static TerunRos2AcceptanceArmStatus ArmAttempt(
            MonoBehaviour source,
            string topic,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            if (source == null || string.IsNullOrEmpty(topic))
            {
                snapshot = default;
                return TerunRos2AcceptanceArmStatus.EndpointUnavailable;
            }
            return TerunRos2SubscriptionHub.ArmAcceptanceAttempt(source, topic, out snapshot);
        }

        public static bool TryGetAttempt(
            MonoBehaviour source,
            string topic,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            if (source == null || string.IsNullOrEmpty(topic))
            {
                snapshot = default;
                return false;
            }
            return TerunRos2SubscriptionHub.TryGetAcceptanceAttempt(source, topic, out snapshot);
        }

        public static bool EndAttempt(MonoBehaviour source, string topic, long epoch)
            => source != null
               && !string.IsNullOrEmpty(topic)
               && TerunRos2SubscriptionHub.EndAcceptanceAttempt(source, topic, epoch);

        public static bool TryCompleteAcceptanceAttempt(
            MonoBehaviour source,
            string topic,
            long epoch,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            if (source == null || string.IsNullOrEmpty(topic) || epoch <= 0)
            {
                snapshot = default;
                return false;
            }
            return TerunRos2SubscriptionHub.TryCompleteAcceptanceAttempt(
                source,
                topic,
                epoch,
                out snapshot);
        }
    }
}
#endif
