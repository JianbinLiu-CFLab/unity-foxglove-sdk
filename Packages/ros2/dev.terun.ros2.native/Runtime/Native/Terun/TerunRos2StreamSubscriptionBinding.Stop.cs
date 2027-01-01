// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Stop, deferred teardown, and node release for TerunRos2StreamSubscriptionBinding.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class TerunRos2StreamSubscriptionBinding<TTransport, TSample>
    {
        public void Stop()
        {
            var beginStop = Interlocked.CompareExchange(ref _stopping, 1, 0) == 0;
            if (beginStop)
                Volatile.Write(ref _admissionOpen, 0);

            var fatal = TryCompleteFailedRegistrationCleanupForStop();
            if (!beginStop)
            {
                var retryFatal = TryCompleteStoppedCleanup();
                if (retryFatal != null)
                    RecordTeardownFailure("stream cleanup retry", retryFatal);
                if (Volatile.Read(ref _cleanupComplete) != CleanupFinished)
                    RecordPendingCleanup();
                fatal ??= retryFatal;
                if (fatal != null)
                    ExceptionDispatchInfo.Capture(fatal).Throw();
                return;
            }

            var registrationPending = false;
            lock (_lifecycleLock)
            {
                Volatile.Write(ref _activeRegistrationAttempt, 0L);
                Volatile.Write(ref _state, (int)TerunRos2SubscriptionBindingState.Stopped);
                if (!_teardownFailureRecorded)
                    _lastRegistration = StoppedResult();
                if (_registrationInFlight)
                {
                    RecordPendingCleanupUnderLock();
                    registrationPending = true;
                }
            }
            if (registrationPending)
            {
                if (fatal != null)
                    ExceptionDispatchInfo.Capture(fatal).Throw();
                return;
            }

            var cleanupFatal = TryCompleteStoppedCleanup();
            if (cleanupFatal != null)
                RecordTeardownFailure("stream cleanup", cleanupFatal);
            if (Volatile.Read(ref _cleanupComplete) != CleanupFinished)
                RecordPendingCleanup();
            fatal ??= cleanupFatal;
            if (fatal != null)
                ExceptionDispatchInfo.Capture(fatal).Throw();
        }

        private Exception TryCompleteFailedRegistrationCleanupForStop()
        {
            try
            {
                CompleteFailedRegistrationCleanup(throwFatal: true);
                return null;
            }
            catch (Exception exception)
            {
                RecordTeardownFailure(
                    "failed-registration stream cleanup retry",
                    exception);
                return exception;
            }
        }

        private void DispatchDeferredCleanup()
        {
            if (Interlocked.CompareExchange(ref _cleanupDispatchPending, 1, 0) != 0)
                return;
            try
            {
                // The callback producer only signals readiness. Generated
                // disposers and node release must run through the Unity host
                // thread dispatcher.
                _dispatchCleanup(() =>
                {
                    Interlocked.Exchange(ref _cleanupDispatchPending, 0);
                    CompleteFailedRegistrationCleanup(throwFatal: false);
                    var cleanupFatal = TryCompleteStoppedCleanup();
                    if (cleanupFatal != null)
                        RecordTeardownFailure("deferred stream cleanup", cleanupFatal);
                });
            }
            catch (Exception exception)
            {
                Interlocked.Exchange(ref _cleanupDispatchPending, 0);
                RecordTeardownFailure("dispatch deferred stream cleanup", exception);
                // Dispatcher failures cannot escape a native callback.
            }
        }

        private Exception TryCompleteStoppedCleanup()
        {
            if (Volatile.Read(ref _stopping) == 0)
                return null;
            lock (_lifecycleLock)
            {
                if (_registrationInFlight)
                    return null;
            }

            if (!TryRetryFailedRegistrationRollback(out var rollbackFailure))
            {
                if (rollbackFailure != null)
                    RecordTeardownFailure("remove failed-registration stream subscription", rollbackFailure);
                RecordPendingCleanup();
                return rollbackFailure;
            }

            if (!TryRemoveStoppedSubscription(out var removalFailure))
            {
                if (removalFailure != null)
                    RecordTeardownFailure("remove stream subscription", removalFailure);
                RecordPendingCleanup();
                return removalFailure;
            }

            if (Volatile.Read(ref _callbacksInFlight) != 0)
                return null;

            if (Interlocked.CompareExchange(
                    ref _cleanupComplete,
                    CleanupInProgress,
                    CleanupNotStarted) != CleanupNotStarted)
                return null;

            Exception fatal = null;
            try
            {
                _clearOwned();
            }
            catch (Exception exception)
            {
                fatal = exception;
            }

            var nodeReleased = false;
            try
            {
                nodeReleased = ReleaseNodeOnce();
            }
            catch (Exception exception)
            {
                fatal ??= exception;
            }
            if (fatal == null && nodeReleased)
            {
                Volatile.Write(ref _cleanupComplete, CleanupFinished);
                MarkStoppedCleanupComplete();
            }
            else
            {
                Volatile.Write(ref _cleanupComplete, CleanupNotStarted);
                RecordPendingCleanup();
            }
            return fatal;
        }

        private bool TryRemoveStoppedSubscription(out Exception failure)
        {
            failure = null;
            ITerunRos2NativeSubscriptionToken token;
            lock (_lifecycleLock)
            {
                token = _token;
                if (token == null
                    || Interlocked.CompareExchange(
                        ref _subscriptionRemovalInFlight,
                        1,
                        0) != 0)
                    return token == null;
            }

            try
            {
                _backend.RemoveSubscription(token);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                lock (_lifecycleLock)
                {
                    if (failure == null && ReferenceEquals(_token, token))
                        _token = null;
                    Volatile.Write(ref _subscriptionRemovalInFlight, 0);
                }
            }
            return failure == null;
        }

        private bool ReleaseNodeOnce()
        {
            if (Volatile.Read(ref _nodeReleased) != 0)
                return true;
            if (Interlocked.CompareExchange(ref _nodeReleaseInFlight, 1, 0) != 0)
                return false;
            try
            {
                var released = _backend.ReleaseNodeOwnership();
                if (released)
                    Volatile.Write(ref _nodeReleased, 1);
                return released;
            }
            finally
            {
                Volatile.Write(ref _nodeReleaseInFlight, 0);
            }
        }

        private void RecordTeardownFailure(string stage, Exception exception)
        {
            var diagnostic = exception.GetType().Name + ": " + stage;
            lock (_lifecycleLock)
            {
                if (_teardownFailureRecorded)
                    return;
                _teardownFailureRecorded = true;
                _lastRegistration = TerunRos2RegistrationResult.Failure(
                    TerunRos2RegistrationError.TeardownFailure,
                    diagnostic);
            }
        }

        private void RecordPendingCleanup()
        {
            lock (_lifecycleLock)
                RecordPendingCleanupUnderLock();
        }

        private void RecordPendingCleanupUnderLock()
        {
            if (_teardownFailureRecorded
                || Volatile.Read(ref _cleanupComplete) == CleanupFinished)
                return;
            _lastRegistration = TerunRos2RegistrationResult.Failure(
                TerunRos2RegistrationError.TeardownFailure,
                "CleanupPending");
        }

        private void MarkStoppedCleanupComplete()
        {
            lock (_lifecycleLock)
            {
                if (!_teardownFailureRecorded)
                    _lastRegistration = StoppedResult();
            }
        }
    }
}
#endif
