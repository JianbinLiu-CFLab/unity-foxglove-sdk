// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Sample
// Purpose: ROS2 For Unity bidirectional string topic smoke component.

#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))
#pragma warning disable CS0414 // Inspector diagnostic fields are read only when the Windows native ROS2 runtime compiles.
#endif

using Unity2Foxglove.Ros2ForUnity;
using Unity.FoxgloveSDK.Utilities;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
using System.Collections.Generic;
using ROS2;
#endif

[DisallowMultipleComponent]
[AddComponentMenu("Foxglove/ROS2 For Unity/String Smoke")]
public sealed class Ros2ForUnityStringPublishSample : MonoBehaviour
{
    // Acceptance samples keep Unity active while ROS2 CLI windows have focus.
    private const string OutTopic = "/unity2foxglove/ros2forunity/string/out";
    private const string InTopic = "/unity2foxglove/ros2forunity/string/in";
    private const string NodeName = "unity2foxglove_ros2forunity_string_smoke";
    private const string LogPrefix = "[Ros2ForUnityStringSmoke] ";
    private const int MaxDirectReceived = 32;

    [SerializeField, Min(0.1f)] private float _publishIntervalSeconds = 1f;
    [SerializeField, FormerlySerializedAs("_useDirectR2fu"), InspectorName("Use Direct Runtime")]
    private bool _useDirectRuntime;
    [SerializeField] private string _nodeName = NodeName;
    [SerializeField] private string _outTopic = OutTopic;
    [SerializeField] private string _inTopic = InTopic;
    [SerializeField] private bool _enablePublisher = true;
    [SerializeField] private bool _enableSubscription = true;
    [SerializeField] private string _statusMessage = "Not started.";
    [SerializeField] private int _publishedCount;
    [SerializeField] private int _receivedCount;
    [SerializeField] private int _droppedDirectReceivedCount;
    [SerializeField] private string _lastReceived = string.Empty;
    [SerializeField] private string _lastError = string.Empty;

    private float _nextPublishTime;
    private bool _warnedMissingDefine;
    private bool _adapterCleanupPending;
    private bool _loggedFirstPublish;
    private Ros2ForUnityExternalContext _context;
    private IUnity2FoxgloveRos2Node _node;

    public int PublishedCount => _publishedCount;
    public int ReceivedCount => _receivedCount;
    public string StatusMessage => _statusMessage;
    public string LastError => _lastError;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private IUnity2FoxgloveRos2Publisher<std_msgs.msg.String> _publisher;
    private IUnity2FoxgloveRos2Subscription _subscription;
    private ROS2UnityComponent _directRos2Unity;
    private ROS2Node _directRos2Node;
    private IPublisher<std_msgs.msg.String> _directPublisher;
    private ISubscription<std_msgs.msg.String> _directSubscription;
    private readonly object _directReceiveGate = new object();
    private readonly Queue<string> _directReceived = new Queue<string>();
    private bool _directInitializationFailed;
    private bool _ownsDirectRos2Unity;
    private bool _warnedDirectReceiveDrops;
#endif

    private void OnEnable()
    {
        if (_adapterCleanupPending && !TryDisposeAdapter())
            return;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        _nextPublishTime = 0f;
        _publishedCount = 0;
        _receivedCount = 0;
        _droppedDirectReceivedCount = 0;
        _loggedFirstPublish = false;
        _directInitializationFailed = false;
        _warnedDirectReceiveDrops = false;
#endif
        _lastReceived = string.Empty;
        _lastError = string.Empty;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        if (_useDirectRuntime)
        {
            _statusMessage = "Direct ROS2 For Unity diagnostic mode.";
        }
        else
        {
            _context = Ros2ForUnityExternalContextFactory.Create(gameObject);
            _statusMessage = _context.StatusMessage;
        }
#else
        WarnMissingDefine();
#endif
    }

    private void Update()
    {
        if (_adapterCleanupPending && !TryDisposeAdapter())
            return;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        if (_useDirectRuntime)
        {
            if (!TryEnsureDirectReady())
                return;

            if (!TryEnsureDirectEndpoints())
                return;
            DrainDirectReceived();
            PublishDirectIfDue();
            return;
        }

        if (_context == null)
            _context = Ros2ForUnityExternalContextFactory.Create(gameObject);

        _context.DrainPendingCallbacks();
        if (!_context.TryEnsureReady())
        {
            _statusMessage = _context.StatusMessage;
            return;
        }

        EnsureEndpoints();
        PublishIfDue();
#else
        WarnMissingDefine();
#endif
    }

