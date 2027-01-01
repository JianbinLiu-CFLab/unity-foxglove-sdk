// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Registration and failed-registration cleanup for TerunRos2StreamSubscriptionBinding.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class TerunRos2StreamSubscriptionBinding<TTransport, TSample>
    {
        public void WaitForRuntime()
        {
            Interlocked.CompareExchange(
                ref _state,
                (int)TerunRos2SubscriptionBindingState.WaitingForRuntime,
                (int)TerunRos2SubscriptionBindingState.Configured);
        }

        public TerunRos2RegistrationResult TryRegister()
        {
            if (!TryRetryFailedRegistrationRollback(out var rollbackFailure))
            {
                if (rollbackFailure != null
                    && !TerunRos2NativeExceptionPolicy.IsRecoverable(rollbackFailure))
                    ExceptionDispatchInfo.Capture(rollbackFailure).Throw();
                lock (_lifecycleLock)
                    return _lastRegistration;
            }

            long registrationAttempt;
            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _stopping) != 0)
                    return StoppedResult();
                if (_token != null)
                    return _lastRegistration;
                if (_registrationInFlight)
                    return TerunRos2RegistrationResult.Failure(
                        TerunRos2RegistrationError.RegistrationRejected,
                        "Native stream subscription registration is already in progress.");
                _registrationInFlight = true;
                registrationAttempt = ++_registrationAttemptSequence;
                Volatile.Write(ref _activeRegistrationAttempt, registrationAttempt);
                Volatile.Write(ref _admissionOpen, 1);
                Volatile.Write(
                    ref _state,
                    (int)TerunRos2SubscriptionBindingState.WaitingForRuntime);
            }

            long generationBefore;
            try
            {
                generationBefore = _activeGeneration();
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                return CompleteFailedRegistration(
                    TerunRos2RegistrationError.BackendFailure,
                    exception.GetType().Name,
                    null);
            }
            catch (Exception exception)
            {
                RethrowRegistrationFatal(exception, null);
                throw;
            }
            if (generationBefore != SessionGeneration)
            {
                return CompleteFailedRegistration(
                    TerunRos2RegistrationError.StaleGeneration,
                    string.Empty,
                    null);
            }

            TerunRos2NativeBackendRegistration backendResult = default;
            ITerunRos2NativeQosProfile qosProfile = null;
            Exception registrationFailure = null;
            try
            {
                try
                {
                    var qosResult = _qosFactory == null
                        ? Ros2ForUnityNativeQosMapper.TryCreate(_qos, out qosProfile)
                        : Ros2ForUnityNativeQosMapper.TryCreate(_qos, _qosFactory, out qosProfile);
                    if (!qosResult.Succeeded)
                    {
                        return CompleteFailedRegistration(
                            qosResult.Error,
                            qosResult.Diagnostic,
                            null);
                    }

                    backendResult = _backend.Register<TTransport>(
                        Contract,
                        qosProfile,
                        borrowed => OnBorrowedMessage(registrationAttempt, borrowed));
                }
                catch (Exception exception) when (
                    TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                {
                    registrationFailure = exception;
                }
                finally
                {
                    try
                    {
                        qosProfile?.Dispose();
                    }
                    catch (Exception exception) when (
                        TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                    {
                        registrationFailure ??= exception;
                    }
                }
            }
            catch (Exception exception)
            {
                var fatalToken = backendResult.Succeeded ? backendResult.Token : null;
                RethrowRegistrationFatal(exception, fatalToken);
                throw;
            }

            var returnedToken = backendResult.Succeeded ? backendResult.Token : null;
            var tokenUsable = false;
            Exception tokenInspectionFailure = null;
            if (returnedToken != null)
            {
                try
                {
                    tokenUsable = returnedToken.IsUsable;
                }
                catch (Exception exception) when (
                    TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                {
                    tokenInspectionFailure = exception;
                }
                catch (Exception exception)
                {
                    RethrowRegistrationFatal(exception, returnedToken);
                    throw;
                }
            }

            long generationAfter = 0;
            Exception generationAfterFailure = null;
            try
            {
                generationAfter = _activeGeneration();
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                generationAfterFailure = exception;
            }
            catch (Exception exception)
            {
                RethrowRegistrationFatal(exception, returnedToken);
                throw;
            }

            TerunRos2RegistrationResult result;
            ITerunRos2NativeSubscriptionToken rollbackToken = null;
            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _stopping) != 0)
                {
                    result = StoppedResult();
                    rollbackToken = returnedToken;
                }
                else if (generationAfterFailure != null || registrationFailure != null)
                {
                    var failure = generationAfterFailure ?? registrationFailure;
                    var error = generationAfterFailure == null
                        && TerunRos2NativeExceptionPolicy.TryGetNativeRuntimeSurfaceFailure(failure, out _)
                        ? TerunRos2RegistrationError.NativeRuntimeSurfaceUnavailable
                        : TerunRos2RegistrationError.BackendFailure;
                    result = SetRegistrationFailureUnderLock(error, DescribeException(failure));
                    rollbackToken = returnedToken;
                }
                else if (generationAfter != SessionGeneration)
                {
                    result = SetRegistrationFailureUnderLock(
                        TerunRos2RegistrationError.StaleGeneration,
                        string.Empty);
                    rollbackToken = returnedToken;
                }
                else if (!backendResult.Succeeded)
                {
                    result = SetRegistrationFailureUnderLock(
                        backendResult.Error,
                        backendResult.Diagnostic);
                    rollbackToken = backendResult.Token;
                }
                else if (returnedToken == null || !tokenUsable || tokenInspectionFailure != null)
                {
                    result = SetRegistrationFailureUnderLock(
                        tokenInspectionFailure == null
                            ? TerunRos2RegistrationError.InvalidSubscriptionToken
                            : TerunRos2NativeExceptionPolicy.TryGetNativeRuntimeSurfaceFailure(
                                tokenInspectionFailure,
                                out _)
                                ? TerunRos2RegistrationError.NativeRuntimeSurfaceUnavailable
                                : TerunRos2RegistrationError.BackendFailure,
                        tokenInspectionFailure == null ? string.Empty : DescribeException(tokenInspectionFailure));
                    rollbackToken = returnedToken;
                }
                else
                {
                    _registrationInFlight = false;
                    _token = returnedToken;
                    _lastRegistration = TerunRos2RegistrationResult.Success();
                    Volatile.Write(
                        ref _state,
                        (int)TerunRos2SubscriptionBindingState.Ready);
                    return _lastRegistration;
                }

                Volatile.Write(ref _activeRegistrationAttempt, 0L);
                Volatile.Write(ref _admissionOpen, 0);
            }

            CleanupFailedRegistration(rollbackToken);
            return result;
        }

        private TerunRos2RegistrationResult SetRegistrationFailureUnderLock(
            TerunRos2RegistrationError error,
            string diagnostic)
        {
            _lastRegistration = TerunRos2RegistrationResult.Failure(error, diagnostic);
            Volatile.Write(
                ref _state,
                error == TerunRos2RegistrationError.RuntimeUnavailable
                    ? (int)TerunRos2SubscriptionBindingState.WaitingForRuntime
                    : (int)TerunRos2SubscriptionBindingState.Failed);
            return _lastRegistration;
        }

        private TerunRos2RegistrationResult CompleteFailedRegistration(
            TerunRos2RegistrationError error,
            string diagnostic,
            ITerunRos2NativeSubscriptionToken rollbackToken)
        {
            TerunRos2RegistrationResult result;
            lock (_lifecycleLock)
            {
                Volatile.Write(ref _activeRegistrationAttempt, 0L);
                Volatile.Write(ref _admissionOpen, 0);
                result = Volatile.Read(ref _stopping) != 0
                    ? StoppedResult()
                    : SetRegistrationFailureUnderLock(error, diagnostic);
            }
            CleanupFailedRegistration(rollbackToken);
            return result;
        }

        private void CleanupFailedRegistration(
            ITerunRos2NativeSubscriptionToken rollbackToken)
        {
            ExceptionDispatchInfo fatal = null;
            var rollbackRemoved = true;
            if (rollbackToken != null)
            {
                try
                {
                    _backend.RemoveSubscription(rollbackToken);
                }
                catch (Exception exception) when (
                    TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                {
                    rollbackRemoved = false;
                }
                catch (Exception exception)
                {
                    rollbackRemoved = false;
                    fatal = ExceptionDispatchInfo.Capture(exception);
                }
            }

            lock (_lifecycleLock)
            {
                if (!rollbackRemoved)
                    _failedRegistrationRollbackToken = rollbackToken;
                _failedRegistrationFatal = fatal;
                Interlocked.Exchange(ref _failedRegistrationCleanupPending, 1);
            }
            if (Volatile.Read(ref _callbacksInFlight) == 0)
                CompleteFailedRegistrationCleanup(throwFatal: true);
        }

        private void CompleteFailedRegistrationCleanup(bool throwFatal)
        {
            if (Volatile.Read(ref _callbacksInFlight) != 0
                || Interlocked.CompareExchange(
                    ref _failedRegistrationCleanupPending,
                    0,
                    1) != 1)
                return;

            ExceptionDispatchInfo fatal;
            lock (_lifecycleLock)
            {
                fatal = _failedRegistrationFatal;
                _failedRegistrationFatal = null;
            }
            try
            {
                _clearOwned();
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                // Preserve the primary registration result.
            }
            catch (Exception exception)
            {
                fatal ??= ExceptionDispatchInfo.Capture(exception);
            }

            var terminalCleanup = false;
            var terminalCleanupClaimed = false;
            lock (_lifecycleLock)
            {
                _registrationInFlight = false;
                if (fatal != null && Volatile.Read(ref _stopping) == 0)
                {
                    Volatile.Write(ref _stopping, 1);
                    Volatile.Write(ref _state, (int)TerunRos2SubscriptionBindingState.Failed);
                }
                terminalCleanup = Volatile.Read(ref _stopping) != 0
                                  && Volatile.Read(ref _failedRegistrationRollbackToken) == null;
                if (terminalCleanup)
                {
                    terminalCleanupClaimed = Interlocked.CompareExchange(
                        ref _cleanupComplete,
                        CleanupInProgress,
                        CleanupNotStarted) == CleanupNotStarted;
                }
            }

            if (terminalCleanup && terminalCleanupClaimed)
            {
                var nodeReleased = false;
                try
                {
                    nodeReleased = ReleaseNodeOnce();
                }
                catch (Exception exception) when (
                    TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                {
                    // Preserve the primary registration or teardown result.
                }
                catch (Exception exception)
                {
                    fatal ??= ExceptionDispatchInfo.Capture(exception);
                }
                if (fatal == null && nodeReleased)
                    Volatile.Write(ref _cleanupComplete, CleanupFinished);
                else
                    Volatile.Write(ref _cleanupComplete, CleanupNotStarted);
            }
            if (terminalCleanup && terminalCleanupClaimed && fatal == null)
                MarkStoppedCleanupComplete();
            if (fatal != null && !throwFatal)
            {
                RecordTeardownFailure(
                    "deferred failed-registration cleanup",
                    fatal.SourceException);
            }
            if (throwFatal)
                fatal?.Throw();
        }

        private bool TryRetryFailedRegistrationRollback()
            => TryRetryFailedRegistrationRollback(out _);

        private bool TryRetryFailedRegistrationRollback(out Exception failure)
        {
            failure = null;
            ITerunRos2NativeSubscriptionToken token;
            lock (_lifecycleLock)
            {
                token = _failedRegistrationRollbackToken;
                if (token == null)
                    return true;
                if (Interlocked.CompareExchange(
                        ref _failedRegistrationRollbackInFlight,
                        1,
                        0) != 0)
                    return false;
            }

            var removed = false;
            try
            {
                _backend.RemoveSubscription(token);
                removed = true;
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                lock (_lifecycleLock)
                {
                    if (removed && ReferenceEquals(_failedRegistrationRollbackToken, token))
                        _failedRegistrationRollbackToken = null;
                    Volatile.Write(ref _failedRegistrationRollbackInFlight, 0);
                }
            }
            return removed;
        }

        private void RethrowRegistrationFatal(
            Exception exception,
            ITerunRos2NativeSubscriptionToken rollbackToken)
        {
            var primary = ExceptionDispatchInfo.Capture(exception);
            lock (_lifecycleLock)
            {
                Volatile.Write(ref _activeRegistrationAttempt, 0L);
                Volatile.Write(ref _admissionOpen, 0);
                Volatile.Write(ref _stopping, 1);
                _lastRegistration = TerunRos2RegistrationResult.Failure(
                    TerunRos2RegistrationError.BackendFailure,
                    exception.GetType().Name);
                Volatile.Write(ref _state, (int)TerunRos2SubscriptionBindingState.Failed);
            }
            try
            {
                CleanupFailedRegistration(rollbackToken);
            }
            catch
            {
                // Preserve the primary fatal failure after mandatory cleanup.
            }
            primary.Throw();
        }

        private static string DescribeException(Exception exception)
        {
            if (TerunRos2NativeExceptionPolicy.TryGetNativeRuntimeSurfaceFailure(
                exception,
                out var failureKind))
                return failureKind + ": " + exception.Message;
            return exception.GetType().Name + ": " + exception.Message;
        }

        private static TerunRos2RegistrationResult StoppedResult()
            => TerunRos2RegistrationResult.Failure(
                TerunRos2RegistrationError.Stopped,
                string.Empty);
    }
}
#endif
