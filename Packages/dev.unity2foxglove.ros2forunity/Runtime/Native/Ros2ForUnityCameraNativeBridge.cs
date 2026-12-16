// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Product bridge from standard camera publishers to ROS2 For Unity DDS.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    [DefaultExecutionOrder(-440)]
    internal sealed partial class Ros2ForUnityCameraNativeBridge : MonoBehaviour
    {
        private const string BridgeObjectName = "Unity2Foxglove R2FU Camera Native Bridge";
        private const string TfAnchorTopic = "/tf";
        private const string DefaultCompressedImageTopic = "/unity/sensor/camera/image/compressed";
        private const string DefaultRawImageTopic = "/unity/sensor/camera/image/raw";
        private const string DefaultCameraInfoTopic = "/unity/sensor/camera/camera_info";
        private const int MaxNodeCreateAttempts = 4;
        private const int WarningIntervalFrames = 240;

        private static Ros2ForUnityCameraNativeBridge _instance;

        private readonly Dictionary<int, ImageBinding> _imageBindings = new Dictionary<int, ImageBinding>();
        private readonly Dictionary<int, RawImageBinding> _rawImageBindings = new Dictionary<int, RawImageBinding>();
        private readonly Dictionary<int, InfoBinding> _infoBindings = new Dictionary<int, InfoBinding>();
        private readonly HashSet<int> _imageSeen = new HashSet<int>();
        private readonly HashSet<int> _rawImageSeen = new HashSet<int>();
        private readonly HashSet<int> _infoSeen = new HashSet<int>();
        private readonly List<int> _staleBindings = new List<int>();
        private ROS2UnityComponent _ros2Unity;
        private double _nextScanAt;
        private int _ros2FailureCount;
        private bool _warnedRos2Unavailable;
        private bool _isStopping;
        private bool _ros2RuntimeWasReady;

        private bool IsShuttingDown
            => _isStopping
               || Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge(gameObject.scene);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (!Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge)
            {
#if UNITY_EDITOR
                Ros2ForUnityNativeBridgeLifecycleGate.RetryWhenPlayModeIsStable(Bootstrap);
#endif
                return;
            }

            if (_instance != null)
                return;

            var existing = FindFirstObjectByType<Ros2ForUnityCameraNativeBridge>();
            if (existing != null)
            {
                _instance = existing;
                return;
            }

            var bridgeObject = new GameObject(BridgeObjectName)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            DontDestroyOnLoad(bridgeObject);
            _instance = bridgeObject.AddComponent<Ros2ForUnityCameraNativeBridge>();
        }

        private void OnEnable()
        {
            _isStopping = false;
            _ros2RuntimeWasReady = false;
            Application.quitting += OnApplicationQuitting;
        }

        private void OnDisable()
        {
            _isStopping = true;
            ClearBindings();
            Application.quitting -= OnApplicationQuitting;
        }

        private void OnDestroy()
        {
            BeginShutdown();
            if (_instance == this)
                _instance = null;
        }

        private void Update()
        {
            if (IsShuttingDown || !Ros2NativeOutputPolicy.Enabled)
            {
                ClearBindings();
                return;
            }

            if (!_ros2RuntimeWasReady && !EnsureRos2UnityReady())
                return;

            if (!Ros2ForUnityNativeScanGate.TryAdvance(
                    Time.unscaledTimeAsDouble,
                    ref _nextScanAt))
                return;

            RefreshBindings();
        }

        private void RefreshBindings()
        {
            // Intentional low-frequency scan: this hidden bridge binds product
            // publishers that may be created dynamically, and the 0.5s throttle
            // keeps FindObjectsByType allocations out of frame-hot paths.
            var cameraPublishers = FindObjectsByType<FoxgloveCameraPublisher>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            RefreshImageBindings(cameraPublishers);
            RefreshRawImageBindings(cameraPublishers);
            RefreshInfoBindings();
        }

        private void RefreshRawImageBindings(FoxgloveCameraPublisher[] publishers)
        {
            _rawImageSeen.Clear();

            foreach (var publisher in publishers)
            {
                if (!IsRawEligible(publisher))
                    continue;

                var instanceId = publisher.GetInstanceID();
                _rawImageSeen.Add(instanceId);
                var topic = NormalizeTopic(publisher.SensorCameraRawImageTopic, DefaultRawImageTopic);
                if (_rawImageBindings.TryGetValue(instanceId, out var existing))
                {
                    if (existing.Topic == topic)
                    {
                        if (existing.CleanupComplete)
                            continue;
                        if (!existing.TryDispose())
                            continue;
                        _rawImageBindings.Remove(instanceId);
                    }

                    else
                    {
                        if (!existing.TryDispose())
                            continue;

                        _rawImageBindings.Remove(instanceId);
                    }
                }

                var binding = new RawImageBinding(this, publisher, topic);
                binding.Subscribe();
                _rawImageBindings.Add(instanceId, binding);
            }

            RemoveStale(_rawImageBindings, _rawImageSeen);
        }

        private void RefreshImageBindings(FoxgloveCameraPublisher[] publishers)
        {
            _imageSeen.Clear();

            foreach (var publisher in publishers)
            {
                if (!IsEligible(publisher))
                    continue;

                var instanceId = publisher.GetInstanceID();
                _imageSeen.Add(instanceId);
                var topic = NormalizeTopic(publisher.SensorCameraImageTopic, DefaultCompressedImageTopic);
                if (_imageBindings.TryGetValue(instanceId, out var existing))
                {
                    if (existing.Topic == topic)
                    {
                        if (existing.CleanupComplete)
                            continue;
                        if (!existing.TryDispose())
                            continue;
                        _imageBindings.Remove(instanceId);
                    }

                    else
                    {
                        if (!existing.TryDispose())
                            continue;

                        _imageBindings.Remove(instanceId);
                    }
                }

                var binding = new ImageBinding(this, publisher, topic);
                binding.Subscribe();
                _imageBindings.Add(instanceId, binding);
            }

            RemoveStale(_imageBindings, _imageSeen);
        }

        private void RefreshInfoBindings()
        {
            _infoSeen.Clear();
            var publishers = FindObjectsByType<FoxgloveCameraInfoPublisher>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            foreach (var publisher in publishers)
            {
                if (!IsEligible(publisher))
                    continue;

                var instanceId = publisher.GetInstanceID();
                _infoSeen.Add(instanceId);
                var topic = NormalizeTopic(publisher.SensorCameraInfoTopic, DefaultCameraInfoTopic);
                if (_infoBindings.TryGetValue(instanceId, out var existing))
                {
                    if (existing.Topic == topic)
                    {
                        if (!existing.CleanupComplete)
                        {
                            if (!existing.TryDispose())
                                continue;
                            _infoBindings.Remove(instanceId);
                        }
                        else
                        {
                            existing.PrewarmPublisher(_ros2Unity);
                            continue;
                        }
                    }
                    else
                    {
                        if (!existing.TryDispose())
                            continue;

                        _infoBindings.Remove(instanceId);
                    }
                }

                var binding = new InfoBinding(this, publisher, topic);
                binding.Subscribe();
                binding.PrewarmPublisher(_ros2Unity);
                _infoBindings.Add(instanceId, binding);
            }

            RemoveStale(_infoBindings, _infoSeen);
        }

        private void RemoveStale<TBinding>(Dictionary<int, TBinding> bindings, HashSet<int> seen)
            where TBinding : BindingBase
        {
            _staleBindings.Clear();
            foreach (var pair in bindings)
            {
                if (!seen.Contains(pair.Key) || !pair.Value.IsStillEligible())
                    _staleBindings.Add(pair.Key);
            }

            foreach (var key in _staleBindings)
            {
                if (bindings[key].TryDispose())
                    bindings.Remove(key);
            }
        }

        private static bool IsEligible(FoxgloveCameraPublisher publisher)
            => publisher != null
               && publisher.isActiveAndEnabled;

        private static bool IsRawEligible(FoxgloveCameraPublisher publisher)
            => publisher != null
               && publisher.isActiveAndEnabled;

        private static bool IsEligible(FoxgloveCameraInfoPublisher publisher)
            => publisher != null && publisher.isActiveAndEnabled;

        private bool TryGetRos2Unity(out ROS2UnityComponent ros2Unity)
        {
            ros2Unity = null;
            if (IsShuttingDown)
                return false;

            if (!_ros2RuntimeWasReady)
                return false;

            return TryGetExistingRos2Unity(out ros2Unity);
        }

        private bool EnsureRos2UnityReady()
        {
            if (!Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(gameObject.scene))
                return false;

            if (_ros2Unity == null)
                _ros2Unity = GetComponent<ROS2UnityComponent>() ?? gameObject.AddComponent<ROS2UnityComponent>();

            try
            {
                if (!_ros2Unity.Ok())
                {
                    if (_ros2RuntimeWasReady)
                    {
                        Ros2ForUnityNativeBridgeRecovery.ResetAfterRuntimeLoss(
                            ref _ros2RuntimeWasReady,
                            ClearBindings);
                        return false;
                    }

                    if (!IsShuttingDown)
                        RecordRos2Failure("ROS2 For Unity runtime is not ready; Camera Native DDS output is paused.");

                    return false;
                }
            }
            catch (Exception ex)
            {
                if (_ros2RuntimeWasReady)
                {
                    Ros2ForUnityNativeBridgeRecovery.ResetAfterRuntimeLoss(
                        ref _ros2RuntimeWasReady,
                        ClearBindings);
                    return false;
                }

                if (!IsShuttingDown)
                    RecordRos2Failure("ROS2 For Unity runtime check failed: " + ex.Message);

                return false;
            }

            _warnedRos2Unavailable = false;
            _ros2RuntimeWasReady = true;
            return true;
        }

        private bool TryGetExistingRos2Unity(out ROS2UnityComponent ros2Unity)
        {
            if (_ros2Unity == null)
            {
                _ros2Unity = GetComponent<ROS2UnityComponent>();
                if (_ros2Unity == null)
                {
                    BeginShutdown();
                    ros2Unity = null;
                    return false;
                }
            }

            ros2Unity = _ros2Unity;
            return true;
        }

        private void RecordRos2Failure(string message)
        {
            _ros2FailureCount++;
            if (_warnedRos2Unavailable && _ros2FailureCount % WarningIntervalFrames != 0)
                return;

            _warnedRos2Unavailable = true;
            Debug.LogWarning("[Foxglove][R2FU] " + message);
        }

        private void OnApplicationQuitting()
        {
            BeginShutdown();
        }

        private void BeginShutdown()
        {
            _isStopping = true;
            ClearBindings();
        }

        private void ClearBindings()
        {
            RemoveCompleted(_imageBindings);
            RemoveCompleted(_rawImageBindings);
            RemoveCompleted(_infoBindings);
        }

        private void RemoveCompleted<TBinding>(Dictionary<int, TBinding> bindings)
            where TBinding : BindingBase
        {
            _staleBindings.Clear();
            foreach (var pair in bindings)
            {
                if (pair.Value.TryDispose())
                    _staleBindings.Add(pair.Key);
            }

            foreach (var key in _staleBindings)
                bindings.Remove(key);
        }

        private static string NormalizeTopic(string topic, string defaultTopic)
        {
            var value = string.IsNullOrWhiteSpace(topic)
                ? defaultTopic
                : topic.Trim();

            return value.StartsWith("/", StringComparison.Ordinal) ? value : "/" + value;
        }

        private static string BuildNodeName(UnityEngine.Object source, string kind, int attempt)
        {
            var suffix = unchecked((uint)source.GetInstanceID()).ToString("x8");
            var name = "u2f_camera_" + kind + "_" + suffix;
            return attempt == 0 ? name : name + "_" + attempt;
        }

    }
}
#endif