    private void OnDisable()
    {
        _adapterCleanupPending = true;
        TryDisposeAdapter();
    }

    private void OnDestroy()
    {
        OnDisable();
    }

    private bool TryDisposeAdapter()
    {
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        if (_useDirectRuntime)
        {
            DisposeDirectEndpoints();
            if (_directRos2Node != null || _directPublisher != null || _directSubscription != null)
            {
                _statusMessage = "Direct ROS2 cleanup pending; retaining native handles for retry.";
                return false;
            }
        }
#endif
        _context?.Dispose();
        if (_context != null && _context.Status != Unity2FoxgloveRos2Status.Disposed)
        {
            _statusMessage = "ROS2 adapter cleanup pending; retaining owner for retry.";
            return false;
        }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        _subscription = null;
        _publisher = null;
#endif
        _node = null;
        _context = null;
        _adapterCleanupPending = false;
        return true;
    }

    private void OnValidate()
    {
        _publishIntervalSeconds = Mathf.Max(0.1f, _publishIntervalSeconds);
        if (string.IsNullOrWhiteSpace(_nodeName))
            _nodeName = NodeName;
        if (string.IsNullOrWhiteSpace(_outTopic))
            _outTopic = OutTopic;
        if (string.IsNullOrWhiteSpace(_inTopic))
            _inTopic = InTopic;
    }

    public void ConfigureForBatch(
        bool useDirectRuntime,
        string nodeName,
        string outTopic,
        string inTopic,
        bool enablePublisher,
        bool enableSubscription,
        float publishIntervalSeconds)
    {
        _useDirectRuntime = useDirectRuntime;
        _nodeName = NormalizeOrFallback(nodeName, NodeName);
        _outTopic = NormalizeOrFallback(outTopic, OutTopic);
        _inTopic = NormalizeOrFallback(inTopic, InTopic);
        _enablePublisher = enablePublisher;
        _enableSubscription = enableSubscription;
        _publishIntervalSeconds = Mathf.Max(0.1f, publishIntervalSeconds);
    }

    private void WarnMissingDefine()
    {
        _lastError = "Import ROS2 For Unity and add UNITY2FOXGLOVE_ROS2_FOR_UNITY before running this sample.";
        _statusMessage = _lastError;
        if (_warnedMissingDefine)
            return;

        _warnedMissingDefine = true;
        Debug.LogWarning(LogPrefix + _statusMessage);
    }

