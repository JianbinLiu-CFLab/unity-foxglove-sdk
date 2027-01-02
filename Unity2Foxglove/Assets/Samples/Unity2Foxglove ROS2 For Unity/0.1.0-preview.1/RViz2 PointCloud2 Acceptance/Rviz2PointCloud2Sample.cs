// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Sample
// Purpose: Publishes RViz2 TF and PointCloud2 acceptance topics.

#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))
#pragma warning disable CS0414 // Inspector diagnostic fields are read only when the Windows native ROS2 runtime compiles.
#endif

using System;
using System.IO;
using System.Reflection;
using Unity.FoxgloveSDK.Schemas;
using UnityEngine;
using Unity.FoxgloveSDK.Utilities;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
using ROS2;
#endif

[DisallowMultipleComponent]
[AddComponentMenu("Foxglove/ROS2 For Unity/RViz2 PointCloud2 Smoke")]
public sealed class Rviz2PointCloud2Sample : MonoBehaviour
{
    private const string LogPrefix = "[Rviz2PointCloud2Sample]";
    private const string NodeName = "unity2foxglove_pointcloud2";
    private const string TfTopic = "/tf";
    private const string PointsTopic = "/points";
    private const string FrameMap = "map";
    private const string FrameBaseLink = "base_link";
    private const string FramePointCloudSensor = "point_cloud_sensor";
    private const float DefaultPublishIntervalSeconds = 0.5f;
    private const int DefaultPointCount = 1000;
    private const int DefaultColumns = 50;
    private const float DefaultSpacingMeters = 0.08f;
    private const float DefaultWaveHeightMeters = 0.35f;
    private const float DefaultAnimationSpeed = 1f;

    [Header("Publish")]
    [SerializeField, Min(0.1f)] private float _publishIntervalSeconds = DefaultPublishIntervalSeconds;

    [Header("Consolidated Acceptance")]
    [SerializeField] private bool _publishSharedBaseTf = true;

    [Header("Runtime Evidence")]
    [SerializeField] private string _runtimeRoot = string.Empty;
    [SerializeField] private bool _runtimeRootIsPackage;
    [SerializeField] private bool _assetRuntimePresent;

    [Header("Status")]
    [SerializeField] private string _statusMessage = "Not started.";
    [SerializeField] private int _publishedTfCount;
    [SerializeField] private int _publishedPointCloudCount;
    [SerializeField] private int _pointCount;
    [SerializeField] private uint _pointStep;
    [SerializeField] private uint _rowStep;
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
    private IPublisher<sensor_msgs.msg.PointCloud2> _pointCloudPublisher;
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
        _publishedPointCloudCount = 0;
        _pointCount = 0;
        _pointStep = 0;
        _rowStep = 0;
        _lastError = string.Empty;
        _statusMessage = "Starting RViz2 PointCloud2 smoke.";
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

    private PointCloudFrame CreateSyntheticFrame(ulong unixNs)
    {
        var frame = new PointCloudFrame
        {
            UnixNs = unixNs,
            FrameId = FramePointCloudSensor
        };

        var count = DefaultPointCount;
        var columns = DefaultColumns;
        var rows = Mathf.CeilToInt(count / (float)columns);
        var xOrigin = (columns - 1) * 0.5f;
        var yOrigin = (rows - 1) * 0.5f;
        var phase = Time.unscaledTime * DefaultAnimationSpeed;

        for (var index = 0; index < count; index++)
        {
            var column = index % columns;
            var row = index / columns;
            var xf = (column - xOrigin) * DefaultSpacingMeters;
            var yf = (row - yOrigin) * DefaultSpacingMeters;
            var zf = Mathf.Sin((column * 0.37f) + (row * 0.19f) + phase) * DefaultWaveHeightMeters;
            var point = new PointCloudPoint(xf, yf, zf)
            {
                Intensity = count == 1 ? 1f : index / (float)(count - 1)
            };
            frame.Points.Add(point);
        }

        return frame;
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
                _statusMessage = "ROS2 For Unity is ready for RViz2 PointCloud2 acceptance.";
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
        if (_tfPublisher != null && _pointCloudPublisher != null)
            return;

        if (_node == null)
            _node = _ros2Unity.CreateNode(NodeName);
        if (_tfPublisher == null)
            _tfPublisher = _node.CreatePublisher<tf2_msgs.msg.TFMessage>(TfTopic);
        if (_pointCloudPublisher == null)
            _pointCloudPublisher = _node.CreatePublisher<sensor_msgs.msg.PointCloud2>(PointsTopic);

        if (!_endpointsLogged && _tfPublisher != null && _pointCloudPublisher != null)
        {
            _endpointsLogged = true;
            _statusMessage = "RViz2 PointCloud2 endpoints ready.";
            Debug.Log(LogPrefix + " READY node=" + NodeName + " tf=" + TfTopic + " points=" + PointsTopic);
        }
    }

