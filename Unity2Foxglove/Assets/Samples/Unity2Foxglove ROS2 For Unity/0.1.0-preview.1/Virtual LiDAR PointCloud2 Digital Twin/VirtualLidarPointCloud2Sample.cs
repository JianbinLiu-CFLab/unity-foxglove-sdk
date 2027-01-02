// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Samples/Virtual LiDAR PointCloud2 Digital Twin
// Purpose: Publishes prepared PointCloud2 native frames as a diagnostic mirror via ROS2 For Unity.
// All ROS2 references are guarded by #if UNITY2FOXGLOVE_ROS2_FOR_UNITY.

#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))
#pragma warning disable CS0414 // Inspector diagnostic fields are read only when the Windows native ROS2 runtime compiles.
#endif

using System;
using Stopwatch = System.Diagnostics.Stopwatch;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using UnityEngine;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
using ROS2;
using Unity2Foxglove.Ros2ForUnity.Native;
#endif

[DisallowMultipleComponent]
[AddComponentMenu("Foxglove/ROS2 For Unity/Virtual LiDAR PointCloud2 Native")]
public sealed class VirtualLidarPointCloud2Sample : MonoBehaviour
{
    private const string LogPrefix = "[VirtualLidarPointCloud2Sample]";
    private const string EvidenceRole = "diagnostic-mirror";
    private const float ResolveRetrySeconds = 1f;
    private const int MaxNodeCreateAttempts = 8;

    [Header("ROS2")]
    [SerializeField] private string _nodeName = "virtual_lidar";
    [SerializeField] private string _topic = "/diagnostics/virtual_lidar/points";
    [SerializeField] private string _fallbackFrameId = "os_lidar";
    [SerializeField, Min(0.016f)] private float _publishIntervalSeconds = 0.1f;
    [SerializeField] private bool _copyDataBeforePublish;

    [Header("Source")]
    [SerializeField] private VirtualLidar _virtualLidar;
    [SerializeField] private FoxglovePointCloudPublisher _pointCloudPublisher;

    [Header("Status")]
    [SerializeField] private string _statusMessage = "Not started.";
    [SerializeField] private string _lastError = string.Empty;
    [SerializeField] private string _effectiveNodeName = string.Empty;
    [SerializeField] private int _publishedPointCloudCount;
    [SerializeField] private int _droppedFrameCount;
    [SerializeField] private int _validPointCount;
    [SerializeField] private int _payloadBytes;
    [SerializeField] private uint _pointStep;
    [SerializeField] private uint _rowStep;
    [SerializeField] private double _lastPublishCallMs;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private ROS2UnityComponent _ros2Unity;
    private ROS2Node _node;
    private IPublisher<sensor_msgs.msg.PointCloud2> _publisher;
    private bool _ownsRos2UnityComponent;
#endif

    private float _nextPublishAt;
    private float _nextResolveAt;
    private bool _subscribed;
    private bool _warnedMissingDefine;
    private bool _warnedMissingPublisher;
    private bool _warnedRos2SetupFailure;
    private bool _endpointsLogged;

    private void OnEnable()
    {
        ResetStatus();
        ResolveComponents();
        SubscribeToNativeFrames();

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        EnsureRos2UnityComponent();
#else
        WarnMissingDefine();
#endif
    }

    private void Update()
    {
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        TryResolveAndSubscribe();
#else
        WarnMissingDefine();
#endif
    }

    private void OnDisable()
    {
        UnsubscribeFromNativeFrames();
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        CleanupRuntime();
#endif
    }

    private void OnDestroy()
    {
        UnsubscribeFromNativeFrames();
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        CleanupRuntime();
#endif
    }

    private void OnValidate()
    {
        _publishIntervalSeconds = Mathf.Max(0.016f, _publishIntervalSeconds);
    }

    private void ResetStatus()
    {
        _nextPublishAt = 0f;
        _nextResolveAt = 0f;
        _statusMessage = "Waiting for PointCloud2 Native frames (diagnostic mirror).";
        _lastError = string.Empty;
        _publishedPointCloudCount = 0;
        _droppedFrameCount = 0;
        _validPointCount = 0;
        _payloadBytes = 0;
        _pointStep = 0;
        _rowStep = 0;
        _lastPublishCallMs = 0d;
        _effectiveNodeName = string.Empty;
        _endpointsLogged = false;
        _warnedMissingPublisher = false;
        _warnedRos2SetupFailure = false;
    }

