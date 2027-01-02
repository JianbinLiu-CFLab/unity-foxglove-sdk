// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Sample
// Purpose: Publishes RViz2 MarkerArray acceptance topics.

#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))
#pragma warning disable CS0414 // Inspector diagnostic fields are read only when the Windows native ROS2 runtime compiles.
#endif

using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using Unity.FoxgloveSDK.Utilities;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
using ROS2;
#endif

[DisallowMultipleComponent]
[AddComponentMenu("Foxglove/ROS2 For Unity/RViz2 MarkerArray Smoke")]
public sealed class Rviz2MarkerArraySample : MonoBehaviour
{
    private const string LogPrefix = "[Rviz2MarkerArraySample]";
    private const string NodeName = "unity2foxglove_markerarray";
    private const string TfTopic = "/tf";
    private const string MarkersTopic = "/markers";
    private const string FrameMap = "map";
    private const string FrameMarkerOrigin = "marker_origin";
    private const string MarkerStableName = "sample_cube";
    private const float DefaultPublishIntervalSeconds = 0.5f;
    private const int DeleteCycleLength = 24;
    private const int DeleteFrame = 20;
    private const int DeleteAllFrame = 21;

    [Header("Publish")]
    [SerializeField, Min(0.1f)] private float _publishIntervalSeconds = DefaultPublishIntervalSeconds;

    [Header("Runtime Evidence")]
    [SerializeField] private string _runtimeRoot = string.Empty;
    [SerializeField] private bool _runtimeRootIsPackage;
    [SerializeField] private bool _assetRuntimePresent;

    [Header("Status")]
    [SerializeField] private string _statusMessage = "Not started.";
    [SerializeField] private int _publishedTfCount;
    [SerializeField] private int _publishedMarkerArrayCount;
    [SerializeField] private int _activeMarkerCount;
    [SerializeField] private int _lastMarkerId;
    [SerializeField] private string _lastAction = string.Empty;
    [SerializeField] private string _lastError = string.Empty;

    private float _nextPublishAt;
    private bool _warnedMissingDefine;
    private bool _runtimeRootLogged;
    private bool _endpointsLogged;
    private bool _firstPublishLogged;
    private bool _readyInitializationBlocked;
    private float _nextReadyRetryTime;
    private bool _postReadyInitializationBlocked;
    private float _nextPostReadyRetryTime;
    private bool _warnedMissingStartExecutor;
    private RunInBackgroundLease _runInBackgroundLease;
    private double _realtimeStartSeconds;
    private long _unixStartSeconds;
    private double _lastStampSeconds;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private ROS2UnityComponent _ros2Unity;
    private ROS2Node _node;
    private IPublisher<tf2_msgs.msg.TFMessage> _tfPublisher;
    private IPublisher<visualization_msgs.msg.MarkerArray> _markerPublisher;
    private MethodInfo _startExecutor;
    private bool _ownsRos2UnityComponent;
    private bool _executorStarted;
#endif

    private void OnEnable()
    {
        _runInBackgroundLease?.Release();
        _runInBackgroundLease = RunInBackgroundLease.Acquire(
            () => Application.runInBackground,
            value => Application.runInBackground = value);
        _nextPublishAt = 0f;
        _publishedTfCount = 0;
        _publishedMarkerArrayCount = 0;
        _activeMarkerCount = 0;
        _lastMarkerId = Rviz2MarkerArrayMessageBuilder.CreateDeterministicId(MarkerStableName);
        _lastAction = string.Empty;
        _lastError = string.Empty;
        _statusMessage = "Starting RViz2 MarkerArray smoke.";
        _runtimeRoot = string.Empty;
        _runtimeRootIsPackage = false;
        _assetRuntimePresent = false;
        _runtimeRootLogged = false;
        _endpointsLogged = false;
        _firstPublishLogged = false;
        _readyInitializationBlocked = false;
        _nextReadyRetryTime = 0f;
        _postReadyInitializationBlocked = false;
        _nextPostReadyRetryTime = 0f;
        _warnedMissingStartExecutor = false;
        _unixStartSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _realtimeStartSeconds = RealtimeSeconds();
        _lastStampSeconds = 0d;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        EnsureRos2UnityComponent();
#else
        WarnMissingDefine();
#endif
    }

