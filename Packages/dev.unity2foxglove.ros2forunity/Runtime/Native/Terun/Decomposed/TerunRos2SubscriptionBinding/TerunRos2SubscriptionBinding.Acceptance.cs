// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Typed native callback ownership, application, and teardown binding.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class TerunRos2SubscriptionBinding<T>
        where T : ROS2.Message, new()
    {
        public TerunRos2AcceptanceArmStatus ArmAcceptanceAttempt(
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            // Arming is a diagnostic main-thread operation, but serialize it
            // with lifecycle changes so a second caller cannot erase the
            // first caller's arming-race sentinel before admission completes.
            lock (_lifecycleLock)
                return ArmAcceptanceAttemptUnderLock(out snapshot);
        }

        private TerunRos2AcceptanceArmStatus ArmAcceptanceAttemptUnderLock(
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            snapshot = default;
            if (Volatile.Read(ref _stopping) != 0)
                return TerunRos2AcceptanceArmStatus.Stopped;
            // Clear the prior arming sentinel before publishing -1. A callback
            // can only increment this counter after the compare-exchange, so
            // no arming-race evidence can be erased after admission begins.
            Interlocked.Exchange(ref _acceptanceArmingPublished, 0);
            var priorAdmission = Volatile.Read(ref _acceptanceAdmission);
            if (priorAdmission != 0 && priorAdmission != AcceptanceCompleted)
                return TerunRos2AcceptanceArmStatus.AlreadyArmed;
            if (Interlocked.CompareExchange(
                    ref _acceptanceAdmission,
                    AcceptanceArming,
                    priorAdmission) != priorAdmission)
                return TerunRos2AcceptanceArmStatus.AlreadyArmed;

            var status = TerunRos2AcceptanceArmStatus.Armed;
            try
            {
                if (_slot.PendingCount != 0)
                    status = TerunRos2AcceptanceArmStatus.PendingNotIdle;
                else if (Volatile.Read(ref _acceptanceCallbacksInFlight) != 0)
                    status = TerunRos2AcceptanceArmStatus.CallbackInFlight;
                if (status != TerunRos2AcceptanceArmStatus.Armed)
                    return status;

                Interlocked.Exchange(ref _acceptanceReceived, 0);
                Interlocked.Exchange(ref _acceptanceReplaced, 0);
                Interlocked.Exchange(ref _acceptanceApplied, 0);
                var epoch = Interlocked.Increment(ref _acceptanceEpochSequence);
                if (epoch <= 0)
                {
                    Interlocked.Exchange(ref _acceptanceEpochSequence, 1);
                    epoch = 1;
                }
                Volatile.Write(ref _acceptanceAdmission, epoch);
                Thread.MemoryBarrier();
                if (Volatile.Read(ref _acceptanceArmingCallbacksInFlight) != 0
                    || Interlocked.Read(ref _acceptanceArmingPublished) != 0)
                {
                    Interlocked.CompareExchange(
                        ref _acceptanceAdmission,
                        priorAdmission,
                        epoch);
                    status = TerunRos2AcceptanceArmStatus.ConcurrentCallbackRace;
                    return status;
                }

                Volatile.Write(ref _acceptanceCompletingEpoch, 0);
                snapshot = AcceptanceSnapshot(epoch);
                return status;
            }
            finally
            {
                if (status != TerunRos2AcceptanceArmStatus.Armed)
                    Interlocked.CompareExchange(
                        ref _acceptanceAdmission,
                        priorAdmission,
                        AcceptanceArming);
            }
        }

        public bool TryGetAcceptanceAttempt(out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            var epoch = Volatile.Read(ref _acceptanceAdmission);
            if (epoch <= 0)
            {
                snapshot = default;
                return false;
            }
            snapshot = AcceptanceSnapshot(epoch);
            return epoch == Volatile.Read(ref _acceptanceAdmission);
        }

        public bool EndAcceptanceAttempt(long epoch)
        {
            if (epoch <= 0)
                return false;
            lock (_lifecycleLock)
            {
                var admission = Volatile.Read(ref _acceptanceAdmission);
                var matchesActive = admission == epoch;
                var matchesClosed = (admission == AcceptanceCompleting
                                     || admission == AcceptanceCompleted)
                                    && Volatile.Read(ref _acceptanceCompletingEpoch) == epoch;
                if (!matchesActive && !matchesClosed)
                    return false;
                Volatile.Write(ref _acceptanceAdmission, 0);
                Volatile.Write(ref _acceptanceCompletingEpoch, 0);
                return true;
            }
        }

        public bool TryCompleteAcceptanceAttempt(
            long epoch,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            snapshot = default;
            if (epoch <= 0)
                return false;
            lock (_lifecycleLock)
            {
                var admission = Volatile.Read(ref _acceptanceAdmission);
                if (admission == epoch)
                {
                    Volatile.Write(ref _acceptanceCompletingEpoch, epoch);
                    if (Interlocked.CompareExchange(
                            ref _acceptanceAdmission,
                            AcceptanceCompleting,
                            epoch) != epoch)
                    {
                        Volatile.Write(ref _acceptanceCompletingEpoch, 0);
                        return false;
                    }
                }
                else if (admission != AcceptanceCompleting
                         || Volatile.Read(ref _acceptanceCompletingEpoch) != epoch)
                {
                    return false;
                }

                // A callback increments this before reading admission. Thus
                // every callback that could have captured the active epoch is
                // visible here, while later entrants see the closed sentinel
                // and return before copying or publishing.
                if (Volatile.Read(ref _acceptanceCallbacksInFlight) != 0)
                    return false;

                snapshot = new TerunRos2AcceptanceAttemptSnapshot(
                    epoch,
                    true,
                    Interlocked.Read(ref _acceptanceReceived),
                    Interlocked.Read(ref _acceptanceReplaced),
                    Interlocked.Read(ref _acceptanceApplied),
                    _slot.PendingCount,
                    0);
                // Keep admission closed after completion. This guarantees no
                // post-close callback can leave a pending value before the
                // caller evaluates and reports the immutable snapshot. A new
                // explicit arm or EndAcceptanceAttempt reopens normal input.
                Volatile.Write(ref _acceptanceAdmission, AcceptanceCompleted);
                return true;
            }
        }

        private TerunRos2AcceptanceAttemptSnapshot AcceptanceSnapshot(long epoch)
            => new TerunRos2AcceptanceAttemptSnapshot(
                epoch,
                epoch > 0 && epoch == Volatile.Read(ref _acceptanceAdmission),
                Interlocked.Read(ref _acceptanceReceived),
                Interlocked.Read(ref _acceptanceReplaced),
                Interlocked.Read(ref _acceptanceApplied),
                _slot.PendingCount,
                Volatile.Read(ref _acceptanceCallbacksInFlight));

        public bool TryGetSnapshot(
            long activeSessionGeneration,
            out TerunRos2SubscriptionBindingSnapshot snapshot)
        {
            if (activeSessionGeneration != SessionGeneration)
            {
                snapshot = default;
                return false;
            }
            var stoppingBefore = Volatile.Read(ref _stopping);
            if (!TryReadActiveGeneration(out var generationBefore)
                || generationBefore != SessionGeneration
                || (stoppingBefore == 0 && Volatile.Read(ref _stopping) != 0))
            {
                snapshot = default;
                return false;
            }

            var received = ReceivedCount;
            var replaced = ReplacedCount;
            var applied = AppliedCount;
            var pending = _slot.PendingCount;
            var rejectedAfterStop = RejectedAfterStopCount;
            var copyFailed = CopyFailedCount;
            var staleCallbacks = StaleCallbackCount;
            var sameOriginDrops = SameOriginDropCount;
            var lastReceiveStopwatchTimestamp = Interlocked.Read(ref _lastReceiveStopwatchTimestamp);
            var lastApplyStopwatchTimestamp = Interlocked.Read(ref _lastApplyStopwatchTimestamp);
            lock (_lifecycleLock)
            {
                var registration = _lastRegistration;
                snapshot = new TerunRos2SubscriptionBindingSnapshot(
                    Contract,
                    _qos,
                    SessionGeneration,
                    State,
                    registration.Error,
                    registration.Diagnostic,
                    received,
                    replaced,
                    applied,
                    pending,
                    rejectedAfterStop,
                    copyFailed,
                    staleCallbacks,
                    lastReceiveStopwatchTimestamp,
                    lastApplyStopwatchTimestamp,
                    sameOriginDrops);
            }
            if (!TryReadActiveGeneration(out var generationAfter)
                || generationAfter != SessionGeneration
                || (stoppingBefore == 0 && Volatile.Read(ref _stopping) != 0))
            {
                snapshot = default;
                return false;
            }
            return true;
        }

        public void RecordApplyFailure(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));
            StopCore(TerunRos2RegistrationResult.Failure(
                TerunRos2RegistrationError.ApplyFailure,
                DescribeException(exception)));
        }

    }
}
#endif
