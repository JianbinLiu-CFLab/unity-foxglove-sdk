// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Sample
// Purpose: Coordinates standard ROS2 message sample publishers.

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
[AddComponentMenu("Foxglove/ROS2 For Unity/Standard Messages Smoke")]
public sealed class Ros2StandardMessagesSample : MonoBehaviour
{
    private const string LogPrefix = "[Ros2StandardMessagesSample]";
    private const string NodeName = "unity2foxglove_standard_messages";
    private const float DefaultPublishIntervalSeconds = 0.5f;

    [Header("Topics")]
    [SerializeField] private string _cameraInfoTopic = "/camera/camera_info";
    [SerializeField] private string _imageTopic = "/camera/image_raw";
    [SerializeField] private string _imuTopic = "/imu/data";
    [SerializeField] private string _odometryTopic = "/odom";
    [SerializeField] private string _poseTopic = "/pose";
    [SerializeField] private string _navSatFixTopic = "/fix";

    [Header("Sources")]
    [SerializeField] private bool _publishCamera = true;
    [SerializeField] private bool _publishImu = true;
    [SerializeField] private bool _publishOdometry = true;
    [SerializeField] private bool _publishPose = true;
    [SerializeField] private bool _publishNavSatFix = true;
    [SerializeField] private Ros2StandardCameraSampleSource _cameraSource;
    [SerializeField] private Ros2StandardImuSampleSource _imuSource;
    [SerializeField] private Ros2StandardOdometrySampleSource _odometrySource;
    [SerializeField] private Ros2StandardPoseSampleSource _poseSource;
    [SerializeField] private Ros2StandardNavSatFixSampleSource _navSatFixSource;

    [Header("Publish")]
    [SerializeField, Min(0.2f)] private float _publishIntervalSeconds = DefaultPublishIntervalSeconds;

    [Header("Runtime Evidence")]
    [SerializeField] private string _runtimeRoot = string.Empty;
    [SerializeField] private bool _runtimeRootIsPackage;
    [SerializeField] private bool _assetRuntimePresent;

    [Header("Status")]
    [SerializeField] private string _statusMessage = "Not started.";
    [SerializeField] private int _enabledSourceCount;
    [SerializeField] private int _publishedCameraInfoCount;
    [SerializeField] private int _publishedImageCount;
    [SerializeField] private int _publishedImuCount;
    [SerializeField] private int _publishedOdometryCount;
    [SerializeField] private int _publishedPoseCount;
    [SerializeField] private int _publishedNavSatFixCount;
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
    private int _frameIndex;
    private double _realtimeStartSeconds;
    private long _unixStartSeconds;
    private double _lastStampSeconds;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private ROS2UnityComponent _ros2Unity;
    private ROS2Node _node;
    private IPublisher<sensor_msgs.msg.CameraInfo> _cameraInfoPublisher;
    private IPublisher<sensor_msgs.msg.Image> _imagePublisher;
    private IPublisher<sensor_msgs.msg.Imu> _imuPublisher;
    private IPublisher<nav_msgs.msg.Odometry> _odometryPublisher;
    private IPublisher<geometry_msgs.msg.PoseStamped> _posePublisher;
    private IPublisher<sensor_msgs.msg.NavSatFix> _navSatFixPublisher;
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
        _enabledSourceCount = 0;
        _publishedCameraInfoCount = 0;
        _publishedImageCount = 0;
        _publishedImuCount = 0;
        _publishedOdometryCount = 0;
        _publishedPoseCount = 0;
        _publishedNavSatFixCount = 0;
        _lastError = string.Empty;
        _statusMessage = "Starting ROS2 standard message sample.";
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
        _frameIndex = 0;
        _unixStartSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _realtimeStartSeconds = RealtimeSeconds();
        _lastStampSeconds = 0d;

