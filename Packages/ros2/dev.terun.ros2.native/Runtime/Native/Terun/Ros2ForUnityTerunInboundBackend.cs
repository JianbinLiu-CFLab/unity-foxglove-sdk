// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Production R2FU subscription backend and shared node ownership.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Threading;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>One binding lease over the host's shared R2FU node.</summary>
    internal sealed class Ros2ForUnityTerunInboundBackend : ITerunRos2NativeBackend
    {
        private readonly Ros2ForUnityTerunNodeOwner _owner;
        private readonly ITerunRos2R2fuNodeDriver _driver;
        private readonly Func<bool> _canUseNativeRuntime;
        private int _released;

        internal Ros2ForUnityTerunInboundBackend(
            Ros2ForUnityTerunNodeOwner owner,
            ITerunRos2R2fuNodeDriver driver,
            Func<bool> canUseNativeRuntime)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
            _canUseNativeRuntime = canUseNativeRuntime
                                   ?? throw new ArgumentNullException(nameof(canUseNativeRuntime));
        }

        public TerunRos2NativeBackendRegistration Register<T>(
            TerunRos2GeneratedContract contract,
            ITerunRos2NativeQosProfile qosProfile,
            Action<T> callback)
            where T : ROS2.Message, new()
        {
            if (contract == null)
                throw new ArgumentNullException(nameof(contract));
            if (qosProfile == null)
                throw new ArgumentNullException(nameof(qosProfile));
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));
            if (Volatile.Read(ref _released) != 0)
            {
                return TerunRos2NativeBackendRegistration.Failure(
                    TerunRos2RegistrationError.Stopped,
                    "The Terun ROS2 node lease is stopped.");
            }

            SubscriptionToken token = null;
            try
            {
                if (!_canUseNativeRuntime())
                {
                    return TerunRos2NativeBackendRegistration.Failure(
                        TerunRos2RegistrationError.RuntimeUnavailable,
                        "The shared lifecycle gate denied native subscription creation.");
                }

                // The profile is borrowed for this synchronous call. R2FU copies
                // its policies before CreateSubscription returns.
                var subscription = _driver.CreateSubscription(
                    contract.Topic,
                    callback,
                    qosProfile.NativeProfile);
                token = new SubscriptionToken(_driver, subscription);
                if (!token.IsUsable)
                {
                    var retained = !TryRollbackAfterRegistrationFailure(token);
                    return TerunRos2NativeBackendRegistration.Failure(
                        TerunRos2RegistrationError.InvalidSubscriptionToken,
                        "R2FU returned no usable native subscription token.",
                        retained ? token : null);
                }

                return TerunRos2NativeBackendRegistration.Success(token);
            }
            catch (NotSupportedException exception)
            {
                var retained = !TryRollbackAfterRegistrationFailure(token);
                return TerunRos2NativeBackendRegistration.Failure(
                    TerunRos2RegistrationError.UnsupportedMessageType,
                    Describe(exception),
                    retained ? token : null);
            }
            catch (Exception exception)
            {
                var retained = !TryRollbackAfterRegistrationFailure(token);
                if (!TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                    throw;
                var nativeLoadFailure = TerunRos2PublicDiagnostic.ReportNativeLoadFailure(exception);
                var error = nativeLoadFailure != null || TerunRos2NativeExceptionPolicy.TryGetNativeRuntimeSurfaceFailure(
                    exception,
                    out _)
                    ? TerunRos2RegistrationError.NativeRuntimeSurfaceUnavailable
                    : TerunRos2RegistrationError.BackendFailure;
                return TerunRos2NativeBackendRegistration.Failure(
                    error,
                    nativeLoadFailure ?? Describe(exception),
                    retained ? token : null);
            }
        }

        private static bool TryRollbackAfterRegistrationFailure(SubscriptionToken token)
        {
            if (token == null)
                return true;
            try
            {
                return token.TryRemove();
            }
            catch (Exception cleanupException) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(cleanupException))
            {
                return false;
            }
        }

        public void RemoveSubscription(ITerunRos2NativeSubscriptionToken token)
        {
            if (token is not SubscriptionToken owned)
                throw new ArgumentException("Subscription token was not created by this backend.", nameof(token));
            if (!owned.TryRemove())
                throw new InvalidOperationException("R2FU subscription was not found during removal.");
        }

        public bool ReleaseNodeOwnership()
        {
            if (Volatile.Read(ref _released) != 0)
                return true;
            if (_owner.ReleaseBindingOwnership())
            {
                Interlocked.Exchange(ref _released, 1);
                return true;
            }
            return false;
        }

        private static string Describe(Exception exception)
            => exception.GetType().Name + ": " + exception.Message;

        private sealed class SubscriptionToken : ITerunRos2NativeSubscriptionToken
        {
            private readonly ITerunRos2R2fuNodeDriver _driver;
            private readonly object _removeGate = new object();
            private object _subscription;

            internal SubscriptionToken(ITerunRos2R2fuNodeDriver driver, object subscription)
            {
                _driver = driver;
                _subscription = subscription;
            }

            public bool IsUsable
            {
                get
                {
                    var subscription = Volatile.Read(ref _subscription);
                    return subscription != null && _driver.IsSubscriptionUsable(subscription);
                }
            }

            internal bool TryRemove()
            {
                lock (_removeGate)
                {
                    var subscription = Volatile.Read(ref _subscription);
                    if (subscription == null)
                        return true;
                    if (!_driver.RemoveSubscription(subscription))
                        return false;
                    Interlocked.CompareExchange(ref _subscription, null, subscription);
                    return true;
                }
            }
        }
    }
}
#endif