    private void Update()
    {
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        LogRuntimeRootOnce();
        if (!TryEnsureReady())
            return;

        if (!TryEnsurePostReadySetup())
            return;
        PublishIfDue();
#else
        WarnMissingDefine();
#endif
    }

    private void OnDisable()
    {
        if (_runInBackgroundLease != null)
        {
            _runInBackgroundLease.Release();
            _runInBackgroundLease = null;
        }
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        CleanupRuntime();
#endif
    }

    private void OnDestroy()
    {
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        CleanupRuntime();
#endif
    }

    private void OnValidate()
    {
        _publishIntervalSeconds = Mathf.Max(0.1f, _publishIntervalSeconds);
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

        _startExecutor = typeof(ROS2UnityComponent).GetMethod(
            "StartExecutor",
            BindingFlags.Instance | BindingFlags.NonPublic);
    }

    private bool TryEnsureReady()
    {
        if (_readyInitializationBlocked && Time.time < _nextReadyRetryTime)
            return false;

        _readyInitializationBlocked = false;
        try
        {
            EnsureRos2UnityComponent();
            if (_ros2Unity != null && _ros2Unity.Ok())
            {
                _statusMessage = "ROS2 For Unity is ready for RViz2 MarkerArray acceptance.";
                _lastError = string.Empty;
                return true;
            }

            _statusMessage = "Waiting for ROS2 For Unity runtime.";
            return false;
        }
        catch (Exception ex)
        {
            _readyInitializationBlocked = true;
            _nextReadyRetryTime = Time.time + 5f;
            _lastError = ex.GetType().Name + ": " + ex.Message;
            _statusMessage = _lastError;
            Debug.LogWarning(LogPrefix + " ROS2 For Unity initialization failed: " + _lastError);
            return false;
        }
    }

    private bool TryEnsurePostReadySetup()
    {
        if (_postReadyInitializationBlocked && Time.time < _nextPostReadyRetryTime)
            return false;

        _postReadyInitializationBlocked = false;
        try
        {
            EnsureExecutorStarted();
            EnsureEndpoints();
            return true;
        }
        catch (Exception ex)
        {
            _postReadyInitializationBlocked = true;
            _nextPostReadyRetryTime = Time.time + 5f;
            _lastError = ex.GetType().Name + ": " + ex.Message;
            _statusMessage = _lastError;
            Debug.LogWarning(LogPrefix + " ROS2 For Unity endpoint setup failed: " + _lastError);
            return false;
        }
    }

    private void EnsureExecutorStarted()
    {
        if (_executorStarted)
            return;

        if (_startExecutor == null)
        {
            if (!_warnedMissingStartExecutor)
            {
                _warnedMissingStartExecutor = true;
                Debug.LogWarning(LogPrefix + " StartExecutor reflection hook was not found; continuing without explicit executor start.");
            }

            _executorStarted = true;
            return;
        }

        _startExecutor.Invoke(_ros2Unity, null);
        _executorStarted = true;
    }

    private void EnsureEndpoints()
    {
        if (_tfPublisher != null && _markerPublisher != null)
            return;

        if (_node == null)
            _node = _ros2Unity.CreateNode(NodeName);
        if (_tfPublisher == null)
            _tfPublisher = _node.CreatePublisher<tf2_msgs.msg.TFMessage>(TfTopic);
        if (_markerPublisher == null)
            _markerPublisher = _node.CreatePublisher<visualization_msgs.msg.MarkerArray>(MarkersTopic);

        if (!_endpointsLogged && _tfPublisher != null && _markerPublisher != null)
        {
            _endpointsLogged = true;
            _statusMessage = "RViz2 MarkerArray endpoints ready.";
            Debug.Log(LogPrefix + " READY node=" + NodeName + " tf=" + TfTopic + " markers=" + MarkersTopic);
        }
    }