    private static string NormalizeOrFallback(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private bool TryEnsureDirectReady()
    {
        if (_directInitializationFailed)
            return false;

        try
        {
            if (_directRos2Unity == null)
            {
                _directRos2Unity = GetComponent<ROS2UnityComponent>();
                if (_directRos2Unity == null)
                {
                    _directRos2Unity = gameObject.AddComponent<ROS2UnityComponent>();
                    _ownsDirectRos2Unity = true;
                }
                // Pre-existing component (user-attached, or from a prior OnEnable/OnDisable
                // cycle where DisposeDirectEndpoints did not run). Do NOT claim ownership:
                // destroying a user-attached ROS2UnityComponent would break other consumers
                // sharing the same GameObject.
            }

            if (!_directRos2Unity.Ok())
            {
                _statusMessage = "Waiting for ROS2 For Unity direct mode to initialize.";
                return false;
            }

            _statusMessage = "Direct ROS2 For Unity mode is ready.";
            _lastError = string.Empty;
            return true;
        }
        catch (System.Exception ex)
        {
            _directInitializationFailed = true;
            _lastError = "Direct ROS2 For Unity initialization failed: " + ex.Message;
            _statusMessage = _lastError;
            return false;
        }
    }

    private bool TryEnsureDirectEndpoints()
    {
        try
        {
            EnsureDirectEndpoints();
            return true;
        }
        catch (System.Exception ex)
        {
            _directInitializationFailed = true;
            _lastError = "Direct ROS2 For Unity endpoint setup failed: " + ex.Message;
            _statusMessage = _lastError;
            Debug.LogWarning(LogPrefix + _lastError);
            return false;
        }
    }

    private void EnsureDirectEndpoints()
    {
        if (!_enablePublisher && !_enableSubscription)
        {
            _statusMessage = "Direct endpoints are disabled.";
            return;
        }

        if ((_directPublisher != null || !_enablePublisher)
            && (_directSubscription != null || !_enableSubscription))
            return;

        if (_directRos2Node == null)
            _directRos2Node = _directRos2Unity.CreateNode(NormalizeName(_nodeName, NodeName));

        if (_enableSubscription && _directSubscription == null)
        {
            _directSubscription =
                _directRos2Node.CreateSubscription<std_msgs.msg.String>(
                    NormalizeTopic(_inTopic, InTopic),
                    QueueDirectStringReceived);
        }

        if (_enablePublisher && _directPublisher == null)
        {
            _directPublisher =
                _directRos2Node.CreatePublisher<std_msgs.msg.String>(NormalizeTopic(_outTopic, OutTopic));
        }

        _statusMessage = "Direct ROS2 For Unity endpoints ready.";
        _lastError = string.Empty;
    }

    private void PublishDirectIfDue()
    {
        if (!_enablePublisher || _directPublisher == null)
            return;

        var now = Time.unscaledTime;
        if (now < _nextPublishTime)
            return;

        _nextPublishTime = now + _publishIntervalSeconds;
        using var message = new std_msgs.msg.String
        {
            Data = "unity2foxglove string tick " + (_publishedCount + 1)
        };

        try
        {
            _directPublisher.Publish(message);
        }
        catch (System.Exception ex)
        {
            _lastError = "Direct ROS2 For Unity publish failed: " + ex.Message;
            _statusMessage = _lastError;
            return;
        }

        _publishedCount++;
        _statusMessage = "Published " + _publishedCount + " string message(s).";
        _lastError = string.Empty;
        if (!_loggedFirstPublish)
        {
            _loggedFirstPublish = true;
            Debug.Log(LogPrefix + "first publish: " + message.Data);
        }
    }

    private void DisposeDirectEndpoints()
    {
        if (_directRos2Unity == null)
        {
            var ownerCleanupFailed = false;
            if (_directRos2Node != null)
            {
                ownerCleanupFailed |= !RetryableNativeCleanup.TryRemove(
                    ref _directSubscription,
                    subscription => _directRos2Node.RemoveSubscription<std_msgs.msg.String>(subscription),
                    ex => Debug.LogWarning(LogPrefix + "subscription cleanup failed; retaining handle for retry: " + ex.Message));
            }

            if (_directRos2Node != null)
            {
                ownerCleanupFailed |= !RetryableNativeCleanup.TryRemove(
                    ref _directPublisher,
                    publisher => _directRos2Node.RemovePublisher<std_msgs.msg.String>(publisher),
                    ex => Debug.LogWarning(LogPrefix + "publisher cleanup failed; retaining handle for retry: " + ex.Message));
            }

            if (!ownerCleanupFailed && _directRos2Node != null)
            {
                ownerCleanupFailed = !RetryableNativeCleanup.TryRemove(
                    ref _directRos2Node,
                    node => node.Dispose(),
                    ex => Debug.LogWarning(LogPrefix + "node cleanup failed; retaining handle for retry: " + ex.Message));
            }

            if (ownerCleanupFailed || _directRos2Node != null || _directSubscription != null || _directPublisher != null)
                return;

            _directRos2Node = null;
            _directRos2Unity = null;
            _ownsDirectRos2Unity = false;
            _directInitializationFailed = false;
            lock (_directReceiveGate)
                _directReceived.Clear();
            return;
        }

        var cleanupFailed = false;
        if (_directRos2Node != null)
        {
            cleanupFailed |= !RetryableNativeCleanup.TryRemove(
                ref _directSubscription,
                subscription => _directRos2Node.RemoveSubscription<std_msgs.msg.String>(subscription),
                ex => Debug.LogWarning(LogPrefix + "subscription cleanup failed; retaining handle for retry: " + ex.Message));
        }

        if (_directRos2Node != null)
        {
            cleanupFailed |= !RetryableNativeCleanup.TryRemove(
                ref _directPublisher,
                publisher => _directRos2Node.RemovePublisher<std_msgs.msg.String>(publisher),
                ex => Debug.LogWarning(LogPrefix + "publisher cleanup failed; retaining handle for retry: " + ex.Message));
        }

        if (!cleanupFailed && _directRos2Node != null)
        {
            cleanupFailed = !RetryableNativeCleanup.TryRemove(
                ref _directRos2Node,
                node => _directRos2Unity.RemoveNode(node),
                ex => Debug.LogWarning(LogPrefix + "node cleanup failed; retaining handle for retry: " + ex.Message));
        }

        if (cleanupFailed || _directRos2Node != null || _directSubscription != null || _directPublisher != null)
            return;

        _directRos2Node = null;
        if (_ownsDirectRos2Unity && _directRos2Unity != null)
            Destroy(_directRos2Unity);
        _directRos2Unity = null;
        _ownsDirectRos2Unity = false;
        _directInitializationFailed = false;
        lock (_directReceiveGate)
            _directReceived.Clear();
    }

    private void QueueDirectStringReceived(std_msgs.msg.String message)
    {
        lock (_directReceiveGate)
        {
            while (_directReceived.Count >= MaxDirectReceived)
            {
                _directReceived.Dequeue();
                _droppedDirectReceivedCount++;
            }
            _directReceived.Enqueue(message.Data);
        }
    }

    private void DrainDirectReceived()
    {
        int dropped;
        lock (_directReceiveGate)
            dropped = _droppedDirectReceivedCount;
        if (dropped > 0 && !_warnedDirectReceiveDrops)
        {
            _warnedDirectReceiveDrops = true;
            Debug.LogWarning(LogPrefix + "dropped " + dropped + " queued direct string message(s) before Unity main-thread drain.");
        }

        while (true)
        {
            string data;
            lock (_directReceiveGate)
            {
                if (_directReceived.Count == 0)
                    return;
                data = _directReceived.Dequeue();
            }

            RecordReceived(data);
        }
    }

    private void EnsureEndpoints()
    {
        if (!_enablePublisher && !_enableSubscription)
        {
            _statusMessage = "ROS2 For Unity endpoints are disabled.";
            return;
        }

        if ((_publisher != null || !_enablePublisher)
            && (_subscription != null || !_enableSubscription))
            return;

        if (_node == null)
            _node = _context.CreateNode(NormalizeName(_nodeName, NodeName));

        if (_enableSubscription && _subscription == null)
            _subscription = _node.CreateSubscription<std_msgs.msg.String>(
                NormalizeTopic(_inTopic, InTopic),
                OnStringReceived);
        if (_enablePublisher && _publisher == null)
            _publisher = _node.CreatePublisher<std_msgs.msg.String>(NormalizeTopic(_outTopic, OutTopic));

        _statusMessage = "ROS2 For Unity string smoke ready.";
        _lastError = string.Empty;
    }

    private void PublishIfDue()
    {
        if (!_enablePublisher)
            return;

        if (_publisher == null)
            return;

        var now = Time.unscaledTime;
        if (now < _nextPublishTime)
            return;

        _nextPublishTime = now + _publishIntervalSeconds;
        using var message = new std_msgs.msg.String
        {
            Data = "unity2foxglove string tick " + (_publishedCount + 1)
        };

        if (!_publisher.TryPublish(message, out var error))
        {
            _lastError = error;
            _statusMessage = error;
            return;
        }

        _publishedCount++;
        _statusMessage = "Published " + _publishedCount + " string message(s).";
        _lastError = string.Empty;
        if (!_loggedFirstPublish)
        {
            _loggedFirstPublish = true;
            Debug.Log(LogPrefix + "first publish: " + message.Data);
        }
    }

    private void OnStringReceived(std_msgs.msg.String message)
    {
        RecordReceived(message.Data);
    }

    private void RecordReceived(string data)
    {
        _receivedCount++;
        _lastReceived = data;
        _statusMessage = "Received " + _receivedCount + " string message(s).";
        _lastError = string.Empty;
        Debug.Log(LogPrefix + "received: " + data);
    }

    private static string NormalizeTopic(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static string NormalizeName(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
#endif
}