    private void PublishIfDue()
    {
        if (_tfPublisher == null || _pointCloudPublisher == null)
            return;

        if (Time.unscaledTime < _nextPublishAt)
            return;

        _nextPublishAt = Time.unscaledTime + _publishIntervalSeconds;
        CreateStamp(out var sec, out var nanosec);
        var unixNs = CreateUnixNanoseconds(sec, nanosec);

        try
        {
            var frame = CreateSyntheticFrame(unixNs);
            using var pointCloud = Rviz2PointCloud2MessageBuilder.Build(frame, sec, nanosec);
            using (var tfMessage = CreateTfMessage(sec, nanosec))
                _tfPublisher.Publish(tfMessage);
            _pointCloudPublisher.Publish(pointCloud);
            _pointCount = checked((int)pointCloud.Width);
            _pointStep = pointCloud.Point_step;
            _rowStep = pointCloud.Row_step;
        }
        catch (Exception ex)
        {
            _lastError = ex.GetType().Name + ": " + ex.Message;
            _statusMessage = _lastError;
            Debug.LogWarning(LogPrefix + " publish failed: " + _lastError);
            return;
        }

        _publishedTfCount++;
        _publishedPointCloudCount++;
        _lastError = string.Empty;
        _statusMessage = "Published TF=" + _publishedTfCount + " points=" + _publishedPointCloudCount + ".";

        if (!_firstPublishLogged)
        {
            _firstPublishLogged = true;
            Debug.Log(LogPrefix + " first publish: frames=" + FrameMap + "," + FrameBaseLink + "," + FramePointCloudSensor);
        }
    }

    private tf2_msgs.msg.TFMessage CreateTfMessage(int sec, uint nanosec)
    {
        var sensorTransform = new geometry_msgs.msg.TransformStamped
        {
            Header = CreateHeader(FrameBaseLink, sec, nanosec),
            Child_frame_id = FramePointCloudSensor,
            Transform = new geometry_msgs.msg.Transform
            {
                Translation = new geometry_msgs.msg.Vector3
                {
                    X = 0.4,
                    Y = 0.0,
                    Z = 0.35
                },
                Rotation = IdentityRotation()
            }
        };

        if (!_publishSharedBaseTf)
        {
            return new tf2_msgs.msg.TFMessage
            {
                Transforms = new[]
                {
                    sensorTransform
                }
            };
        }

        return new tf2_msgs.msg.TFMessage
        {
            Transforms = new[]
            {
                new geometry_msgs.msg.TransformStamped
                {
                    Header = CreateHeader(FrameMap, sec, nanosec),
                    Child_frame_id = FrameBaseLink,
                    Transform = new geometry_msgs.msg.Transform
                    {
                        Translation = new geometry_msgs.msg.Vector3
                        {
                            X = 0.0,
                            Y = 0.0,
                            Z = 0.0
                        },
                        Rotation = IdentityRotation()
                    }
                },
                sensorTransform
            }
        };
    }

    private static std_msgs.msg.Header CreateHeader(string frameId, int sec, uint nanosec)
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

    private static geometry_msgs.msg.Quaternion IdentityRotation()
    {
        return new geometry_msgs.msg.Quaternion
        {
            X = 0.0,
            Y = 0.0,
            Z = 0.0,
            W = 1.0
        };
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

    private static ulong CreateUnixNanoseconds(int sec, uint nanosec)
    {
        if (sec < 0)
            throw new ArgumentOutOfRangeException(nameof(sec), "PointCloud2 smoke timestamps require non-negative Unix time.");

        return checked(((ulong)sec * 1000000000UL) + nanosec);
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

        if (_node != null && _pointCloudPublisher != null)
        {
            try
            {
                _node.RemovePublisher<sensor_msgs.msg.PointCloud2>(_pointCloudPublisher);
                _pointCloudPublisher = null;
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                WarnCleanupFailure("point cloud publisher", ex);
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
