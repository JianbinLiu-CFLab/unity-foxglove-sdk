// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: ManualAcceptance
// Purpose: Phase106-only ROS2 For Unity standalone pub/sub acceptance component.

#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))
#pragma warning disable CS0414 // Inspector diagnostic fields are read only when the Windows native ROS2 runtime compiles.
#endif

using System;
using Unity.FoxgloveSDK.Utilities;
using UnityEngine;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
using ROS2;
#endif

[DisallowMultipleComponent]
[AddComponentMenu("Foxglove/Manual Acceptance/ROS2 For Unity Standalone Acceptance")]
public sealed class Ros2ForUnityStandaloneAcceptance : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float _publishIntervalSeconds = 1f;
    [SerializeField] private bool _logPublishedMessages = true;

    private float _nextPublishTime;
    private int _publishCount;
    private bool _warnedMissingDefine;
    private RunInBackgroundLease _runInBackgroundLease;

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private ROS2UnityComponent _ros2Unity;
    private ROS2Node _ros2Node;
    private IPublisher<std_msgs.msg.String> _publisher;
    private ISubscription<std_msgs.msg.String> _subscriber;
    private bool _ownsRos2UnityComponent;
    private bool _initializationFailed;
#endif

    private void OnEnable()
    {
        _runInBackgroundLease?.Release();
        _runInBackgroundLease = RunInBackgroundLease.Acquire(
            () => Application.runInBackground,
            value => Application.runInBackground = value);
        _nextPublishTime = 0f;
        _publishCount = 0;
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        EnsureRos2UnityComponent();
#else
        WarnMissingDefine();
#endif
    }

    private void Update()
    {
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        if (!TryEnsureRos2Ready())
            return;

        EnsureNodeAndEndpoints();
        PublishIfDue();
#else
        WarnMissingDefine();
#endif
    }

    private void OnValidate()
    {
        _publishIntervalSeconds = Mathf.Max(0.1f, _publishIntervalSeconds);
    }

    private void OnDisable()
    {
        if (_runInBackgroundLease != null)
        {
            _runInBackgroundLease.Release();
            _runInBackgroundLease = null;
        }
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        DisposeRos2Endpoints();
#endif
    }

    private void OnDestroy()
    {
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        DisposeRos2Endpoints();
#endif
    }

    private void WarnMissingDefine()
    {
        if (_warnedMissingDefine)
            return;

        _warnedMissingDefine = true;
        Debug.LogWarning("[Ros2ForUnityStandaloneAcceptance] Import ROS2 For Unity and add UNITY2FOXGLOVE_ROS2_FOR_UNITY before running this smoke.");
    }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    private void EnsureRos2UnityComponent()
    {
        var ros2Unity = GetComponent<ROS2UnityComponent>();
        if (ros2Unity == null)
        {
            ros2Unity = gameObject.AddComponent<ROS2UnityComponent>();
            _ownsRos2UnityComponent = true;
        }

        _ros2Unity = ros2Unity;
    }

    private bool TryEnsureRos2Ready()
    {
        if (_initializationFailed)
            return false;

        try
        {
            if (_ros2Unity == null)
                EnsureRos2UnityComponent();

            return _ros2Unity != null && _ros2Unity.Ok();
        }
        catch (Exception ex)
        {
            _initializationFailed = true;
            Debug.LogWarning("[Ros2ForUnityStandaloneAcceptance] ROS2 For Unity initialization failed: " + ex.Message);
            return false;
        }
    }

    private void EnsureNodeAndEndpoints()
    {
        if (_ros2Node != null)
            return;

        var ros2Unity = _ros2Unity;
        if (ros2Unity == null || !ros2Unity.Ok())
            return;

        _ros2Node = ros2Unity.CreateNode("unity2foxglove_phase106");
        _subscriber = _ros2Node.CreateSubscription<std_msgs.msg.String>(
            "/unity2foxglove/phase106/in",
            OnRos2StringReceived);
        _publisher = _ros2Node.CreatePublisher<std_msgs.msg.String>("/unity2foxglove/phase106/out");

        Debug.Log("[Ros2ForUnityStandaloneAcceptance] ROS2 node ready: unity2foxglove_phase106");
    }

    private void PublishIfDue()
    {
        if (_publisher == null)
            return;

        var now = Time.unscaledTime;
        if (now < _nextPublishTime)
            return;

        _nextPublishTime = now + _publishIntervalSeconds;
        _publishCount++;

        using var message = new std_msgs.msg.String
        {
            Data = "phase106 unity publish count=" + _publishCount
        };

        _publisher.Publish(message);

        if (_logPublishedMessages)
            Debug.Log("[Ros2ForUnityStandaloneAcceptance] published: " + message.Data);
    }

    private void OnRos2StringReceived(std_msgs.msg.String message)
    {
        Debug.Log("[Ros2ForUnityStandaloneAcceptance] received: " + message.Data);
    }

    private void DisposeRos2Endpoints()
    {
        var cleanupFailed = false;
        if (_ros2Node != null && _subscriber != null)
        {
            try
            {
                _ros2Node.RemoveSubscription<std_msgs.msg.String>(_subscriber);
                _subscriber = null;
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                Debug.LogWarning("[Ros2ForUnityStandaloneAcceptance] subscription cleanup failed; retaining handle for retry: " + ex.Message);
            }
        }

        if (_ros2Node != null && _publisher != null)
        {
            try
            {
                _ros2Node.RemovePublisher<std_msgs.msg.String>(_publisher);
                _publisher = null;
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                Debug.LogWarning("[Ros2ForUnityStandaloneAcceptance] publisher cleanup failed; retaining handle for retry: " + ex.Message);
            }
        }

        if (!cleanupFailed && _ros2Unity != null && _ros2Node != null)
        {
            try
            {
                _ros2Unity.RemoveNode(_ros2Node);
            }
            catch (Exception ex)
            {
                cleanupFailed = true;
                Debug.LogWarning("[Ros2ForUnityStandaloneAcceptance] node cleanup failed; retaining handle for retry: " + ex.Message);
            }
        }

        if (cleanupFailed)
            return;

        _subscriber = null;
        _publisher = null;
        _ros2Node = null;

        if (_ownsRos2UnityComponent && _ros2Unity != null)
            Destroy(_ros2Unity);

        _ros2Unity = null;
        _ownsRos2UnityComponent = false;
        _initializationFailed = false;
    }
#endif
}