    private void ResolveComponents()
    {
        if (_virtualLidar == null)
            _virtualLidar = GetComponentInChildren<VirtualLidar>();
        if (_virtualLidar == null)
            _virtualLidar = FindFirstObjectByType<VirtualLidar>();

        if (_pointCloudPublisher == null)
            _pointCloudPublisher = GetComponent<FoxglovePointCloudPublisher>();
        if (_pointCloudPublisher == null)
            _pointCloudPublisher = GetComponentInParent<FoxglovePointCloudPublisher>();
        if (_pointCloudPublisher == null)
            _pointCloudPublisher = GetComponentInChildren<FoxglovePointCloudPublisher>();
        if (_pointCloudPublisher == null && _virtualLidar != null)
            _pointCloudPublisher = _virtualLidar.GetComponent<FoxglovePointCloudPublisher>();
        if (_pointCloudPublisher == null && _virtualLidar != null)
            _pointCloudPublisher = _virtualLidar.GetComponentInChildren<FoxglovePointCloudPublisher>();
        if (_pointCloudPublisher == null && _virtualLidar != null)
            _pointCloudPublisher = _virtualLidar.GetComponentInParent<FoxglovePointCloudPublisher>();
        if (_pointCloudPublisher == null)
            _pointCloudPublisher = FindFirstObjectByType<FoxglovePointCloudPublisher>();
    }

    private void TryResolveAndSubscribe()
    {
        if (_subscribed)
            return;

        if (Time.unscaledTime < _nextResolveAt)
            return;

        _nextResolveAt = Time.unscaledTime + ResolveRetrySeconds;
        ResolveComponents();
        SubscribeToNativeFrames();
    }

    private void SubscribeToNativeFrames()
    {
        if (_pointCloudPublisher == null)
        {
            _lastError = "Assign a FoxglovePointCloudPublisher configured for PointCloud2 Native.";
            _statusMessage = _lastError;
            if (!_warnedMissingPublisher)
            {
                _warnedMissingPublisher = true;
                Debug.LogWarning(LogPrefix + " " + _lastError);
            }

            return;
        }

        if (_subscribed)
            return;

        _pointCloudPublisher.PackedPointCloudFrameReady += OnPackedPointCloudFrameReady;
        _subscribed = true;
        _warnedMissingPublisher = false;
        _statusMessage = "Subscribed to PointCloud2 Native frames.";
    }

    private void UnsubscribeFromNativeFrames()
    {
        if (!_subscribed)
            return;

        if (_pointCloudPublisher != null)
            _pointCloudPublisher.PackedPointCloudFrameReady -= OnPackedPointCloudFrameReady;

        _subscribed = false;
    }

    private void OnPackedPointCloudFrameReady(PackedPointCloudFrame frame)
    {
        if (frame == null)
            return;

        if (Time.unscaledTime < _nextPublishAt)
        {
            _droppedFrameCount++;
            return;
        }

        _nextPublishAt = Time.unscaledTime + _publishIntervalSeconds;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        if (!TryEnsureRos2Ready())
        {
            _droppedFrameCount++;
            return;
        }

        try
        {
            var childFrame = string.IsNullOrWhiteSpace(frame.FrameId) ? _fallbackFrameId : frame.FrameId;
            var sec = (int)(frame.UnixNs / 1_000_000_000UL);
            var nsec = (uint)(frame.UnixNs % 1_000_000_000UL);
            using var message = VirtualLidarPointCloud2MessageBuilder.Build(frame, _copyDataBeforePublish);
            var publishStart = Stopwatch.GetTimestamp();
            _publisher.Publish(message);
            _lastPublishCallMs = (Stopwatch.GetTimestamp() - publishStart) * 1000d / Stopwatch.Frequency;

            _publishedPointCloudCount++;
            _validPointCount = frame.ValidCount;
            _payloadBytes = frame.Data.Length;
            _pointStep = frame.PointStep;
            _rowStep = frame.RowStep;
            _lastError = string.Empty;
            _warnedRos2SetupFailure = false;
            _statusMessage = "Published " + _publishedPointCloudCount + " PointCloud2 native frame(s).";
        }
        catch (Exception ex)
        {
            _droppedFrameCount++;
            RecordRos2SetupFailure("ROS2 PointCloud2 publish failed: " + ex.Message);
        }
#else
        _droppedFrameCount++;
        WarnMissingDefine();
#endif
    }

    private void WarnMissingDefine()
    {
        _lastError = "Import ROS2 For Unity and add UNITY2FOXGLOVE_ROS2_FOR_UNITY before running this sample.";
        _statusMessage = _lastError;
        if (_warnedMissingDefine)
            return;

        _warnedMissingDefine = true;
        Debug.LogWarning(LogPrefix + " " + _statusMessage);
    }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private void EnsureRos2UnityComponent()
    {
        if (_ros2Unity != null)
            return;

        _ros2Unity = GetComponent<ROS2UnityComponent>();
        if (_ros2Unity == null)
        {
            _ros2Unity = gameObject.AddComponent<ROS2UnityComponent>();
            _ownsRos2UnityComponent = true;
        }
    }

