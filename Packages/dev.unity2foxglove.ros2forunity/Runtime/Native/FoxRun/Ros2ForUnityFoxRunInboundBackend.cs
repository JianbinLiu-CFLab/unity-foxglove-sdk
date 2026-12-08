// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/FoxRun
// Purpose: Production R2FU subscription backend and shared node ownership.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Threading;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Narrow R2FU node seam. It keeps tests off the live ROS graph while the
    /// production adapter still creates a closed generic endpoint.
    /// </summary>
    internal interface IFoxRunRos2R2fuNodeDriver
    {
        object CreateSubscription<T>(
            string topic,
            Action<T> callback,
            ROS2.QualityOfServiceProfile qos)
            where T : ROS2.Message, new();

        bool IsSubscriptionUsable(object subscription);

        bool RemoveSubscription(object subscription);

        object CreatePublisher<T>(
            string topic,
            ROS2.QualityOfServiceProfile qos)
            where T : ROS2.Message, new();

        bool IsPublisherUsable<T>(object publisher)
            where T : ROS2.Message, new();

        bool Publish<T>(object publisher, T message)
            where T : ROS2.Message, new();

        bool RemovePublisher<T>(object publisher)
            where T : ROS2.Message, new();

        bool ReleaseNode();
    }

    /// <summary>
    /// Owns the single deterministic FoxRun node. The host and every binding
    /// hold independent leases; the last release removes the node exactly once.
    /// </summary>
    internal sealed class Ros2ForUnityFoxRunNodeOwner
    {
        private readonly object _sync = new object();
        private readonly IFoxRunRos2R2fuNodeDriver _driver;
        private readonly Func<bool> _canUseNativeRuntime;
        private readonly IFoxRunRos2NativeQosProfileFactory _publisherQosFactory;
        private readonly int _ownerThreadId;
        private readonly SynchronizationContext _ownerContext;
        private const int AutomaticNodeReleaseRetryLimit = 1;
        private int _bindingLeases;
        private bool _hostOwnershipReleased;
        private bool _nodeReleased;
        private bool _nodeReleaseInProgress;
        private int _automaticNodeReleaseRetries;
        private int _nodeReleaseDispatchPosted;

        internal Ros2ForUnityFoxRunNodeOwner(IFoxRunRos2R2fuNodeDriver driver)
            : this(driver, () => true)
        {
        }

        internal Ros2ForUnityFoxRunNodeOwner(
            IFoxRunRos2R2fuNodeDriver driver,
            Func<bool> canUseNativeRuntime,
            IFoxRunRos2NativeQosProfileFactory publisherQosFactory = null,
            int ownerThreadId = 0,
            SynchronizationContext ownerContext = null)
        {
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
            _canUseNativeRuntime = canUseNativeRuntime
                                   ?? throw new ArgumentNullException(nameof(canUseNativeRuntime));
            _publisherQosFactory = publisherQosFactory;
            _ownerThreadId = ownerThreadId > 0
                ? ownerThreadId
                : Thread.CurrentThread.ManagedThreadId;
            _ownerContext = ownerContext;
        }

        internal IFoxRunRos2NativeBackend AcquireBackend()
        {
            lock (_sync)
            {
                if (_hostOwnershipReleased || _nodeReleased)
                    throw new ObjectDisposedException(nameof(Ros2ForUnityFoxRunNodeOwner));
                checked { _bindingLeases++; }
            }

            try
            {
                return new Ros2ForUnityFoxRunInboundBackend(
                    this,
                    _driver,
                    _canUseNativeRuntime);
            }
            catch
            {
                ReleaseBindingOwnership();
                throw;
            }
        }

        internal IFoxRunRos2NativePublisherBackend AcquirePublisherBackend()
        {
            lock (_sync)
            {
                if (_hostOwnershipReleased || _nodeReleased)
                    throw new ObjectDisposedException(nameof(Ros2ForUnityFoxRunNodeOwner));
                checked { _bindingLeases++; }
            }

            try
            {
                return new Ros2ForUnityFoxRunPublisherBackend(
                    this,
                    _driver,
                    _canUseNativeRuntime,
                    _publisherQosFactory);
            }
            catch
            {
                ReleaseBindingOwnership();
                throw;
            }
        }

        internal bool ReleaseHostOwnership()
        {
            lock (_sync)
            {
                _hostOwnershipReleased = true;
            }
            return TryReleaseNode(allowQueuedRequest: false, automaticRetry: false);
        }

        internal bool ReleaseBindingOwnership()
        {
            lock (_sync)
            {
                if (_bindingLeases > 0)
                    _bindingLeases--;
            }
            var released = TryReleaseNode(allowQueuedRequest: true, automaticRetry: false);
            // A queued owner-context request is a successful handoff; a
            // direct failure remains retryable by the binding.
            return released;
        }

        private bool TryReleaseNode(bool allowQueuedRequest, bool automaticRetry)
        {
            lock (_sync)
            {
                if (!_hostOwnershipReleased || _bindingLeases != 0 || _nodeReleased)
                    return true;
                if (_nodeReleaseInProgress)
                    return false;
                if (_nodeReleaseDispatchPosted != 0)
                {
                    if (Thread.CurrentThread.ManagedThreadId != _ownerThreadId)
                        return false;
                    Interlocked.Exchange(ref _nodeReleaseDispatchPosted, 0);
                }
                if (!automaticRetry)
                    _automaticNodeReleaseRetries = 0;
                _nodeReleaseInProgress = true;
            }

            if (Thread.CurrentThread.ManagedThreadId != _ownerThreadId)
            {
                lock (_sync)
                    _nodeReleaseInProgress = false;
                return PostNodeReleaseToOwnerThread(allowQueuedRequest, automaticRetry);
            }

            bool released;
            try
            {
                released = _driver.ReleaseNode();
            }
            catch
            {
                lock (_sync)
                {
                    _nodeReleaseInProgress = false;
                }
                ScheduleAutomaticNodeReleaseRetry();
                return false;
            }

            lock (_sync)
            {
                _nodeReleaseInProgress = false;
                if (released)
                {
                    _nodeReleased = true;
                    _automaticNodeReleaseRetries = 0;
                }
            }
            if (!released)
                ScheduleAutomaticNodeReleaseRetry();
            return released;
        }

        private void ScheduleAutomaticNodeReleaseRetry()
        {
            lock (_sync)
            {
                if (_automaticNodeReleaseRetries >= AutomaticNodeReleaseRetryLimit)
                    return;
                _automaticNodeReleaseRetries++;
            }
            PostNodeReleaseToOwnerThread(allowQueuedRequest: false, automaticRetry: true);
        }

        private bool PostNodeReleaseToOwnerThread(bool allowQueuedRequest, bool automaticRetry)
        {
            if (Interlocked.CompareExchange(ref _nodeReleaseDispatchPosted, 1, 0) != 0)
                return false;

            if (_ownerContext == null)
            {
                // A contextless owner cannot receive a callback. Keep an
                // explicit owner-thread pump marker instead of silently
                // dropping the release request. The Unity hosts invoke the
                // pump from their owner-thread update; embedders without a
                // host can call RetryPendingNodeReleaseOnCurrentThread().
                return allowQueuedRequest;
            }

            try
            {
                _ownerContext.Post(
                    _ =>
                    {
                        Interlocked.Exchange(ref _nodeReleaseDispatchPosted, 0);
                        TryReleaseNode(allowQueuedRequest: false, automaticRetry: automaticRetry);
                    },
                    null);
            }
            catch
            {
                Interlocked.Exchange(ref _nodeReleaseDispatchPosted, 0);
                return false;
            }
            return allowQueuedRequest;
        }

        internal bool RetryPendingNodeReleaseOnCurrentThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != _ownerThreadId)
                return false;

            if (Interlocked.Exchange(ref _nodeReleaseDispatchPosted, 0) == 0)
                return true;

            return TryReleaseNode(allowQueuedRequest: false, automaticRetry: true);
        }
    }

    /// <summary>One binding lease over the host's shared R2FU node.</summary>
    internal sealed class Ros2ForUnityFoxRunInboundBackend : IFoxRunRos2NativeBackend
    {
        private readonly Ros2ForUnityFoxRunNodeOwner _owner;
        private readonly IFoxRunRos2R2fuNodeDriver _driver;
        private readonly Func<bool> _canUseNativeRuntime;
        private int _released;

        internal Ros2ForUnityFoxRunInboundBackend(
            Ros2ForUnityFoxRunNodeOwner owner,
            IFoxRunRos2R2fuNodeDriver driver,
            Func<bool> canUseNativeRuntime)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
            _canUseNativeRuntime = canUseNativeRuntime
                                   ?? throw new ArgumentNullException(nameof(canUseNativeRuntime));
        }

        public FoxRunRos2NativeBackendRegistration Register<T>(
            FoxRunRos2GeneratedContract contract,
            IFoxRunRos2NativeQosProfile qosProfile,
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
                return FoxRunRos2NativeBackendRegistration.Failure(
                    FoxRunRos2RegistrationError.Stopped,
                    "The FoxRun ROS2 node lease is stopped.");
            }

            SubscriptionToken token = null;
            try
            {
                if (!_canUseNativeRuntime())
                {
                    return FoxRunRos2NativeBackendRegistration.Failure(
                        FoxRunRos2RegistrationError.RuntimeUnavailable,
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
                    return FoxRunRos2NativeBackendRegistration.Failure(
                        FoxRunRos2RegistrationError.InvalidSubscriptionToken,
                        "R2FU returned no usable native subscription token.",
                        retained ? token : null);
                }

                return FoxRunRos2NativeBackendRegistration.Success(token);
            }
            catch (NotSupportedException exception)
            {
                var retained = !TryRollbackAfterRegistrationFailure(token);
                return FoxRunRos2NativeBackendRegistration.Failure(
                    FoxRunRos2RegistrationError.UnsupportedMessageType,
                    Describe(exception),
                    retained ? token : null);
            }
            catch (Exception exception)
            {
                var retained = !TryRollbackAfterRegistrationFailure(token);
                if (!FoxRunRos2NativeExceptionPolicy.IsRecoverable(exception))
                    throw;
                var nativeLoadFailure = FoxRunRos2PublicDiagnostic.ReportNativeLoadFailure(exception);
                var error = nativeLoadFailure != null || FoxRunRos2NativeExceptionPolicy.TryGetNativeRuntimeSurfaceFailure(
                    exception,
                    out _)
                    ? FoxRunRos2RegistrationError.NativeRuntimeSurfaceUnavailable
                    : FoxRunRos2RegistrationError.BackendFailure;
                return FoxRunRos2NativeBackendRegistration.Failure(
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
                FoxRunRos2NativeExceptionPolicy.IsRecoverable(cleanupException))
            {
                return false;
            }
        }

        public void RemoveSubscription(IFoxRunRos2NativeSubscriptionToken token)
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

        private sealed class SubscriptionToken : IFoxRunRos2NativeSubscriptionToken
        {
            private readonly IFoxRunRos2R2fuNodeDriver _driver;
            private readonly object _removeGate = new object();
            private object _subscription;

            internal SubscriptionToken(IFoxRunRos2R2fuNodeDriver driver, object subscription)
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

    /// <summary>Production adapter over the packaged R2FU node API.</summary>
    internal sealed class Ros2ForUnityFoxRunR2fuNodeDriver : IFoxRunRos2R2fuNodeDriver
    {
        private readonly ROS2.ROS2UnityComponent _owner;
        private ROS2.ROS2Node _node;

        internal Ros2ForUnityFoxRunR2fuNodeDriver(
            ROS2.ROS2UnityComponent owner,
            ROS2.ROS2Node node)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _node = node ?? throw new ArgumentNullException(nameof(node));
        }

        public object CreateSubscription<T>(
            string topic,
            Action<T> callback,
            ROS2.QualityOfServiceProfile qos)
            where T : ROS2.Message, new()
            => Volatile.Read(ref _node)?.CreateSubscription(topic, callback, qos)
               ?? throw new ObjectDisposedException(nameof(Ros2ForUnityFoxRunR2fuNodeDriver));

        public bool IsSubscriptionUsable(object subscription)
            => subscription is ROS2.ISubscriptionBase;

        public bool RemoveSubscription(object subscription)
        {
            var node = Volatile.Read(ref _node);
            if (node != null && subscription is ROS2.ISubscriptionBase typed)
                return node.RemoveSubscription(typed);
            return false;
        }

        public object CreatePublisher<T>(
            string topic,
            ROS2.QualityOfServiceProfile qos)
            where T : ROS2.Message, new()
            => Volatile.Read(ref _node)?.CreatePublisher<T>(topic, qos)
               ?? throw new ObjectDisposedException(nameof(Ros2ForUnityFoxRunR2fuNodeDriver));

        public bool IsPublisherUsable<T>(object publisher)
            where T : ROS2.Message, new()
            => publisher is ROS2.IPublisher<T>;

        public bool Publish<T>(object publisher, T message)
            where T : ROS2.Message, new()
        {
            if (Volatile.Read(ref _node) == null || publisher is not ROS2.IPublisher<T> typed)
                return false;

            typed.Publish(message);
            return true;
        }

        public bool RemovePublisher<T>(object publisher)
            where T : ROS2.Message, new()
        {
            var node = Volatile.Read(ref _node);
            if (node != null && publisher is ROS2.IPublisherBase typed)
                return node.RemovePublisher(typed);
            return false;
        }

        public bool ReleaseNode()
        {
            var node = Volatile.Read(ref _node);
            if (node == null)
                return true;

            if (!_owner.TryRemoveNode(node))
                return false;

            Interlocked.CompareExchange(ref _node, null, node);
            return true;
        }
    }
}
#endif
