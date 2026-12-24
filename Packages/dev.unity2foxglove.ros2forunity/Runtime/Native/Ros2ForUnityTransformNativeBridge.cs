// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Product bridge from FrameTransform publishers to ROS2 For Unity DDS.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    [DefaultExecutionOrder(-440)]
    internal sealed class Ros2ForUnityTransformNativeBridge : MonoBehaviour
    {
        private const string BridgeObjectName = "Unity2Foxglove R2FU Transform Native Bridge";
        private const string TfTopic = "/tf";
        private const int MaxNodeCreateAttempts = 4;
        private const int WarningIntervalFrames = 240;

        private static Ros2ForUnityTransformNativeBridge _instance;

        private readonly Dictionary<int, Binding> _bindings = new Dictionary<int, Binding>();
        private readonly HashSet<int> _seen = new HashSet<int>();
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

            var existing = FindFirstObjectByType<Ros2ForUnityTransformNativeBridge>();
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
            _instance = bridgeObject.AddComponent<Ros2ForUnityTransformNativeBridge>();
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

        private void OnApplicationQuit()
        {
            BeginShutdown();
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
            var publishers = FindObjectsByType<FoxgloveTransformPublisher>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            foreach (var publisher in publishers)
            {
                if (!IsEligible(publisher))
                    continue;

                var instanceId = publisher.GetInstanceID();
                _seen.Add(instanceId);
                if (_bindings.TryGetValue(instanceId, out var existing))
                {
                    if (existing.IsActive)
                        continue;
                    // The binding was disposed, but its native cleanup has not succeeded yet.
                    if (!existing.TryDispose())
                        continue;
                    _bindings.Remove(instanceId);
                }

                var binding = new Binding(this, publisher);
                binding.Subscribe();
                _bindings.Add(instanceId, binding);
            }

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

        private static bool IsEligible(FoxgloveTransformPublisher publisher)
            => publisher != null
               && publisher.isActiveAndEnabled;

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
                        RecordRos2Failure("ROS2 For Unity runtime is not ready; Transform Native DDS output is paused.");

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

        private static string BuildNodeName(FoxgloveTransformPublisher source, int attempt)
        {
            var suffix = unchecked((uint)source.GetInstanceID()).ToString("x8");
            var name = "u2f_transform_native_" + suffix;
            return attempt == 0 ? name : name + "_" + attempt;
        }

        private sealed class Binding : IDisposable
        {
            private static bool _warnedTimestampClamp;

            private readonly Ros2ForUnityTransformNativeBridge _owner;
            private readonly FoxgloveTransformPublisher _source;
            private readonly tf2_msgs.msg.TFMessage _tfMessage = CreateTfMessage();
            private ROS2Node _node;
            private IPublisher<tf2_msgs.msg.TFMessage> _publisher;
            private bool _subscribed;
            private bool _warnedPublishFailure;
            private bool _readyLogged;
            private int _publishFailureCount;

            public Binding(Ros2ForUnityTransformNativeBridge owner, FoxgloveTransformPublisher source)
            {
                _owner = owner;
                _source = source;
            }

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            private static void ResetStatics()
            {
                _warnedTimestampClamp = false;
            }

            public void Subscribe()
            {
                if (_subscribed || _source == null)
                    return;

                _source.FrameTransformReady += OnFrameTransformReady;
                _subscribed = true;
            }

            public bool IsStillEligible()
                => IsEligible(_source);

            internal bool IsActive => _subscribed;

            internal bool CleanupComplete
                => _node == null && _publisher == null;

            internal bool TryDispose()
            {
                try
                {
                    Dispose();
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("ROS2 Transform binding cleanup failed: " + ex.Message);
                    return false;
                }

                return CleanupComplete;
            }

            public void Dispose()
            {
                if (_subscribed && _source != null)
                    _source.FrameTransformReady -= OnFrameTransformReady;

                _subscribed = false;
                CleanupRos2();
            }

            private void OnFrameTransformReady(FrameTransformMessage frame)
            {
                if (frame == null || !Ros2NativeOutputPolicy.Enabled || _owner.IsShuttingDown)
                    return;

                if (!IsValidFrame(frame))
                    return;

                if (!_owner.TryGetRos2Unity(out var ros2Unity))
                    return;

                if (!TryEnsurePublisher(ros2Unity))
                    return;

                try
                {
                    PopulateTfMessage(_tfMessage, frame);
                    _publisher.Publish(_tfMessage);
                    _warnedPublishFailure = false;
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("ROS2 Transform publish failed for " + DescribeFrame(frame) + ": " + ex.Message);
                }
            }

            private bool TryEnsurePublisher(ROS2UnityComponent ros2Unity)
            {
                if (_owner.IsShuttingDown)
                    return false;

                if (_node != null && _publisher != null)
                    return true;

                if (_node != null || _publisher != null)
                {
                    CleanupRos2();
                    if (!CleanupComplete)
                        return false;
                }

                Exception lastException = null;
                for (var attempt = 0; attempt < MaxNodeCreateAttempts; attempt++)
                {
                    try
                    {
                        _node = ros2Unity.CreateNode(BuildNodeName(_source, attempt));
                        _publisher = _node.CreatePublisher<tf2_msgs.msg.TFMessage>(TfTopic);
                        _warnedPublishFailure = false;
                        LogReadyOnce();
                        return true;
                    }
                    catch (Exception ex)
                    {
                        lastException = ex;
                        CleanupRos2();

                        if (!CleanupComplete)
                            return false;

                        if (_owner.IsShuttingDown)
                            return false;
                    }
                }

                RecordPublishFailure(
                    "Unable to create ROS2 Transform publisher for " + TfTopic + ": "
                    + (lastException == null ? "unknown failure" : lastException.Message));
                return false;
            }

            private void LogReadyOnce()
            {
                if (_readyLogged)
                    return;

                _readyLogged = true;
                Debug.LogFormat(
                    LogType.Log,
                    LogOption.NoStacktrace,
                    _source,
                    "[Foxglove][R2FU] Transform DDS ready: topic={0} source={1}.",
                    new object[]
                    {
                        TfTopic,
                        _source == null ? "unknown" : _source.Topic
                    });
            }

            private static bool IsValidFrame(FrameTransformMessage frame)
            {
                return frame != null
                       && !string.IsNullOrWhiteSpace(frame.ParentFrameId)
                       && !string.IsNullOrWhiteSpace(frame.ChildFrameId)
                       && !string.Equals(frame.ParentFrameId, frame.ChildFrameId, StringComparison.Ordinal);
            }

            private static tf2_msgs.msg.TFMessage CreateTfMessage()
            {
                return new tf2_msgs.msg.TFMessage
                {
                    Transforms = new[]
                    {
                        new geometry_msgs.msg.TransformStamped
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
                        }
                    }
                };
            }

            private static void PopulateTfMessage(tf2_msgs.msg.TFMessage message, FrameTransformMessage frame)
            {
                var timestamp = frame.Timestamp;
                var sec = timestamp == null ? 0UL : timestamp.Sec;
                var nsec = timestamp == null ? 0U : timestamp.Nsec;
                var translation = frame.Translation;
                var rotation = frame.Rotation;

                var transform = message.Transforms[0];
                transform.Header.Stamp.Sec = ClampRosTimeSeconds(sec);
                transform.Header.Stamp.Nanosec = Ros2ForUnityRosTime.ClampNanoseconds(sec, nsec);
                transform.Header.Frame_id = frame.ParentFrameId;
                transform.Child_frame_id = frame.ChildFrameId;
                transform.Transform.Translation.X = translation == null ? 0.0 : translation.X;
                transform.Transform.Translation.Y = translation == null ? 0.0 : translation.Y;
                transform.Transform.Translation.Z = translation == null ? 0.0 : translation.Z;
                transform.Transform.Rotation.X = rotation == null ? 0.0 : rotation.X;
                transform.Transform.Rotation.Y = rotation == null ? 0.0 : rotation.Y;
                transform.Transform.Rotation.Z = rotation == null ? 0.0 : rotation.Z;
                transform.Transform.Rotation.W = rotation == null ? 1.0 : rotation.W;
            }

            private static int ClampRosTimeSeconds(ulong seconds)
            {
                if (seconds <= int.MaxValue)
                    return (int)seconds;

                if (!_warnedTimestampClamp)
                {
                    _warnedTimestampClamp = true;
                    Debug.LogWarning(
                        "[Foxglove][R2FU] Transform timestamp seconds exceeded ROS2 builtin_interfaces/Time int32 range; clamping to int.MaxValue.");
                }

                return int.MaxValue;
            }

            private static string DescribeFrame(FrameTransformMessage frame)
                => frame == null
                    ? "unknown"
                    : frame.ParentFrameId + "->" + frame.ChildFrameId;

            private void RecordPublishFailure(string message)
            {
                _publishFailureCount++;
                if (_warnedPublishFailure && _publishFailureCount % WarningIntervalFrames != 0)
                    return;

                _warnedPublishFailure = true;
                Debug.LogWarning("[Foxglove][R2FU] " + message);
            }

            private void CleanupRos2()
            {
                if (_publisher != null)
                {
                    if (_node == null)
                    {
                        return;
                    }
                    else
                    {
                        try
                        {
                            if (!_node.RemovePublisher<tf2_msgs.msg.TFMessage>(_publisher))
                                return;
                            _publisher = null;
                        }
                        catch (Exception ex)
                        {
                            if (!_owner.IsShuttingDown)
                                Debug.LogWarning("[Foxglove][R2FU] Transform publisher cleanup failed: " + ex.Message);
                            return;
                        }
                    }
                }

                if (_node == null)
                    return;

                if (_owner._ros2Unity == null)
                    return;

                try
                {
                    if (!_owner._ros2Unity.TryRemoveNode(_node))
                        return;
                }
                catch (Exception ex)
                {
                    if (!_owner.IsShuttingDown)
                        Debug.LogWarning("[Foxglove][R2FU] Transform node cleanup failed: " + ex.Message);
                    return;
                }

                _node = null;
            }

        }
    }
}
#endif