        EnsureSources();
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
        _publishIntervalSeconds = Mathf.Max(0.2f, _publishIntervalSeconds);
        _cameraInfoTopic = CleanTopic(_cameraInfoTopic, "/camera/camera_info");
        _imageTopic = CleanTopic(_imageTopic, "/camera/image_raw");
        _imuTopic = CleanTopic(_imuTopic, "/imu/data");
        _odometryTopic = CleanTopic(_odometryTopic, "/odom");
        _poseTopic = CleanTopic(_poseTopic, "/pose");
        _navSatFixTopic = CleanTopic(_navSatFixTopic, "/fix");
        _enabledSourceCount = CountEnabledSources();
    }

    private void EnsureSources()
    {
        if (_publishCamera && _cameraSource == null)
            _cameraSource = GetOrAddSource<Ros2StandardCameraSampleSource>();
        if (_publishImu && _imuSource == null)
            _imuSource = GetOrAddSource<Ros2StandardImuSampleSource>();
        if (_publishOdometry && _odometrySource == null)
            _odometrySource = GetOrAddSource<Ros2StandardOdometrySampleSource>();
        if (_publishPose && _poseSource == null)
            _poseSource = GetOrAddSource<Ros2StandardPoseSampleSource>();
        if (_publishNavSatFix && _navSatFixSource == null)
            _navSatFixSource = GetOrAddSource<Ros2StandardNavSatFixSampleSource>();

        _enabledSourceCount = CountEnabledSources();
    }

    private T GetOrAddSource<T>() where T : Component
    {
        var component = GetComponent<T>();
        return component != null ? component : gameObject.AddComponent<T>();
    }

    private int CountEnabledSources()
    {
        var count = 0;
        if (_publishCamera && _cameraSource != null)
            count++;
        if (_publishImu && _imuSource != null)
            count++;
        if (_publishOdometry && _odometrySource != null)
            count++;
        if (_publishPose && _poseSource != null)
            count++;
        if (_publishNavSatFix && _navSatFixSource != null)
            count++;
        return count;
    }

    private static string CleanTopic(string value, string fallback)
    {
        var topic = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        return topic.StartsWith("/", StringComparison.Ordinal) ? topic : "/" + topic;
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
                _statusMessage = "ROS2 For Unity is ready for ROS2 standard messages.";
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
            EnsureSources();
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
        if (_node == null)
            _node = _ros2Unity.CreateNode(NodeName);

        if (_publishCamera)
        {
            if (_cameraInfoPublisher == null)
                _cameraInfoPublisher = _node.CreatePublisher<sensor_msgs.msg.CameraInfo>(_cameraInfoTopic);
            if (_imagePublisher == null)
                _imagePublisher = _node.CreatePublisher<sensor_msgs.msg.Image>(_imageTopic);
        }

        if (_publishImu && _imuPublisher == null)
            _imuPublisher = _node.CreatePublisher<sensor_msgs.msg.Imu>(_imuTopic);
        if (_publishOdometry && _odometryPublisher == null)
            _odometryPublisher = _node.CreatePublisher<nav_msgs.msg.Odometry>(_odometryTopic);
        if (_publishPose && _posePublisher == null)
            _posePublisher = _node.CreatePublisher<geometry_msgs.msg.PoseStamped>(_poseTopic);
        if (_publishNavSatFix && _navSatFixPublisher == null)
            _navSatFixPublisher = _node.CreatePublisher<sensor_msgs.msg.NavSatFix>(_navSatFixTopic);

        if (!_endpointsLogged)
        {
            _endpointsLogged = true;
            _statusMessage = "ROS2 standard message endpoints ready.";
            Debug.Log(LogPrefix + " READY node=" + NodeName
                + " camera_info=" + _cameraInfoTopic
                + " image=" + _imageTopic
                + " imu=" + _imuTopic
                + " odom=" + _odometryTopic
                + " pose=" + _poseTopic
                + " fix=" + _navSatFixTopic);
        }
    }

    private void PublishIfDue()
    {
        if (Time.unscaledTime < _nextPublishAt)
            return;

        _nextPublishAt = Time.unscaledTime + _publishIntervalSeconds;
        CreateStamp(out var sec, out var nanosec);

        try
        {
            if (_publishCamera && _cameraSource != null && _cameraInfoPublisher != null && _imagePublisher != null)
            {
                using (var cameraInfo = _cameraSource.CreateCameraInfo(sec, nanosec))
                    _cameraInfoPublisher.Publish(cameraInfo);
                _cameraSource.RecordCameraInfoPublished();
                _publishedCameraInfoCount++;

                using (var image = _cameraSource.CreateImage(sec, nanosec, _frameIndex))
                    _imagePublisher.Publish(image);
                _cameraSource.RecordImagePublished();
                _publishedImageCount++;
            }

            if (_publishImu && _imuSource != null && _imuPublisher != null)
            {
                using (var imu = _imuSource.CreateImu(sec, nanosec))
                    _imuPublisher.Publish(imu);
                _imuSource.RecordPublished();
                _publishedImuCount++;
            }

            if (_publishOdometry && _odometrySource != null && _odometryPublisher != null)
            {
                using (var odometry = _odometrySource.CreateOdometry(sec, nanosec))
                    _odometryPublisher.Publish(odometry);
                _odometrySource.RecordPublished();
                _publishedOdometryCount++;
            }

            if (_publishPose && _poseSource != null && _posePublisher != null)
            {
                using (var pose = _poseSource.CreatePoseStamped(sec, nanosec))
                    _posePublisher.Publish(pose);
                _poseSource.RecordPublished();
                _publishedPoseCount++;
            }

            if (_publishNavSatFix && _navSatFixSource != null && _navSatFixPublisher != null)
            {
                using (var navSatFix = _navSatFixSource.CreateNavSatFix(sec, nanosec))
                    _navSatFixPublisher.Publish(navSatFix);
                _navSatFixSource.RecordPublished();
                _publishedNavSatFixCount++;
            }
        }
        catch (Exception ex)
        {
            _lastError = ex.GetType().Name + ": " + ex.Message;
            _statusMessage = _lastError;
            Debug.LogWarning(LogPrefix + " publish failed: " + _lastError);
            return;
        }

        _frameIndex++;
        _lastError = string.Empty;
        _statusMessage = "Published standard messages set=" + _frameIndex + " sources=" + _enabledSourceCount + ".";

        if (!_firstPublishLogged)
        {
            _firstPublishLogged = true;
            Debug.Log(LogPrefix + " first publish: camera_info=" + _cameraInfoTopic
                + " image=" + _imageTopic
                + " imu=" + _imuTopic
                + " odom=" + _odometryTopic
                + " pose=" + _poseTopic
                + " fix=" + _navSatFixTopic);
        }
    }

    private void CreateStamp(out int sec, out uint nanosec)
    {
        var elapsed = Math.Max(0d, RealtimeSeconds() - _realtimeStartSeconds);
        var totalSeconds = _unixStartSeconds + elapsed;
        // Keep sample stamps monotonic even if the editor clock jitters while entering or leaving Play Mode.
        if (totalSeconds <= _lastStampSeconds)
            totalSeconds = _lastStampSeconds + 0.000001d;
        _lastStampSeconds = totalSeconds;

        var wholeSeconds = Math.Floor(totalSeconds);
        var fractional = totalSeconds - wholeSeconds;

        // ROS2 builtin_interfaces/Time.sec is int32; this smoke follows that ROS2/Y2038 wire limit.
        sec = checked((int)wholeSeconds);
        var nanos = (uint)Math.Max(0d, Math.Round(fractional * 1000000000d));
        if (nanos >= 1000000000u)
        {
            sec = checked(sec + 1);
            nanos -= 1000000000u;
        }
        nanosec = nanos;
    }

    private void CleanupRuntime()
    {
        var cleanupFailed = false;
        cleanupFailed |= !RemovePublisherIfPresent(ref _cameraInfoPublisher);
        cleanupFailed |= !RemovePublisherIfPresent(ref _imagePublisher);
        cleanupFailed |= !RemovePublisherIfPresent(ref _imuPublisher);
        cleanupFailed |= !RemovePublisherIfPresent(ref _odometryPublisher);
        cleanupFailed |= !RemovePublisherIfPresent(ref _posePublisher);
        cleanupFailed |= !RemovePublisherIfPresent(ref _navSatFixPublisher);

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

        _executorStarted = false;
        _warnedMissingStartExecutor = false;
        _readyInitializationBlocked = false;
        _postReadyInitializationBlocked = false;

        if (_ownsRos2UnityComponent && _ros2Unity != null)
            Destroy(_ros2Unity);
        _ros2Unity = null;
        _ownsRos2UnityComponent = false;
    }

    private bool RemovePublisherIfPresent<T>(ref IPublisher<T> publisher) where T : ROS2.Message
    {
        if (_node == null || publisher == null)
            return true;

        try
        {
            _node.RemovePublisher<T>(publisher);
            publisher = null;
            return true;
        }
        catch (Exception ex)
        {
            WarnCleanupFailure(typeof(T).Name + " publisher", ex);
            return false;
        }
    }

    private static void WarnCleanupFailure(string resource, Exception ex)
    {
        Debug.LogWarning(LogPrefix + " cleanup failed for " + resource + ": " + ex.GetType().Name + ": " + ex.Message);
    }
