// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Product bridge from PointCloud2 Native publishers to ROS2 For Unity DDS.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using ROS2;
using Unity.FoxgloveSDK.Components;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    [DefaultExecutionOrder(-450)]
    internal sealed partial class Ros2ForUnityPackedPointCloudBridge : MonoBehaviour
    {
        private const string BridgeObjectName = "Unity2Foxglove R2FU PointCloud2 Native Bridge";
        private const string TfAnchorTopic = "/tf";
        private const int MaxNodeCreateAttempts = 4;
        private const int WarningIntervalFrames = 240;
        private const double ZenohBackpressurePublishSlowThresholdMs = 40D;
        private const double ZenohBackpressureCooldownSeconds = 0.15D;

        private static Ros2ForUnityPackedPointCloudBridge _instance;

        private readonly Dictionary<int, Binding> _bindings = new Dictionary<int, Binding>();
        private readonly HashSet<int> _seen = new HashSet<int>();
        private readonly List<GameObject> _scanRoots = new List<GameObject>(16);
        private readonly List<FoxglovePointCloudPublisher> _scanPublishers =
            new List<FoxglovePointCloudPublisher>(16);
        private readonly List<int> _stale = new List<int>();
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
#if UNITY_EDITOR
            Ros2ForUnityNativeBridgeLifecycleGate.RegisterBootstrap(Bootstrap);
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (!Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge)
                return;

            if (_instance != null)
                return;

            var existing = FindFirstObjectByType<Ros2ForUnityPackedPointCloudBridge>();
            if (existing != null)
            {
                _instance = existing;
                return;
            }

            var bridgeObject = new GameObject(BridgeObjectName)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            // HideAndDontSave prevents scene serialization; DontDestroyOnLoad keeps the bridge alive across scene swaps.
            DontDestroyOnLoad(bridgeObject);
            _instance = bridgeObject.AddComponent<Ros2ForUnityPackedPointCloudBridge>();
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
            if (IsShuttingDown)
            {
                ClearBindings();
                return;
            }

            if (!Ros2NativeOutputPolicy.Enabled)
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
            _seen.Clear();

            for (var sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                ScanScene(SceneManager.GetSceneAt(sceneIndex));
            }

            ScanScene(SceneManager.GetSceneByName("DontDestroyOnLoad"));

            _stale.Clear();
            foreach (var pair in _bindings)
            {
                if (!_seen.Contains(pair.Key) || !pair.Value.IsStillEligible())
                    _stale.Add(pair.Key);
            }

            foreach (var key in _stale)
            {
                if (_bindings[key].TryDispose())
                    _bindings.Remove(key);
            }
        }

        private void ScanScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return;

            _scanRoots.Clear();
            scene.GetRootGameObjects(_scanRoots);
            foreach (var root in _scanRoots)
            {
                _scanPublishers.Clear();
                root.GetComponentsInChildren(includeInactive: false, _scanPublishers);
                foreach (var publisher in _scanPublishers)
                    RegisterPublisherBinding(publisher);
            }
        }

        private void RegisterPublisherBinding(FoxglovePointCloudPublisher publisher)
        {
            if (!IsEligible(publisher))
                return;

            var instanceId = publisher.GetInstanceID();
            _seen.Add(instanceId);
            var topic = NormalizeTopic(publisher.PackedPointCloudTopic);
            if (_bindings.TryGetValue(instanceId, out var existing))
            {
                if (existing.IsActive && existing.Topic == topic)
                {
                    existing.PrewarmPublishers(_ros2Unity);
                    return;
                }
                // The topic changed, or an earlier native cleanup has not succeeded yet.
                if (!existing.TryDispose())
                    return;
                _bindings.Remove(instanceId);
            }

            var binding = new Binding(this, publisher, topic);
            binding.Subscribe();
            binding.PrewarmPublishers(_ros2Unity);
            _bindings.Add(instanceId, binding);
        }

        private static bool IsEligible(FoxglovePointCloudPublisher publisher)
            => publisher != null
               && publisher.isActiveAndEnabled
               && publisher.IsPackedPointCloudOutput;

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
                        RecordRos2Failure("ROS2 For Unity runtime is not ready; PointCloud2 Native DDS output is paused.");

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
            _stale.Clear();
            foreach (var pair in _bindings)
            {
                if (pair.Value.TryDispose())
                    _stale.Add(pair.Key);
            }

            foreach (var key in _stale)
                _bindings.Remove(key);
        }

        private static string NormalizeTopic(string topic)
        {
            var value = string.IsNullOrWhiteSpace(topic)
                ? PointCloudOutputModeDefaults.PackedPointCloudTopic
                : topic.Trim();

            return value.StartsWith("/", StringComparison.Ordinal) ? value : "/" + value;
        }

        private static string BuildNodeName(FoxglovePointCloudPublisher source, int attempt)
        {
            var suffix = unchecked((uint)source.GetInstanceID()).ToString("x8");
            var name = "u2f_pointcloud2_native_" + suffix;
            return attempt == 0 ? name : name + "_" + attempt;
        }

        private sealed partial class Binding : IDisposable
        {
            private readonly Ros2ForUnityPackedPointCloudBridge _owner;
            private readonly FoxglovePointCloudPublisher _source;
            private readonly Dictionary<string, IPublisher<sensor_msgs.msg.PointCloud2>> _publishers =
                new Dictionary<string, IPublisher<sensor_msgs.msg.PointCloud2>>(StringComparer.Ordinal);
            private readonly HashSet<string> _readyLoggedTopics = new HashSet<string>(StringComparer.Ordinal);
            private readonly tf2_msgs.msg.TFMessage _tfAnchorMessage;
            private readonly geometry_msgs.msg.TransformStamped _tfAnchorTransform;
            private readonly bool _usesZenohRmw;
            private ROS2Node _node;
            private IPublisher<tf2_msgs.msg.TFMessage> _tfAnchorPublisher;
            private double _zenohBackpressureSuppressUntil;
            private bool _subscribed;
            private bool _warnedPublishFailure;
            private bool _warnedUnexpectedTopic;
            private int _publishFailureCount;

            public Binding(
                Ros2ForUnityPackedPointCloudBridge owner,
                FoxglovePointCloudPublisher source,
                string topic)
            {
                _owner = owner;
                _source = source;
                Topic = topic;
                _usesZenohRmw = IsZenohRmwActive();
                _tfAnchorTransform = new geometry_msgs.msg.TransformStamped
                {
                    Header = new std_msgs.msg.Header
                    {
                        Stamp = new builtin_interfaces.msg.Time()
                    },
                    Transform = new geometry_msgs.msg.Transform
                    {
                        Translation = new geometry_msgs.msg.Vector3(),
                        Rotation = new geometry_msgs.msg.Quaternion()
                    }
                };
                _tfAnchorMessage = new tf2_msgs.msg.TFMessage
                {
                    Transforms = new[] { _tfAnchorTransform }
                };
            }

            public string Topic { get; }

            public void Subscribe()
            {
                if (_subscribed || _source == null)
                    return;

                _source.PackedPointCloudFrameReady += OnPackedPointCloudFrameReady;
                _subscribed = true;
            }

            public bool IsStillEligible()
                => IsEligible(_source)
                   && NormalizeTopic(_source.PackedPointCloudTopic) == Topic;

            internal bool IsActive => _subscribed;

            internal bool CleanupComplete
                => _node == null && _publishers.Count == 0 && _tfAnchorPublisher == null;

            internal bool TryDispose()
            {
                try
                {
                    Dispose();
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("ROS2 PointCloud2 binding cleanup failed: " + ex.Message);
                    return false;
                }

                return CleanupComplete;
            }

            public void Dispose()
            {
                if (_subscribed && _source != null)
                    _source.PackedPointCloudFrameReady -= OnPackedPointCloudFrameReady;

                _subscribed = false;
                CleanupRos2();
            }

            private bool ShouldSkipZenohBackpressureFrame()
            {
                return _usesZenohRmw
                       && Time.unscaledTimeAsDouble < _zenohBackpressureSuppressUntil;
            }

            private void CleanupRos2()
            {
                var publishersRemoved = true;
                if (_node != null)
                {
                    foreach (var entry in new List<KeyValuePair<string, IPublisher<sensor_msgs.msg.PointCloud2>>>(_publishers))
                    {
                        try
                        {
                            if (!_node.RemovePublisher<sensor_msgs.msg.PointCloud2>(entry.Value))
                            {
                                publishersRemoved = false;
                                continue;
                            }
                            _publishers.Remove(entry.Key);
                        }
                        catch (Exception)
                        {
                            publishersRemoved = false;
                        }
                    }
                }

                if (_node != null && _tfAnchorPublisher != null)
                {
                    try
                    {
                        if (!_node.RemovePublisher<tf2_msgs.msg.TFMessage>(_tfAnchorPublisher))
                        {
                            publishersRemoved = false;
                            return;
                        }
                        _tfAnchorPublisher = null;
                    }
                    catch (Exception)
                    {
                        publishersRemoved = false;
                    }
                }

                if (!publishersRemoved)
                    return;

                if (_node == null)
                {
                    return;
                }

                if (_owner._ros2Unity == null)
                    return;

                try
                {
                    if (!_owner._ros2Unity.TryRemoveNode(_node))
                        return;
                }
                catch (Exception)
                {
                    return;
                }

                _publishers.Clear();
                _disposedPublishers = new ConcurrentQueue<IPublisherBase>();
                _readyLoggedTopics.Clear();
                _tfAnchorPublisher = null;
                _node = null;
            }
        }
    }
}
#endif
