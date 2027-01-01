// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Hidden main-thread host for generated native Terun subscriptions.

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
    [DefaultExecutionOrder(-435)]
    [AddComponentMenu("")]
    internal sealed partial class TerunRos2SubscriptionHub : MonoBehaviour
    {
        private const string NodeName = "terun_subscriptions";
        private const float ScanIntervalSeconds = 0.5f;
        private const int MaximumContracts = 4096;
        private const int MaxNodeCreateAttempts = 4;
        private const double NodeCreateRetryCooldownSeconds = 5.0;
        private const int DeferredCleanupDrainTimeoutMilliseconds = 1000;

        private static readonly ProfilerMarker ScanMarker =
            new ProfilerMarker("Unity2Foxglove.TerunRos2Subscription.Scan");
        private static readonly ProfilerMarker DrainMarker =
            new ProfilerMarker("Unity2Foxglove.TerunRos2Subscription.Drain");
        private readonly List<HostedBinding> _bindings = new List<HostedBinding>();
        private readonly List<HostedBinding> _stale = new List<HostedBinding>();
        private readonly List<SourceCandidate> _sources = new List<SourceCandidate>();
        private readonly HashSet<int> _seenSources = new HashSet<int>();
        private readonly HashSet<string> _seenEndpoints = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _existingBindings = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _hostWarnings = new HashSet<string>(StringComparer.Ordinal);
        private readonly TerunRos2SubscriptionDiagnostics _diagnostics =
            new TerunRos2SubscriptionDiagnostics();
        private readonly TerunRos2BoundedRetryGate _nodeRetry =
            new TerunRos2BoundedRetryGate(MaxNodeCreateAttempts, NodeCreateRetryCooldownSeconds);
        private readonly TerunRos2ActiveSessionState _activeSession =
            new TerunRos2ActiveSessionState();

        private FoxgloveManager _manager;
        private TerunRos2TransportProvider _provider;
        private TerunSubscriptionSessionPolicy _policy;
        private TerunRos2RuntimeDiagnosticContext _runtimeDiagnosticContext =
            TerunRos2RuntimeDiagnosticContext.Unknown;
        private ROS2.ROS2UnityComponent _ros2Unity;
        private Ros2ForUnityTerunNodeOwner _nodeOwner;
        private TerunRos2HostCleanupQueue _hostCleanupQueue;
        private int _hostThreadId;
        private float _scanCooldown;
        private bool _stopping;
        private bool _providerSessionActive;

        internal static bool TryGetAcceptanceSnapshot(
            MonoBehaviour source,
            string topic,
            out TerunRos2SubscriptionAcceptanceSnapshot snapshot)
        {
            snapshot = default;
            if (!TryFindOwnedHub(source, out var instance)
                || source == null
                || string.IsNullOrEmpty(topic)
                || instance._stopping)
                return false;

            var generation = instance._activeSession.ReadGeneration();
            if (generation < 0)
                return false;
            var sourceInstanceId = source.GetInstanceID();
            for (var i = 0; i < instance._bindings.Count; i++)
            {
                var hosted = instance._bindings[i];
                if (hosted.SourceInstanceId != sourceInstanceId
                    || !string.Equals(hosted.Key.Topic, topic, StringComparison.Ordinal)
                    || !hosted.Binding.TryGetSnapshot(generation, out var bindingSnapshot))
                    continue;
                snapshot = new TerunRos2SubscriptionAcceptanceSnapshot(topic, bindingSnapshot);
                return true;
            }
            return false;
        }

        internal static TerunRos2SubscriptionDiagnosticSnapshot[] GetDiagnosticSnapshots()
        {
            var instances = FindObjectsByType<TerunRos2SubscriptionHub>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            var snapshots = new List<TerunRos2SubscriptionDiagnosticSnapshot>();
            for (var i = 0; i < instances.Length; i++)
            {
                var instance = instances[i];
                if (instance == null || instance._stopping)
                    continue;
                snapshots.AddRange(instance._diagnostics.GetSnapshots());
            }
            return snapshots.ToArray();
        }

        internal static TerunRos2AcceptanceArmStatus ArmAcceptanceAttempt(
            MonoBehaviour source,
            string topic,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            if (!TryFindAcceptanceBinding(source, topic, out var binding))
            {
                snapshot = default;
                return TerunRos2AcceptanceArmStatus.EndpointUnavailable;
            }
            return binding.ArmAcceptanceAttempt(out snapshot);
        }

        internal static bool TryGetAcceptanceAttempt(
            MonoBehaviour source,
            string topic,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            if (!TryFindAcceptanceBinding(source, topic, out var binding))
            {
                snapshot = default;
                return false;
            }
            return binding.TryGetAcceptanceAttempt(out snapshot);
        }

        internal static bool EndAcceptanceAttempt(
            MonoBehaviour source,
            string topic,
            long epoch)
            => TryFindAcceptanceBinding(source, topic, out var binding)
               && binding.EndAcceptanceAttempt(epoch);

        internal static bool TryCompleteAcceptanceAttempt(
            MonoBehaviour source,
            string topic,
            long epoch,
            out TerunRos2AcceptanceAttemptSnapshot snapshot)
        {
            if (!TryFindAcceptanceBinding(source, topic, out var binding))
            {
                snapshot = default;
                return false;
            }
            return binding.TryCompleteAcceptanceAttempt(epoch, out snapshot);
        }

        private static bool TryFindAcceptanceBinding(
            MonoBehaviour source,
            string topic,
            out ITerunRos2HostBinding binding)
        {
            binding = null;
            if (!TryFindOwnedHub(source, out var instance)
                || source == null
                || string.IsNullOrEmpty(topic)
                || instance._stopping)
                return false;
            var sourceInstanceId = source.GetInstanceID();
            for (var i = 0; i < instance._bindings.Count; i++)
            {
                var hosted = instance._bindings[i];
                if (hosted.SourceInstanceId == sourceInstanceId
                    && string.Equals(hosted.Key.Topic, topic, StringComparison.Ordinal))
                {
                    binding = hosted.Binding;
                    return true;
                }
            }
            return false;
        }

        private static bool TryFindOwnedHub(
            MonoBehaviour source,
            out TerunRos2SubscriptionHub hub)
        {
            hub = null;
            if (source == null)
                return false;
            var instances = FindObjectsByType<TerunRos2SubscriptionHub>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            var sourceScene = source.gameObject.scene;
            for (var i = 0; i < instances.Length; i++)
            {
                var candidate = instances[i];
                if (candidate == null
                    || candidate._stopping
                    || !candidate._providerSessionActive
                    || candidate.gameObject.scene.handle != sourceScene.handle)
                {
                    continue;
                }
                hub = candidate;
                return true;
            }
            return false;
        }

        internal void BindProviderOwner(
            FoxgloveManager manager,
            TerunRos2TransportProvider provider)
        {
            _provider = provider;
            SetManager(manager);
        }

        internal void SetProviderSessionActive(bool active)
        {
            if (_providerSessionActive == active)
                return;
            _providerSessionActive = active;
            if (!active)
            {
                _activeSession.Deactivate();
                StopBindingsAndNode();
            }
            else if (_policy != null && _policy.SubscriptionsEnabled)
            {
                _activeSession.Activate(CheckedGeneration(_policy.SessionGeneration));
            }
            _scanCooldown = 0f;
        }

        internal TerunTransportDirectionStatus CaptureTransportStatus()
        {
            if (!_providerSessionActive || _stopping)
            {
                return new TerunTransportDirectionStatus(
                    TerunTransportDirection.Subscribe,
                    selected: true,
                    TerunTransportObservedState.Stopped,
                    0,
                    0,
                    0);
            }

            var ready = 0;
            var pending = 0;
            var failed = 0;
            for (var index = 0; index < _bindings.Count; index++)
            {
                switch (_bindings[index].Binding.State)
                {
                    case TerunRos2SubscriptionBindingState.Ready:
                    case TerunRos2SubscriptionBindingState.Receiving:
                        ready++;
                        break;
                    case TerunRos2SubscriptionBindingState.Unsupported:
                    case TerunRos2SubscriptionBindingState.Failed:
                        failed++;
                        break;
                    default:
                        pending++;
                        break;
                }
            }

            var state = failed != 0
                ? ready == 0
                    ? TerunTransportObservedState.Failed
                    : TerunTransportObservedState.Degraded
                : pending != 0
                    ? ready == 0
                        ? TerunTransportObservedState.Starting
                        : TerunTransportObservedState.Degraded
                    : TerunTransportObservedState.Ready;
            TerunTransportDiagnostic? diagnostic = failed != 0
                ? new TerunTransportDiagnostic(
                    "R2FU004",
                    "One or more native subscription bindings failed.")
                : pending != 0
                    ? new TerunTransportDiagnostic(
                        "R2FU003",
                        "Native subscription bindings are waiting for runtime readiness.")
                    : (TerunTransportDiagnostic?)null;
            return new TerunTransportDirectionStatus(
                TerunTransportDirection.Subscribe,
                selected: true,
                state,
                _bindings.Count,
                ready,
                failed,
                diagnostic);
        }

        private void Awake()
        {
            EnsureHostCleanupQueue();
        }

        private void OnEnable()
        {
            EnsureHostCleanupQueue();
            _stopping = false;
            _activeSession.Deactivate();
            Application.quitting += OnApplicationQuitting;
        }

    }
}
#endif
