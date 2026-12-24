// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/FoxRun
// Purpose: Main-thread lifecycle and dispatch for generated FoxRun inputs.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    [AddComponentMenu("")]
    public sealed class FoxgloveInputHub : MonoBehaviour
    {
        private const float ManagerSearchIntervalSeconds = 3f;
        private const float ScanIntervalSeconds = 2f;

        private static FoxgloveInputHub _instance;
        private FoxgloveManager _manager;
        private readonly FoxRunInputRouter _router = new();
        private readonly HashSet<IFoxgloveInputSource> _sources = new();
        private readonly List<IFoxgloveInputSource> _stale = new();
        private readonly List<IFoxgloveInputSource> _scanSources = new();
        private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
        private bool _subscriptionsEnabled;
        private int _inheritedSubscribeRateHz = 10;
        private float _managerSearchCooldown;
        private float _scanTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
            FoxRunTopicAdmissionRegistry.Reset();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoCreate()
        {
            if (_instance != null)
                return;
            foreach (var existing in FindObjectsByType<FoxgloveInputHub>(
                         FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (existing.isActiveAndEnabled)
                {
                    _instance = existing;
                    return;
                }
            }

            var go = new GameObject("[FoxRunInputHub]");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            _instance = go.AddComponent<FoxgloveInputHub>();
        }

        private void OnEnable()
        {
            _router.SourceAvailable = source => AcceptActiveSource(source);
            if (_instance == null)
                _instance = this;
        }

        private bool AcceptActiveSource(IFoxgloveInputSource source)
        {
            if (!(source is MonoBehaviour behaviour) || (behaviour != null && behaviour.isActiveAndEnabled))
                return true;
            _router.Unregister(source);
            _sources.Remove(source);
            return false;
        }

        private void Update()
        {
            if (_instance == null)
                _instance = this;
            if (_instance != this)
                return;
            ResolveManager();
            if (_manager == null)
                return;

            ApplyManagerPolicy();

            _scanTimer -= Time.unscaledDeltaTime;
            if (_scanTimer <= 0f)
            {
                _scanTimer = ScanIntervalSeconds;
                Scan();
                RemoveStaleSources();
            }

            if (_subscriptionsEnabled)
            {
                _router.Flush(
                    Time.realtimeSinceStartupAsDouble,
                    _inheritedSubscribeRateHz,
                    WarnOnce);
            }
        }

        private void ResolveManager()
        {
            if (_manager != null)
                return;
            _managerSearchCooldown -= Time.unscaledDeltaTime;
            if (_managerSearchCooldown > 0f)
                return;
            _managerSearchCooldown = ManagerSearchIntervalSeconds;
            SetManager(FindFirstObjectByType<FoxgloveManager>());
        }

        private void SetManager(FoxgloveManager manager)
        {
            if (_manager == manager)
                return;
            if (_manager != null)
            {
                _manager.OnClientMessageWithEncoding -= OnClientMessage;
                _manager.FoxRunSubscriptionSessionChanged -= OnFoxRunSubscriptionSessionChanged;
            }
            _router.ResetRateLimitScope();
            _manager = manager;
            if (_manager != null)
            {
                _manager.OnClientMessageWithEncoding += OnClientMessage;
                _manager.FoxRunSubscriptionSessionChanged += OnFoxRunSubscriptionSessionChanged;
            }
            ApplyManagerPolicy();
            RebuildRouterRegistrationsForActiveSession();
        }

        private void ApplyManagerPolicy()
        {
            if (_manager == null)
            {
                _subscriptionsEnabled = false;
                return;
            }

            ApplySubscriptionSessionPolicy(_manager.ActiveFoxRunSubscriptionSessionPolicy);
        }

        private void OnFoxRunSubscriptionSessionChanged(FoxRunSubscriptionSessionPolicy policy)
        {
            _router.ResetRateLimitScope();
            ApplySubscriptionSessionPolicy(policy);
            RebuildRouterRegistrationsForActiveSession();
        }

        private void ApplySubscriptionSessionPolicy(FoxRunSubscriptionSessionPolicy policy)
        {
            if (policy == null)
            {
                _subscriptionsEnabled = false;
                return;
            }

            _subscriptionsEnabled = policy.SubscriptionsEnabled;
            _router.DefaultSubscribeTransportId =
                policy.DefaultProvider.Value;
            _router.DefaultSubscriptionEncoding =
                policy.WebSocketEncoding;
            _router.MaxPayloadBytes = policy.MaxPayloadBytes;
            _router.MaxMessagesPerSecondPerTopic = policy.TransportAdmissionRateLimitHz;
            _inheritedSubscribeRateHz = policy.DefaultSubscribeRateHz;
        }

        private void RebuildRouterRegistrationsForActiveSession()
        {
            RemoveStaleSources();
            _scanSources.Clear();
            _scanSources.AddRange(_sources);
            _scanSources.Sort(CompareInputSourceOrder);
            foreach (var source in _scanSources)
                _router.Unregister(source);
            if (!_subscriptionsEnabled)
            {
                _scanSources.Clear();
                return;
            }
            foreach (var source in _scanSources)
                _router.Register(source, WarnOnce);
            _scanSources.Clear();
        }

        private void Scan()
        {
            var behaviours = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            _scanSources.Clear();
            foreach (var behaviour in behaviours)
            {
                if (behaviour.isActiveAndEnabled && behaviour is IFoxgloveInputSource source)
                    _scanSources.Add(source);
            }

            _scanSources.Sort(CompareInputSourceOrder);
            foreach (var source in _scanSources)
            {
                if (_sources.Add(source) && _subscriptionsEnabled)
                    _router.Register(source, WarnOnce);
            }
        }

        private static int CompareInputSourceOrder(IFoxgloveInputSource left, IFoxgloveInputSource right)
        {
            var leftBehaviour = left as MonoBehaviour;
            var rightBehaviour = right as MonoBehaviour;
            var typeOrder = string.CompareOrdinal(
                leftBehaviour != null ? leftBehaviour.GetType().FullName : string.Empty,
                rightBehaviour != null ? rightBehaviour.GetType().FullName : string.Empty);
            if (typeOrder != 0)
                return typeOrder;
            return (leftBehaviour != null ? leftBehaviour.GetInstanceID() : 0)
                .CompareTo(rightBehaviour != null ? rightBehaviour.GetInstanceID() : 0);
        }

        private void RemoveStaleSources()
        {
            _stale.Clear();
            foreach (var source in _sources)
            {
                if (source is MonoBehaviour behaviour
                    && (behaviour == null || !behaviour.isActiveAndEnabled))
                {
                    _stale.Add(source);
                }
            }
            foreach (var source in _stale)
            {
                _router.Unregister(source);
                _sources.Remove(source);
            }
            _scanSources.Clear();
        }

        private void OnClientMessage(uint clientId, uint channelId, string topic, string encoding, byte[] payload)
        {
            if (_manager == null)
                return;

            ApplyManagerPolicy();
            if (!_subscriptionsEnabled)
                return;
            if (!_manager.IsFoxRunInboundAuthorized)
            {
                WarnOnce(_manager.FoxRunInboundAuthorizationDiagnostic);
                return;
            }

            var result = _router.Dispatch(
                topic,
                payload,
                encoding,
                Time.realtimeSinceStartupAsDouble);
            if (result.Status != FoxRunInputDispatchStatus.UnknownTopic
                && (result.Status != FoxRunInputDispatchStatus.Staged
                    || !string.IsNullOrEmpty(result.Diagnostic)))
            {
                WarnOnce(topic + ": " + result.Diagnostic);
            }
        }

        private void WarnOnce(string message)
        {
            if (!string.IsNullOrEmpty(message) && _warned.Add(message))
                Debug.LogWarning("[FoxRun] " + message);
        }

        private void OnDisable()
        {
            if (_instance == this)
                _instance = null;
            SetManager(null);
            foreach (var source in _sources)
                _router.Unregister(source);
            _sources.Clear();
            _scanTimer = 0f;
            _managerSearchCooldown = 0f;
        }

        private void OnDestroy()
        {
            SetManager(null);
            foreach (var source in _sources)
                _router.Unregister(source);
            _sources.Clear();
            if (_instance == this)
                _instance = null;
        }
    }
}