    private void PublishIfDue()
    {
        if (_tfPublisher == null || _markerPublisher == null)
            return;

        if (Time.unscaledTime < _nextPublishAt)
            return;

        _nextPublishAt = Time.unscaledTime + _publishIntervalSeconds;
        CreateStamp(out var sec, out var nanosec);

        try
        {
            using (var tfMessage = CreateTfMessage(sec, nanosec))
                _tfPublisher.Publish(tfMessage);
            using (var markerArray = CreateMarkerArray(sec, nanosec))
                _markerPublisher.Publish(markerArray);
        }
        catch (Exception ex)
        {
            _lastError = ex.GetType().Name + ": " + ex.Message;
            _statusMessage = _lastError;
            Debug.LogWarning(LogPrefix + " publish failed: " + _lastError);
            return;
        }

        _publishedTfCount++;
        _publishedMarkerArrayCount++;
        _lastError = string.Empty;
        _statusMessage = "Published TF=" + _publishedTfCount
            + " markers=" + _publishedMarkerArrayCount
            + " active=" + _activeMarkerCount
            + " action=" + _lastAction + ".";

        if (!_firstPublishLogged)
        {
            _firstPublishLogged = true;
            Debug.Log(LogPrefix + " first publish: frame=map tf=" + TfTopic + " topic=" + MarkersTopic + " ns=" + Rviz2MarkerArrayMessageBuilder.DefaultNamespace);
        }
    }

    private tf2_msgs.msg.TFMessage CreateTfMessage(int sec, uint nanosec)
    {
        return new tf2_msgs.msg.TFMessage
        {
            Transforms = new[]
            {
                new geometry_msgs.msg.TransformStamped
                {
                    Header = CreateTfHeader(FrameMap, sec, nanosec),
                    Child_frame_id = FrameMarkerOrigin,
                    Transform = new geometry_msgs.msg.Transform
                    {
                        Translation = new geometry_msgs.msg.Vector3
                        {
                            X = 0.0,
                            Y = 0.0,
                            Z = 0.0
                        },
                        Rotation = new geometry_msgs.msg.Quaternion
                        {
                            X = 0.0,
                            Y = 0.0,
                            Z = 0.0,
                            W = 1.0
                        }
                    }
                }
            }
        };
    }

    private visualization_msgs.msg.MarkerArray CreateMarkerArray(int sec, uint nanosec)
    {
        var cycle = _publishedMarkerArrayCount % DeleteCycleLength;
        if (cycle == DeleteFrame)
        {
            _activeMarkerCount = 0;
            _lastAction = "DELETE";
            return Rviz2MarkerArrayMessageBuilder.BuildDelete(MarkerStableName, sec, nanosec);
        }

        if (cycle == DeleteAllFrame)
        {
            _activeMarkerCount = 0;
            _lastAction = "DELETEALL";
            return Rviz2MarkerArrayMessageBuilder.BuildDeleteAll(sec, nanosec);
        }

        var phase = Time.unscaledTime;
        var x = Mathf.Sin(phase * 0.7f) * 1.2f;
        var y = Mathf.Cos(phase * 0.5f) * 0.8f;
        var z = 0.5f + Mathf.Sin(phase * 1.3f) * 0.25f;
        var size = 0.35f + (Mathf.Sin(phase * 0.9f) + 1f) * 0.08f;
        var color = Color.HSVToRGB(Mathf.Repeat(phase * 0.08f, 1f), 0.85f, 1f);
        color.a = 0.9f;

        _activeMarkerCount = 1;
        _lastAction = "ADD";
        return Rviz2MarkerArrayMessageBuilder.BuildAddOrModify(
            MarkerStableName,
            new Vector3(x, y, z),
            new Vector3(size, size, size),
            color,
            sec,
            nanosec);
    }