#endif

    private static double RealtimeSeconds()
    {
        return Time.realtimeSinceStartupAsDouble;
    }

    private void LogRuntimeRootOnce()
    {
        if (_runtimeRootLogged)
            return;

        _runtimeRootLogged = true;
        var root = ResolveRuntimeRoot();
        _runtimeRoot = root ?? string.Empty;
        if (string.IsNullOrEmpty(root))
            Debug.LogWarning(LogPrefix + " Could not resolve ROS2 For Unity runtime root via reflection.");
        const string runtimePackagePrefix = "/dev.terun.ros2" + ".runtime.";
        _runtimeRootIsPackage = !string.IsNullOrEmpty(root)
            && root.Replace('\\', '/').Contains(runtimePackagePrefix, StringComparison.OrdinalIgnoreCase)
            && root.Replace('\\', '/').Contains("/Runtime/Ros2ForUnity", StringComparison.OrdinalIgnoreCase);
        _assetRuntimePresent = Directory.Exists(Path.Combine(Application.dataPath, "Ros2ForUnity"));

        Debug.Log(LogPrefix + " RUNTIME_ROOT=" + _runtimeRoot);
        Debug.Log(LogPrefix + " RUNTIME_ROOT_IS_PACKAGE=" + _runtimeRootIsPackage);
        Debug.Log(LogPrefix + " ASSET_RUNTIME_PRESENT=" + _assetRuntimePresent);
    }

    private static string ResolveRuntimeRoot()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("ROS2." + "ROS2ForUnity");
            var method = type?.GetMethod(
                "GetRos2ForUnityPath",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method?.Invoke(null, null) is string root)
                return root;
        }

        return string.Empty;
    }
}