    private bool TryEnsureRos2Ready()
    {
        if (!Ros2NativeOutputPolicy.Enabled)
        {
            _statusMessage = "ROS2 Native output is disabled in FoxgloveManager.";
            return false;
        }

        EnsureRos2UnityComponent();
        if (_ros2Unity == null || !_ros2Unity.Ok())
        {
            _statusMessage = "Waiting for ROS2 For Unity runtime.";
            return false;
        }

        if (_node == null && !TryCreateRos2Node())
            return false;

        if ((_publisher == null) && !TryCreateRos2Publishers())
            return false;

        if (!_endpointsLogged)
        {
            _endpointsLogged = true;
            Debug.Log(LogPrefix + " role=" + EvidenceRole + " publishing " + _topic + " as sensor_msgs/msg/PointCloud2 from node " + _effectiveNodeName);
        }

        return _publisher != null;
    }

    private bool TryCreateRos2Node()
    {
        var runtimeNodeName = BuildRuntimeNodeName(_nodeName, GetInstanceID());
        Exception lastException = null;
        for (var attempt = 0; attempt < MaxNodeCreateAttempts; attempt++)
        {
            var candidate = attempt == 0 ? runtimeNodeName : runtimeNodeName + "_" + attempt;
            try
            {
                _node = _ros2Unity.CreateNode(candidate);
                _effectiveNodeName = candidate;
                _warnedRos2SetupFailure = false;
                _lastError = string.Empty;
                return true;
            }
            catch (InvalidOperationException ex)
            {
                lastException = ex;
            }
            catch (Exception ex)
            {
                lastException = ex;
                break;
            }
        }

        RecordRos2SetupFailure("Unable to create ROS2 node '" + runtimeNodeName + "': " + lastException?.Message);
        return false;
    }

    private bool TryCreateRos2Publishers()
    {
        try
        {
            if (_publisher == null)
                _publisher = _node.CreateSensorPublisher<sensor_msgs.msg.PointCloud2>(_topic);

            _warnedRos2SetupFailure = false;
            _lastError = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            RecordRos2SetupFailure("Unable to create ROS2 PointCloud2 publishers: " + ex.Message);
            return false;
        }
    }

    private void RecordRos2SetupFailure(string message)
    {
        _lastError = message;
        _statusMessage = message;
        if (_warnedRos2SetupFailure)
            return;

        _warnedRos2SetupFailure = true;
        Debug.LogWarning(LogPrefix + " " + message);
    }

    private static string BuildRuntimeNodeName(string configuredName, int instanceId)
    {
        var sanitized = SanitizeRosNodeName(configuredName);
        var suffix = unchecked((uint)instanceId).ToString("x8");
        return sanitized + "_" + suffix;
    }

    private static string SanitizeRosNodeName(string configuredName)
    {
        var raw = string.IsNullOrWhiteSpace(configuredName)
            ? "virtual_lidar"
            : configuredName.Trim();
        var chars = raw.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (!IsRosNodeNameCharacter(chars[i]))
                chars[i] = '_';
        }

        var sanitized = new string(chars).Trim('_');
        if (sanitized.Length == 0)
            sanitized = "virtual_lidar";
        if (!IsRosNodeNameStart(sanitized[0]))
            sanitized = "_" + sanitized;
        if (sanitized.Length > 180)
            sanitized = sanitized.Substring(0, 180).TrimEnd('_');
        return sanitized.Length == 0 ? "virtual_lidar" : sanitized;
    }

    private static bool IsRosNodeNameStart(char c)
    {
        return c == '_' || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
    }

    private static bool IsRosNodeNameCharacter(char c)
    {
        return IsRosNodeNameStart(c) || (c >= '0' && c <= '9');
    }

    private void CleanupRuntime()
    {
        var cleanupFailed = false;
        if (_node != null && _publisher != null)
        {
            try
            {
                _node.RemovePublisher<sensor_msgs.msg.PointCloud2>(_publisher);
                _publisher = null;
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                RecordCleanupFailure("removing PointCloud2 publisher", ex);
            }
        }

        if (!cleanupFailed && _ros2Unity != null && _node != null)
        {
            try
            {
                _ros2Unity.RemoveNode(_node);
                _node = null;
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                RecordCleanupFailure("removing ROS2 node", ex);
            }
        }

        if (cleanupFailed)
            return;

        _effectiveNodeName = string.Empty;
        if (_ownsRos2UnityComponent && _ros2Unity != null)
            Destroy(_ros2Unity);
        _ros2Unity = null;
        _ownsRos2UnityComponent = false;
    }

    private void RecordCleanupFailure(string operation, Exception ex)
    {
        var message = "ROS2 cleanup failed while " + operation + ": " + ex.Message;
        _lastError = message;
        _statusMessage = message;
        Debug.LogWarning(LogPrefix + " " + message);
    }
#endif
}