    private void CreateStamp(out int sec, out uint nanosec)
    {
        var elapsed = Math.Max(0d, RealtimeSeconds() - _realtimeStartSeconds);
        var totalSeconds = _unixStartSeconds + elapsed;
        if (totalSeconds <= _lastStampSeconds)
            totalSeconds = _lastStampSeconds + 0.000001d;
        _lastStampSeconds = totalSeconds;

        // ROS2 Time.sec is int32, so wall-clock stamps inherit the protocol Y2038 limit.
        sec = (int)Math.Floor(totalSeconds);
        var fractional = totalSeconds - sec;
        var nanos = (uint)Math.Round(fractional * 1000000000d);
        if (nanos >= 1000000000u)
        {
            sec++;
            nanos -= 1000000000u;
        }

        nanosec = nanos;
    }

    private void LogRuntimeRootOnce()
    {
        if (_runtimeRootLogged)
            return;

        _runtimeRootLogged = true;
        _runtimeRoot = ResolveRuntimeRoot();
        _runtimeRootIsPackage = IsPackageRuntimeRoot(_runtimeRoot);
        _assetRuntimePresent = Directory.Exists(Path.Combine(Application.dataPath, "Ros2ForUnity"));
        Debug.Log(LogPrefix + " RUNTIME_ROOT=" + _runtimeRoot);
        Debug.Log(LogPrefix + " RUNTIME_ROOT_IS_PACKAGE=" + _runtimeRootIsPackage);
        Debug.Log(LogPrefix + " ASSET_RUNTIME_PRESENT=" + _assetRuntimePresent);
    }

    private static string ResolveRuntimeRoot()
    {
        var type = typeof(ROS2UnityComponent).Assembly.GetType("ROS2.ROS2ForUnity");
        var method = type?.GetMethod(
            "GetRos2ForUnityPath",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        return method?.Invoke(null, null) as string ?? string.Empty;
    }

    private void CleanupRuntime()
    {
        var cleanupFailed = false;
        if (_node != null && _tfPublisher != null)
        {
            try
            {
                _node.RemovePublisher<tf2_msgs.msg.TFMessage>(_tfPublisher);
                _tfPublisher = null;
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                WarnCleanupFailure("tf publisher", ex);
            }
        }

        if (_node != null && _markerPublisher != null)
        {
            try
            {
                _node.RemovePublisher<visualization_msgs.msg.MarkerArray>(_markerPublisher);
                _markerPublisher = null;
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                WarnCleanupFailure("marker publisher", ex);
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
                WarnCleanupFailure("node", ex);
            }
        }

        if (cleanupFailed)
            return;

        if (_ownsRos2UnityComponent && _ros2Unity != null)
            Destroy(_ros2Unity);
        _ros2Unity = null;
        _ownsRos2UnityComponent = false;
        _executorStarted = false;
        _readyInitializationBlocked = false;
        _postReadyInitializationBlocked = false;
        _warnedMissingStartExecutor = false;
    }

    private static void WarnCleanupFailure(string resource, Exception ex)
    {
        Debug.LogWarning(LogPrefix + " cleanup failed for " + resource + ": " + ex.GetType().Name + ": " + ex.Message);
    }

    private static std_msgs.msg.Header CreateTfHeader(string frameId, int sec, uint nanosec)
    {
        return new std_msgs.msg.Header
        {
            Stamp = new builtin_interfaces.msg.Time
            {
                Sec = sec,
                Nanosec = nanosec
            },
            Frame_id = frameId
        };
    }
#endif

    private static bool IsPackageRuntimeRoot(string path)
    {
        var normalized = NormalizePath(path);
        return normalized.Contains("/dev.terun.ros2.runtime.")
               && normalized.Contains("/runtime/ros2forunity")
               && !normalized.Contains("/unity2foxglove/assets/ros2forunity");
    }

    private static string NormalizePath(string path)
    {
        return (path ?? string.Empty).Replace('\\', '/').ToLowerInvariant();
    }

    private static double RealtimeSeconds()
    {
        return Time.realtimeSinceStartupAsDouble;
    }
}
