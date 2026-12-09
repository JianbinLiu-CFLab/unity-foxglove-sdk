// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/FoxRun
// Purpose: Closed-generic custom ROS2 publisher backend over the shared FoxRun node.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// One output binding lease over the shared FoxRun R2FU node. The resolved
    /// portable QoS is borrowed only for synchronous publisher creation.
    /// </summary>
    internal sealed class Ros2ForUnityFoxRunPublisherBackend : IFoxRunRos2NativePublisherBackend
    {
        private readonly Ros2ForUnityFoxRunNodeOwner _owner;
        private readonly IFoxRunRos2R2fuNodeDriver _driver;
        private readonly Func<bool> _canUseNativeRuntime;
        private readonly IFoxRunRos2NativeQosProfileFactory _qosFactory;
        private int _released;

        internal Ros2ForUnityFoxRunPublisherBackend(
            Ros2ForUnityFoxRunNodeOwner owner,
            IFoxRunRos2R2fuNodeDriver driver,
            Func<bool> canUseNativeRuntime,
            IFoxRunRos2NativeQosProfileFactory qosFactory = null)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
            _canUseNativeRuntime = canUseNativeRuntime
                                   ?? throw new ArgumentNullException(nameof(canUseNativeRuntime));
            _qosFactory = qosFactory;
        }

        public FoxRunRos2NativePublisherRegistration Register<T>(
            FoxRunRos2CustomPublisherContract contract,
            FoxRunResolvedQos qos)
            where T : ROS2.Message, new()
        {
            if (contract == null)
                throw new ArgumentNullException(nameof(contract));
            if (Volatile.Read(ref _released) != 0)
            {
                return FoxRunRos2NativePublisherRegistration.Failure(
                    FoxRunRos2RegistrationError.Stopped,
                    "The FoxRun ROS2 publisher lease is stopped.");
            }

            if (!contract.SupportsNativeOutput)
            {
                return FoxRunRos2NativePublisherRegistration.Failure(
                    FoxRunRos2RegistrationError.RegistrationRejected,
                    "The custom ROS2 publisher contract is incomplete or does not permit native output.");
            }

            object pendingPublisher = null;
            PublisherToken<T> pendingToken = null;
            try
            {
                if (!_canUseNativeRuntime())
                {
                    return FoxRunRos2NativePublisherRegistration.Failure(
                        FoxRunRos2RegistrationError.RuntimeUnavailable,
                        "The shared lifecycle gate denied native publisher creation.");
                }

                var qosResult = _qosFactory == null
                    ? Ros2ForUnityNativeQosMapper.TryCreate(qos, out var qosProfile)
                    : Ros2ForUnityNativeQosMapper.TryCreate(qos, _qosFactory, out qosProfile);
                if (!qosResult.Succeeded)
                {
                    return FoxRunRos2NativePublisherRegistration.Failure(
                        qosResult.Error,
                        qosResult.Diagnostic);
                }

                using (qosProfile)
                {
                    pendingPublisher = _driver.CreatePublisher<T>(
                        contract.Topic,
                        qosProfile.NativeProfile);
                }

                pendingToken = new PublisherToken<T>(_driver, pendingPublisher);
                pendingPublisher = null;
                if (!pendingToken.IsUsable)
                {
                    if (pendingToken.TryRemove())
                    {
                        return FoxRunRos2NativePublisherRegistration.Failure(
                            FoxRunRos2RegistrationError.InvalidPublisherToken,
                            "R2FU returned no usable native publisher token.");
                    }

                    return FoxRunRos2NativePublisherRegistration.Failure(
                        FoxRunRos2RegistrationError.InvalidPublisherToken,
                        "R2FU returned no usable native publisher token.",
                        pendingToken);
                }

                return FoxRunRos2NativePublisherRegistration.Success(pendingToken);
            }
            catch (NotSupportedException exception)
            {
                var retained = !TryRollbackPublisher(pendingToken, pendingPublisher);
                return FoxRunRos2NativePublisherRegistration.Failure(
                    FoxRunRos2RegistrationError.UnsupportedMessageType,
                    Describe(exception),
                    retained ? pendingToken : null);
            }
            catch (Exception exception)
            {
                var retained = !TryRollbackPublisher(pendingToken, pendingPublisher);
                if (!FoxRunRos2NativeExceptionPolicy.IsRecoverable(exception))
                    ExceptionDispatchInfo.Capture(exception).Throw();
                var nativeLoadFailure = FoxRunRos2PublicDiagnostic.ReportNativeLoadFailure(exception);
                var error = nativeLoadFailure != null || FoxRunRos2NativeExceptionPolicy.TryGetNativeRuntimeSurfaceFailure(
                    exception,
                    out _)
                    ? FoxRunRos2RegistrationError.NativeRuntimeSurfaceUnavailable
                    : FoxRunRos2RegistrationError.PublisherBackendFailure;
                return FoxRunRos2NativePublisherRegistration.Failure(
                    error,
                    nativeLoadFailure ?? Describe(exception),
                    retained ? pendingToken : null);
            }
        }

        public bool TryPublish<T>(IFoxRunRos2NativePublisherToken token, T message)
            where T : ROS2.Message, new()
        {
            if (Volatile.Read(ref _released) != 0 || message == null || !_canUseNativeRuntime())
                return false;
            return token is PublisherToken<T> owned && owned.TryPublish(message);
        }

        public void RemovePublisher(IFoxRunRos2NativePublisherToken token)
        {
            if (token is not IPublisherToken owned)
                throw new ArgumentException("Publisher token was not created by this backend.", nameof(token));
            if (!owned.TryRemove())
                throw new InvalidOperationException("R2FU publisher was not found during removal.");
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

        private bool TryRollbackPublisher<T>(
            PublisherToken<T> token,
            object publisher)
            where T : ROS2.Message, new()
        {
            try
            {
                if (token != null)
                    return token.TryRemove();
                if (publisher != null)
                    return _driver.RemovePublisher<T>(publisher);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string Describe(Exception exception)
        {
            var cause = exception;
            for (var depth = 0; depth < 4 && cause.InnerException != null; depth++)
                cause = cause.InnerException;
            return cause.GetType().Name + ": " + cause.Message;
        }

        private interface IPublisherToken : IFoxRunRos2NativePublisherToken
        {
            bool TryRemove();
        }

        private sealed class PublisherToken<T> : IPublisherToken
            where T : ROS2.Message, new()
        {
            private readonly IFoxRunRos2R2fuNodeDriver _driver;
            private readonly object _removeGate = new object();
            private object _publisher;

            internal PublisherToken(IFoxRunRos2R2fuNodeDriver driver, object publisher)
            {
                _driver = driver;
                _publisher = publisher;
            }

            public bool IsUsable
            {
                get
                {
                    var publisher = Volatile.Read(ref _publisher);
                    return publisher != null && _driver.IsPublisherUsable<T>(publisher);
                }
            }

            internal bool TryPublish(T message)
            {
                var publisher = Volatile.Read(ref _publisher);
                return publisher != null
                       && _driver.IsPublisherUsable<T>(publisher)
                       && _driver.Publish(publisher, message);
            }

            public bool TryRemove()
            {
                lock (_removeGate)
                {
                    var publisher = Volatile.Read(ref _publisher);
                    if (publisher == null)
                        return true;
                    if (!_driver.RemovePublisher<T>(publisher))
                        return false;
                    Interlocked.CompareExchange(ref _publisher, null, publisher);
                    return true;
                }
            }
        }
    }
}
#endif
