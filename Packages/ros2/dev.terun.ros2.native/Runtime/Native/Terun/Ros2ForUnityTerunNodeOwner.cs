// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Extracted from Ros2ForUnityTerunInboundBackend.cs (ITerunRos2R2fuNodeDriver, Ros2ForUnityTerunNodeOwner, Ros2ForUnityTerunR2fuNodeDriver).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Threading;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Narrow R2FU node seam. It keeps tests off the live ROS graph while the
    /// production adapter still creates a closed generic endpoint.
    /// </summary>
    internal interface ITerunRos2R2fuNodeDriver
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
    /// Owns the single deterministic Terun node. The host and every binding
    /// hold independent leases; the last release removes the node exactly once.
    /// </summary>
    internal sealed class Ros2ForUnityTerunNodeOwner
    {
        private readonly object _sync = new object();
        private readonly ITerunRos2R2fuNodeDriver _driver;
        private readonly Func<bool> _canUseNativeRuntime;
        private readonly ITerunRos2NativeQosProfileFactory _publisherQosFactory;
        private readonly int _ownerThreadId;
        private readonly SynchronizationContext _ownerContext;
        private const int AutomaticNodeReleaseRetryLimit = 1;
        private int _bindingLeases;
        private bool _hostOwnershipReleased;
        private bool _nodeReleased;
        private bool _nodeReleaseInProgress;
        private int _automaticNodeReleaseRetries;
        private int _nodeReleaseDispatchPosted;

        internal Ros2ForUnityTerunNodeOwner(ITerunRos2R2fuNodeDriver driver)
            : this(driver, () => true)
        {
        }

        internal Ros2ForUnityTerunNodeOwner(
            ITerunRos2R2fuNodeDriver driver,
            Func<bool> canUseNativeRuntime,
            ITerunRos2NativeQosProfileFactory publisherQosFactory = null,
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

        internal ITerunRos2NativeBackend AcquireBackend()
        {
            lock (_sync)
            {
                if (_hostOwnershipReleased || _nodeReleased)
                    throw new ObjectDisposedException(nameof(Ros2ForUnityTerunNodeOwner));
                checked { _bindingLeases++; }
            }

            try
            {
                return new Ros2ForUnityTerunInboundBackend(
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

        internal ITerunRos2NativePublisherBackend AcquirePublisherBackend()
        {
            lock (_sync)
            {
                if (_hostOwnershipReleased || _nodeReleased)
                    throw new ObjectDisposedException(nameof(Ros2ForUnityTerunNodeOwner));
                checked { _bindingLeases++; }
            }

            try
            {
                return new Ros2ForUnityTerunPublisherBackend(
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

    /// <summary>Production adapter over the packaged R2FU node API.</summary>
    internal sealed class Ros2ForUnityTerunR2fuNodeDriver : ITerunRos2R2fuNodeDriver
    {
        private readonly ROS2.ROS2UnityComponent _owner;
        private ROS2.ROS2Node _node;

        internal Ros2ForUnityTerunR2fuNodeDriver(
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
               ?? throw new ObjectDisposedException(nameof(Ros2ForUnityTerunR2fuNodeDriver));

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
               ?? throw new ObjectDisposedException(nameof(Ros2ForUnityTerunR2fuNodeDriver));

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
