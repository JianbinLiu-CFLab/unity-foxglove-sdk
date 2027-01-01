// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Direct bounded-stream callback ownership and ordered teardown.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Owns one native stream subscription. Admission happens while the
    /// transport value is still borrowed; accepted values are materialized
    /// once and transferred directly into the stream without a latest slot.
    /// </summary>
    internal sealed partial class TerunRos2StreamSubscriptionBinding<TTransport, TSample>
        : ITerunRos2HostBinding, ITerunRos2DeferredCleanupStatus
        where TTransport : ROS2.Message, new()
    {
        private const int CleanupNotStarted = 0;
        private const int CleanupInProgress = 1;
        private const int CleanupFinished = 2;
        private const long MaximumRecoverableRegistrationAttempts = 4;
        private readonly object _lifecycleLock = new object();
        private readonly Func<long> _activeGeneration;
        private readonly long _maximumCopyBytes;
        private readonly Func<bool> _tryAdmitInput;
        private readonly Func<bool> _cancelAdmissionCredit;
        private readonly Func<TTransport, TerunRos2CopyContext, TSample> _materializeOwned;
        private readonly Action<TSample> _transferOwned;
        private readonly Action _clearOwned;
        private readonly Action<Action> _dispatchCleanup;
        private readonly Func<TTransport, bool> _dropBorrowed;
        private readonly ITerunRos2NativeBackend _backend;
        private readonly TerunResolvedQos _qos;
        private readonly ITerunRos2NativeQosProfileFactory _qosFactory;
        private ITerunRos2NativeSubscriptionToken _token;
        private ITerunRos2NativeSubscriptionToken _failedRegistrationRollbackToken;
        private int _failedRegistrationRollbackInFlight;
        private TerunRos2RegistrationResult _lastRegistration;
        private int _state;
        private int _admissionOpen;
        private int _callbacksInFlight;
        private int _stopping;
        private int _cleanupComplete;
        private int _subscriptionRemovalInFlight;
        private int _cleanupDispatchPending;
        private int _failedRegistrationCleanupPending;
        private int _nodeReleased;
        private int _nodeReleaseInFlight;
        private bool _teardownFailureRecorded;
        private bool _registrationInFlight;
        private ExceptionDispatchInfo _failedRegistrationFatal;
        private long _registrationAttemptSequence;
        private long _activeRegistrationAttempt;
        private long _received;
        private long _copyFailed;
        private long _staleCallbacks;
        private long _sameOriginDrops;

        internal TerunRos2StreamSubscriptionBinding(
            TerunRos2GeneratedContract contract,
            long sessionGeneration,
            Func<long> activeGeneration,
            long maximumCopyBytes,
            Func<bool> tryAdmitInput,
            Func<TTransport, TerunRos2CopyContext, TSample> materializeOwned,
            Action<TSample> transferOwned,
            Action clearOwned,
            Action<Action> dispatchCleanup,
            ITerunRos2NativeBackend backend,
            TerunResolvedQos? qos = null,
            ITerunRos2NativeQosProfileFactory qosFactory = null,
            Func<TTransport, bool> dropBorrowed = null,
            Func<bool> cancelAdmissionCredit = null)
        {
            Contract = contract ?? throw new ArgumentNullException(nameof(contract));
            if (sessionGeneration < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionGeneration));
            if (maximumCopyBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(maximumCopyBytes));
            SessionGeneration = sessionGeneration;
            _activeGeneration = activeGeneration ?? throw new ArgumentNullException(nameof(activeGeneration));
            _maximumCopyBytes = maximumCopyBytes;
            _tryAdmitInput = tryAdmitInput ?? throw new ArgumentNullException(nameof(tryAdmitInput));
            _cancelAdmissionCredit = cancelAdmissionCredit;
            _materializeOwned = materializeOwned ?? throw new ArgumentNullException(nameof(materializeOwned));
            _transferOwned = transferOwned ?? throw new ArgumentNullException(nameof(transferOwned));
            _clearOwned = clearOwned ?? throw new ArgumentNullException(nameof(clearOwned));
            _dispatchCleanup = dispatchCleanup ?? throw new ArgumentNullException(nameof(dispatchCleanup));
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _qos = qos ?? TerunResolvedQos.Default;
            _qosFactory = qosFactory;
            _dropBorrowed = dropBorrowed;
            _state = (int)TerunRos2SubscriptionBindingState.Configured;
            _lastRegistration = TerunRos2RegistrationResult.Failure(
                TerunRos2RegistrationError.RuntimeUnavailable,
                "Native stream subscription has not been registered.");
        }

        public TerunRos2GeneratedContract Contract { get; }
        public string ContractId => Contract.Id;
        public long SessionGeneration { get; }
        public TerunRos2SubscriptionBindingState State
            => (TerunRos2SubscriptionBindingState)Volatile.Read(ref _state);
        public bool CanRetryRegistration
        {
            get
            {
                lock (_lifecycleLock)
                {
                    if (Volatile.Read(ref _stopping) != 0 || _registrationInFlight)
                        return false;
                    if (Volatile.Read(ref _failedRegistrationRollbackToken) != null)
                        return true;
                    return Volatile.Read(ref _failedRegistrationCleanupPending) == 0
                           && State == TerunRos2SubscriptionBindingState.Failed
                           && (_lastRegistration.Error == TerunRos2RegistrationError.BackendFailure
                               || _lastRegistration.Error == TerunRos2RegistrationError.InvalidSubscriptionToken)
                           && _registrationAttemptSequence < MaximumRecoverableRegistrationAttempts;
                }
            }
        }

        public bool TryApplyLatest(long activeSessionGeneration) => false;

        bool ITerunRos2DeferredCleanupStatus.CleanupComplete
            => Volatile.Read(ref _cleanupComplete) == CleanupFinished;

        public void RecordApplyFailure(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));
            Stop();
        }

        public bool TryGetSnapshot(
            long activeSessionGeneration,
            out TerunRos2SubscriptionBindingSnapshot snapshot)
        {
            if (activeSessionGeneration != SessionGeneration)
            {
                snapshot = default;
                return false;
            }
            TerunRos2RegistrationResult registration;
            lock (_lifecycleLock)
                registration = _lastRegistration;
            snapshot = new TerunRos2SubscriptionBindingSnapshot(
                Contract,
                _qos,
                SessionGeneration,
                State,
                registration.Error,
                registration.Diagnostic,
                Interlocked.Read(ref _received),
                0,
                0,
                0,
                0,
                Interlocked.Read(ref _copyFailed),
                Interlocked.Read(ref _staleCallbacks),
                0,
                0,
                Interlocked.Read(ref _sameOriginDrops));
            return true;
        }

        public TerunRos2AcceptanceArmStatus ArmAcceptanceAttempt(
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            snapshot = default;
            return Volatile.Read(ref _stopping) == 0
                ? TerunRos2AcceptanceArmStatus.EndpointUnavailable
                : TerunRos2AcceptanceArmStatus.Stopped;
        }

        public bool TryGetAcceptanceAttempt(out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            snapshot = default;
            return false;
        }

        public bool EndAcceptanceAttempt(long epoch) => false;

        public bool TryCompleteAcceptanceAttempt(
            long epoch,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            snapshot = default;
            return false;
        }

        private void OnBorrowedMessage(long registrationAttempt, TTransport borrowed)
        {
            Interlocked.Increment(ref _callbacksInFlight);
            try
            {
                if (Volatile.Read(ref _admissionOpen) == 0)
                    return;
                if (registrationAttempt == 0
                    || registrationAttempt != Volatile.Read(ref _activeRegistrationAttempt))
                {
                    Interlocked.Increment(ref _staleCallbacks);
                    return;
                }
                if (!IsActiveGeneration())
                {
                    Interlocked.Increment(ref _staleCallbacks);
                    return;
                }
                if (_dropBorrowed != null && _dropBorrowed(borrowed))
                {
                    Interlocked.Increment(ref _sameOriginDrops);
                    return;
                }
                if (!_tryAdmitInput())
                    return;

                TSample owned;
                var context = TerunRos2CopyContext.Rent(_maximumCopyBytes);
                try
                {
                    owned = _materializeOwned(borrowed, context);
                    if (ReferenceEquals(owned, null))
                        throw new InvalidOperationException(
                            "Generated ROS2 stream materializer must not return null.");
                    if (ReferenceEquals(owned, borrowed))
                    {
                        throw new InvalidOperationException(
                            "Generated ROS2 stream materializer must not retain the callback-owned message.");
                    }
                }
                catch (Exception exception) when (
                    TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                {
                    Interlocked.Increment(ref _copyFailed);
                    _cancelAdmissionCredit?.Invoke();
                    return;
                }
                finally
                {
                    context.Return();
                }

                Interlocked.Increment(ref _received);
                try
                {
                    // Invocation itself transfers ownership, including when
                    // the destination reports failure by throwing.
                    _transferOwned(owned);
                }
                catch (Exception exception) when (
                    TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                {
                    // Never dispose here: transfer invocation owns the sample.
                }
                Interlocked.CompareExchange(
                    ref _state,
                    (int)TerunRos2SubscriptionBindingState.Receiving,
                    (int)TerunRos2SubscriptionBindingState.Ready);
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                // No generated or stream failure may unwind into the ROS executor.
            }
            finally
            {
                if (Interlocked.Decrement(ref _callbacksInFlight) == 0
                    && (Volatile.Read(ref _stopping) != 0
                        || Volatile.Read(ref _failedRegistrationCleanupPending) != 0))
                {
                    DispatchDeferredCleanup();
                }
            }
        }

        private bool IsActiveGeneration()
        {
            try
            {
                return _activeGeneration() == SessionGeneration;
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                return false;
            }
        }
    }
}
#endif
