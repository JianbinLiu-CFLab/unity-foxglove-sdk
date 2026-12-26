// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Manager-local R2FU Terun transport Provider companion.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Hidden same-GameObject companion that adapts the existing typed R2FU
    /// bindings to the neutral Terun Provider lifecycle.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class TerunRos2TransportProvider :
        MonoBehaviour,
        ITerunTransportProvider
    {
        public const string IdValue = "unity2foxglove.r2fu";

        private static readonly TerunTransportId StableId =
            new TerunTransportId(IdValue);

        [SerializeField]
        private TerunRos2QosProfileSettings _publishQos =
            new TerunRos2QosProfileSettings();
        [SerializeField]
        private TerunRos2QosProfileSettings _subscribeQos =
            new TerunRos2QosProfileSettings();
        [SerializeField, Min(
            TerunRos2NativeCopyBudgetPolicy.MinBytes)]
        private int _nativeCopyBudgetBytes =
            TerunRos2NativeCopyBudgetPolicy.DefaultBytes;

        private FoxgloveManager _manager;
        private TerunRos2CustomPublisherHub _publisherHub;
        private TerunRos2SubscriptionHub _subscriptionHub;
        private readonly object _lifecycleGate = new object();
        private long _activeGeneration = -1;
        private int _registered;

        public TerunTransportId Id => StableId;

        public TerunTransportCapabilities Capabilities =>
            TerunTransportCapabilities.Publish
            | TerunTransportCapabilities.Subscribe;

        internal TerunResolvedQos ActivePublishQos
        {
            get;
            private set;
        } = TerunResolvedQos.Default;

        internal TerunResolvedQos ActiveSubscribeQos
        {
            get;
            private set;
        } = TerunResolvedQos.Default;

        internal int ActiveNativeCopyBudgetBytes
        {
            get;
            private set;
        } = TerunRos2NativeCopyBudgetPolicy.DefaultBytes;

        public TerunTransportLifecycleState LifecycleState
        {
            get
            {
                if (_manager == null || !isActiveAndEnabled)
                    return TerunTransportLifecycleState.Unavailable;
                return Volatile.Read(ref _activeGeneration) >= 0
                    ? TerunTransportLifecycleState.Active
                    : TerunTransportLifecycleState.Available;
            }
        }

        public bool TryCaptureSession(
            ulong generation,
            out ITerunTransportSession session,
            out string reason)
        {
            session = null;
            if (generation > long.MaxValue)
            {
                reason = "R2FU session generation exceeds the supported range.";
                return false;
            }

            if (!EnsureAttached())
            {
                reason =
                    "The R2FU Provider must share a GameObject with one FoxgloveManager.";
                return false;
            }

            if (LifecycleState == TerunTransportLifecycleState.Unavailable)
            {
                reason = "The R2FU Provider is disabled or unavailable.";
                return false;
            }

            try
            {
                Activate(generation);
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(
                    exception))
            {
                reason =
                    "R2FU Provider configuration is invalid: "
                    + exception.Message;
                return false;
            }
            session = new Session(this, generation);
            reason = string.Empty;
            return true;
        }

        private void Awake()
        {
            InvalidateNativeOutputPolicy();
            EnsureAttached();
        }

        private void OnEnable()
        {
            InvalidateNativeOutputPolicy();
            if (!EnsureAttached())
                return;
            ResumeActiveSessionIfPresent();
        }

        private void OnDisable() => Detach();

        private void OnDestroy() => Detach();

        private bool EnsureAttached()
        {
            var manager = GetComponent<FoxgloveManager>();
            if (manager == null)
                return false;

            lock (_lifecycleGate)
            {
                if (!ReferenceEquals(_manager, manager))
                {
                    InvalidateNativeOutputPolicy();
                    if (!DetachUnderLifecycleLock())
                        return false;
                    _manager = manager;
                }

                if (!Application.isPlaying)
                {
                    Interlocked.Exchange(ref _registered, 0);
                    _manager.UnregisterTerunTransportProvider(this);
                    return true;
                }

                _publisherHub ??=
                    GetOrAddOwnedHub<TerunRos2CustomPublisherHub>();
                _subscriptionHub ??=
                    GetOrAddOwnedHub<TerunRos2SubscriptionHub>();
                _publisherHub.BindProviderOwner(_manager, this);
                _subscriptionHub.BindProviderOwner(_manager, this);

                if (!isActiveAndEnabled)
                {
                    Interlocked.Exchange(ref _registered, 0);
                    _manager.UnregisterTerunTransportProvider(this);
                    return true;
                }

                if (Interlocked.Exchange(ref _registered, 1) == 0)
                    _manager.RegisterTerunTransportProvider(this);
                return true;
            }
        }

        private static void InvalidateNativeOutputPolicy()
        {
#if UNITY_5_3_OR_NEWER
            Ros2NativeOutputPolicy.Invalidate();
#endif
        }

        private void ResumeActiveSessionIfPresent()
        {
            var snapshot = _manager?.ActiveTerunTransportSession;
            if (snapshot == null
                || !snapshot.TryGetSession(Id, out var session)
                || session == null)
            {
                return;
            }

            try
            {
                Activate(session.Generation);
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                Debug.LogWarning(
                    "[Foxglove] R2FU Provider could not resume its active frozen session: "
                    + exception.Message);
            }
        }

        private T GetOrAddOwnedHub<T>()
            where T : MonoBehaviour
        {
            var component = GetComponent<T>();
            return component != null
                ? component
                : gameObject.AddComponent<T>();
        }

        private void Activate(ulong generation)
        {
            var expected = checked((long)generation);
            lock (_lifecycleGate)
            {
                if (_manager == null || !isActiveAndEnabled)
                    throw new InvalidOperationException(
                        "The R2FU Provider is detached or disabled.");
                if (_publisherHub == null || _subscriptionHub == null)
                    throw new InvalidOperationException(
                        "The R2FU Provider hubs are not attached.");

                _publishQos ??=
                    new TerunRos2QosProfileSettings();
                _subscribeQos ??=
                    new TerunRos2QosProfileSettings();
                ActivePublishQos = _publishQos.Resolve();
                ActiveSubscribeQos = _subscribeQos.Resolve();
                ActiveNativeCopyBudgetBytes =
                    TerunRos2NativeCopyBudgetPolicy
                        .NormalizeSerializedBytes(
                            _nativeCopyBudgetBytes);

                try
                {
                    if (Volatile.Read(ref _activeGeneration) >= 0
                        && Volatile.Read(ref _activeGeneration) != expected)
                    {
                        DisableHubsUnderLifecycleLock();
                        Volatile.Write(ref _activeGeneration, -1);
                    }

                    _publisherHub.SetProviderSessionActive(true);
                    _subscriptionHub.SetProviderSessionActive(true);
                    Volatile.Write(ref _activeGeneration, expected);
                }
                catch
                {
                    try
                    {
                        DisableHubsUnderLifecycleLock();
                    }
                    catch (Exception cleanupException)
                    {
                        Debug.LogWarning(
                            "[Foxglove] R2FU Provider activation cleanup remains pending: "
                            + cleanupException.Message);
                    }
                    Volatile.Write(ref _activeGeneration, -1);
                    throw;
                }
            }
        }

        private bool Release(ulong generation)
        {
            var expected = checked((long)generation);
            lock (_lifecycleGate)
            {
                if (Volatile.Read(ref _activeGeneration) != expected)
                    return true;

                try
                {
                    DisableHubsUnderLifecycleLock();
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[Foxglove] R2FU Provider session cleanup remains pending: " + exception.Message);
                    return false;
                }

                Volatile.Write(ref _activeGeneration, -1);
                return true;
            }
        }

        private void Detach()
        {
            InvalidateNativeOutputPolicy();
            lock (_lifecycleGate)
            {
                DetachUnderLifecycleLock();
            }
        }

        private bool DetachUnderLifecycleLock()
        {
            try
            {
                DisableHubsUnderLifecycleLock();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Foxglove] R2FU Provider detach remains pending: " + exception.Message);
                return false;
            }
            Volatile.Write(ref _activeGeneration, -1);
            _publisherHub?.BindProviderOwner(null, null);
            _subscriptionHub?.BindProviderOwner(null, null);

            var manager = _manager;
            _manager = null;
            if (manager != null
                && Interlocked.Exchange(ref _registered, 0) != 0)
                manager.UnregisterTerunTransportProvider(this);
            else
                Interlocked.Exchange(ref _registered, 0);
            return true;
        }

        private void DisableHubsUnderLifecycleLock()
        {
            _publisherHub?.SetProviderSessionActive(false);
            _subscriptionHub?.SetProviderSessionActive(false);
        }

        private sealed class Session :
            ITerunTransportSession,
            ITerunTransportStatusSource,
            ITerunGeneratedTransportSession,
            ITerunGeneratedTransportOwnership
        {
            private TerunRos2TransportProvider _owner;

            internal Session(
                TerunRos2TransportProvider owner,
                ulong generation)
            {
                _owner = owner;
                Generation = generation;
            }

            public TerunTransportId Id => StableId;

            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish
                | TerunTransportCapabilities.Subscribe;

            public ulong Generation { get; }

            public TerunTransportStatusSnapshot CaptureStatus(
                TerunTransportCapabilities selectedDirections)
            {
                var owner = _owner;
                var publishSelected =
                    (selectedDirections
                     & TerunTransportCapabilities.Publish) != 0;
                var subscribeSelected =
                    (selectedDirections
                     & TerunTransportCapabilities.Subscribe) != 0;
                var active = owner != null
                             && Volatile.Read(
                                 ref owner._activeGeneration)
                             == checked((long)Generation);
                var publish = publishSelected
                    ? owner?._publisherHub?.CaptureTransportStatus()
                      ?? EmptyDirection(
                          TerunTransportDirection.Publish,
                          active)
                    : TerunTransportDirectionStatus.Unselected(
                        TerunTransportDirection.Publish);
                var subscribe = subscribeSelected
                    ? owner?._subscriptionHub?.CaptureTransportStatus()
                      ?? EmptyDirection(
                          TerunTransportDirection.Subscribe,
                          active)
                    : TerunTransportDirectionStatus.Unselected(
                        TerunTransportDirection.Subscribe);
                return new TerunTransportStatusSnapshot(
                    Id,
                    Generation,
                    publish,
                    subscribe);
            }

            public TerunTransportPublishResult Publish(
                in TerunTransportPublishRoute route)
                => TerunTransportPublishResult.Rejected(
                    "R2FU routes are emitted as generated typed ROS2 bindings, not untyped byte payloads.");

            public bool OwnsGeneratedTopic(
                in TerunGeneratedTransportPublishRequest request)
            {
                var hub = ActivePublisherHub();
                return hub != null && hub.OwnsGeneratedTopic(in request);
            }

            public TerunTransportPublishResult PublishGenerated(
                in TerunGeneratedTransportPublishRequest request)
            {
                var hub = ActivePublisherHub();
                if (hub == null)
                {
                    return TerunTransportPublishResult.Unavailable(
                        "The R2FU Provider session is not active.");
                }

                return hub.PublishGenerated(in request);
            }

            private TerunRos2CustomPublisherHub ActivePublisherHub()
            {
                var owner = _owner;
                return owner != null
                       && Volatile.Read(ref owner._activeGeneration)
                       == checked((long)Generation)
                    ? owner._publisherHub
                    : null;
            }

            public TerunTransportSubscribeResult Subscribe(
                in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Rejected(
                    "R2FU subscriptions are emitted as generated typed ROS2 bindings.");

            public void Dispose()
            {
                var owner = Volatile.Read(ref _owner);
                if (owner != null && owner.Release(Generation))
                    Interlocked.CompareExchange(ref _owner, null, owner);
            }

            private static TerunTransportDirectionStatus EmptyDirection(
                TerunTransportDirection direction,
                bool active)
                => new TerunTransportDirectionStatus(
                    direction,
                    selected: true,
                    active
                        ? TerunTransportObservedState.Starting
                        : TerunTransportObservedState.Stopped,
                    0,
                    0,
                    0,
                    active
                        ? new TerunTransportDiagnostic(
                            "R2FU001",
                            "The native Provider session is active but its observed hub is not ready.")
                        : (TerunTransportDiagnostic?)null);
        }
    }
}
#endif
