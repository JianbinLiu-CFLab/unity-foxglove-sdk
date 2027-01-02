// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: ManualAcceptance
// Purpose: Phase109 ROS2 For Unity bidirectional string topic smoke component.

#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))
#pragma warning disable CS0414 // Inspector diagnostic fields are read only when the Windows native ROS2 runtime compiles.
#endif

using Unity2Foxglove.Ros2ForUnity;
using UnityEngine;
using Unity.FoxgloveSDK.Utilities;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
using ROS2;
#endif

[DisallowMultipleComponent]
[AddComponentMenu("Foxglove/Manual Acceptance/ROS2 For Unity Bidirectional String Smoke")]
public sealed class Ros2ForUnityBidirectionalStringSmoke : MonoBehaviour
{
    private const string OutTopic = "/unity2foxglove/phase109/out";
    private const string InTopic = "/unity2foxglove/phase109/in";

    [SerializeField, Min(0.1f)] private float _publishIntervalSeconds = 1f;
    [SerializeField] private int _publishedCount;
    [SerializeField] private int _receivedCount;
    [SerializeField] private string _lastReceived = string.Empty;
    [SerializeField] private string _statusMessage = "Not started.";

    private float _nextPublishTime;
    private bool _warnedMissingDefine;
    private bool _loggedFirstPublish;
    private RunInBackgroundLease _runInBackgroundLease;
    private Ros2ForUnityLocalFacadeContext _context;
    private IUnity2FoxgloveRos2Node _node;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private IUnity2FoxgloveRos2Publisher<std_msgs.msg.String> _publisher;
    private IUnity2FoxgloveRos2Subscription _subscription;
#endif

    private void OnEnable()
    {
        _runInBackgroundLease?.Release();
        _runInBackgroundLease = RunInBackgroundLease.Acquire(
            () => Application.runInBackground,
            value => Application.runInBackground = value);
        _nextPublishTime = 0f;
        _publishedCount = 0;
        _receivedCount = 0;
        _lastReceived = string.Empty;
        _loggedFirstPublish = false;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        _context = Ros2ForUnityLocalFacadeContextFactory.Create(gameObject);
        _statusMessage = _context.StatusMessage;
#else
        WarnMissingDefine();
#endif
    }

    private void Update()
    {
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        if (_context == null)
            _context = Ros2ForUnityLocalFacadeContextFactory.Create(gameObject);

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
        if (_runInBackgroundLease != null)
        {
            _runInBackgroundLease.Release();
            _runInBackgroundLease = null;
        }
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        _subscription?.Dispose();
        _subscription = null;
        _publisher?.Dispose();
        _publisher = null;
#endif
        _node?.Dispose();
        _node = null;
        _context?.Dispose();
        _context = null;
    }

    private void OnValidate()
    {
        _publishIntervalSeconds = Mathf.Max(0.1f, _publishIntervalSeconds);
    }

    private void WarnMissingDefine()
    {
        _statusMessage = "Import ROS2 For Unity and add UNITY2FOXGLOVE_ROS2_FOR_UNITY before running Phase109.";
        if (_warnedMissingDefine)
            return;

        _warnedMissingDefine = true;
        Debug.LogWarning("[Ros2ForUnityBidirectionalStringSmoke] " + _statusMessage);
    }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private void EnsureEndpoints()
    {
        if (_publisher != null && _subscription != null)
            return;

        try
        {
            if (_node == null)
                _node = _context.CreateNode("unity2foxglove_phase109");

            if (_subscription == null)
                _subscription = _node.CreateSubscription<std_msgs.msg.String>(InTopic, OnStringReceived);
            if (_publisher == null)
                _publisher = _node.CreatePublisher<std_msgs.msg.String>(OutTopic);

            _statusMessage = "Phase109 ROS2 For Unity string smoke ready.";
        }
        catch (System.Exception ex)
        {
            _statusMessage = "Bidirectional string smoke endpoint creation failed: " + ex.Message;
            throw;
        }
    }

    private void PublishIfDue()
    {
        if (_publisher == null)
            return;

        var now = Time.unscaledTime;
        if (now < _nextPublishTime)
            return;

        _nextPublishTime = now + _publishIntervalSeconds;
        using var message = new std_msgs.msg.String
        {
            Data = "phase109 unity tick " + (_publishedCount + 1)
        };

        if (!_publisher.TryPublish(message, out var error))
        {
            _statusMessage = error;
            return;
        }

        _publishedCount++;
        _statusMessage = "Published " + _publishedCount + " Phase109 string message(s).";
        if (!_loggedFirstPublish)
        {
            _loggedFirstPublish = true;
            Debug.Log("[Ros2ForUnityBidirectionalStringSmoke] first publish: " + message.Data);
        }
    }

    private void OnStringReceived(std_msgs.msg.String message)
    {
        _receivedCount++;
        _lastReceived = message.Data;
        _statusMessage = "Received " + _receivedCount + " Phase109 string message(s).";
        Debug.Log("[Ros2ForUnityBidirectionalStringSmoke] received: " + message.Data);
    }
#endif
}