internal static class Ros2StandardMessagesCommon
{
    public static string CleanFrameId(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    public static void ValidateFixedArrayLength(Array values, int expectedLength, string label)
    {
        if (values == null || values.Length != expectedLength)
            throw new InvalidOperationException(label + " must contain exactly " + expectedLength + " values.");
    }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    public static std_msgs.msg.Header CreateHeader(string frameId, int sec, uint nanosec)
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

    public static geometry_msgs.msg.Point CreatePoint(Vector3 position)
    {
        return new geometry_msgs.msg.Point
        {
            X = position.x,
            Y = position.y,
            Z = position.z
        };
    }

    public static geometry_msgs.msg.Vector3 CreateVector3(Vector3 vector)
    {
        return new geometry_msgs.msg.Vector3
        {
            X = vector.x,
            Y = vector.y,
            Z = vector.z
        };
    }

    public static geometry_msgs.msg.Quaternion IdentityRotation()
    {
        return new geometry_msgs.msg.Quaternion
        {
            X = 0.0,
            Y = 0.0,
            Z = 0.0,
            W = 1.0
        };
    }

    public static geometry_msgs.msg.Pose CreatePose(Vector3 position)
    {
        return new geometry_msgs.msg.Pose
        {
            Position = CreatePoint(position),
            Orientation = IdentityRotation()
        };
    }
#endif
}
