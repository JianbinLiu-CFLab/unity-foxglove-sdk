// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Extracted from TerunRos2SubscriptionHub.cs (ITerunRos2HostBinding, ITerunRos2TimedHostBinding, TerunRos2SubscriptionAdmission).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.Profiling;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal interface ITerunRos2HostBinding
    {
        TerunRos2GeneratedContract Contract { get; }
        string ContractId { get; }
        long SessionGeneration { get; }
        TerunRos2SubscriptionBindingState State { get; }
        bool CanRetryRegistration { get; }
        TerunRos2RegistrationResult TryRegister();
        bool TryApplyLatest(long activeSessionGeneration);
        void RecordApplyFailure(Exception exception);
        bool TryGetSnapshot(long activeSessionGeneration, out TerunRos2SubscriptionBindingSnapshot snapshot);
        TerunRos2AcceptanceArmStatus ArmAcceptanceAttempt(
            out TerunRos2AcceptanceAttemptSnapshot snapshot);
        bool TryGetAcceptanceAttempt(out TerunRos2AcceptanceAttemptSnapshot snapshot);
        bool EndAcceptanceAttempt(long epoch);
        bool TryCompleteAcceptanceAttempt(
            long epoch,
            out TerunRos2AcceptanceAttemptSnapshot snapshot);
        void Stop();
    }

    internal interface ITerunRos2TimedHostBinding
    {
        bool TryApplyLatest(long activeSessionGeneration, double nowSeconds);
    }

    internal static class TerunRos2SubscriptionAdmission
    {
        internal static int RetainDeterministicPrefix<T>(
            List<T> candidates,
            int maximum,
            Comparison<T> comparison)
        {
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));
            if (maximum < 0)
                throw new ArgumentOutOfRangeException(nameof(maximum));
            if (comparison == null)
                throw new ArgumentNullException(nameof(comparison));

            candidates.Sort(comparison);
            var overflow = Math.Max(0, candidates.Count - maximum);
            if (overflow > 0)
                candidates.RemoveRange(maximum, overflow);
            return overflow;
        }
    }
}
#endif
