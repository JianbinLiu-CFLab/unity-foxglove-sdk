// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Publish Unity game time on /clock for ROS 2 nodes that use simulation time.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using ROS2;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Publishes the time of the FoxgloveManager on <c>/clock</c> while it follows Unity game time.
    /// Add it by hand: <c>/clock</c> affects every node with <c>use_sim_time</c> in the ROS domain.
    /// </summary>
    [AddComponentMenu("Foxglove/ROS2 For Unity/Clock Publisher")]
    [DefaultExecutionOrder(-490)]
    [DisallowMultipleComponent]
    public sealed class Ros2ForUnityClockPublisher : MonoBehaviour
    {
        private const string ClockTopic = "/clock";
        private const double RepeatIntervalSeconds = 1d;
        private const int WarningInterval = 240;

        private static Ros2ForUnityClockPublisher _active;

        private ROS2UnityComponent _ros2Unity;
        private ROS2Node _node;
        private IPublisher<Ros2ForUnityClockMessage> _publisher;
        private Ros2ForUnityClockMessage _message;
        private ulong _lastNs;
        private double _nextRepeatAt;
        private int _failureCount;
        private bool _warnedInactive;

        private bool IsShuttingDown
            => Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge(gameObject.scene);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _active = null;

        private void OnEnable()
        {
            _warnedInactive = false;
            Application.quitting += CleanupNative;
        }

        private void OnDisable()
        {
            Application.quitting -= CleanupNative;
            CleanupNative();
            if (_active == this)
                _active = null;
        }

        private void FixedUpdate() => PublishIfDue();

        private void Update() => PublishIfDue();

        private void PublishIfDue()
        {
            if (!TryGetClockTime(out var nowNs))
            {
                CleanupNative();
                return;
            }

            // Nodes that start while game time is stopped also need one message to get a valid time.
            var repeats = _lastNs != 0UL && Time.realtimeSinceStartupAsDouble >= _nextRepeatAt;
            if ((nowNs <= _lastNs && !repeats) || !EnsurePublisher())
                return;

            try
            {
                _message.UnixNanoseconds = nowNs;
                _publisher.Publish(_message);
                _lastNs = nowNs;
                _nextRepeatAt = Time.realtimeSinceStartupAsDouble + RepeatIntervalSeconds;
                _failureCount = 0;
            }
            catch (Exception exception)
            {
                RecordFailure("/clock publish failed: " + exception.Message);
            }
        }

        private bool TryGetClockTime(out ulong nowNs)
        {
            nowNs = 0UL;
            if (IsShuttingDown)
                return false;

            if (_active == null)
                _active = this;
            if (_active != this)
            {
                WarnInactive("Another Clock Publisher already publishes /clock. This one waits until the other one is disabled.");
                return false;
            }

            var manager = Ros2NativeOutputPolicy.ActiveManager;
            if (manager == null)
                return false;
            if (!manager.FollowsGameTime)
            {
                WarnInactive(
                    "/clock is not published because FoxgloveManager does not follow Unity game time. "
                    + "Set Time Source to Simulation, and do not use MCAP replay or playback control.");
                return false;
            }

            nowNs = manager.NowNs;
            return true;
        }

        private bool EnsurePublisher()
        {
            try
            {
                if (_publisher != null && _ros2Unity != null && _ros2Unity.Ok())
                    return true;

                CleanupNative();
                if (_node != null
                    || !Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(gameObject.scene))
                    return false;

                if (_ros2Unity == null && !TryGetComponent(out _ros2Unity))
                {
                    // Let Unity call Start on the new component before it creates a node.
                    _ros2Unity = gameObject.AddComponent<ROS2UnityComponent>();
                    return false;
                }

                if (!_ros2Unity.Ok())
                {
                    RecordFailure("ROS2 For Unity runtime is not ready; /clock output is paused.");
                    return false;
                }

                _message ??= new Ros2ForUnityClockMessage();
                _node = _ros2Unity.CreateNode("u2f_clock_" + unchecked((uint)GetInstanceID()).ToString("x8"));
                _publisher = _node.CreatePublisher<Ros2ForUnityClockMessage>(ClockTopic);
                return true;
            }
            catch (Exception exception)
            {
                RecordFailure("Unable to create the /clock publisher: " + exception.Message);
                return false;
            }
        }

        private void CleanupNative()
        {
            if (_node == null)
                return;

            try
            {
                if (_publisher != null && !_node.RemovePublisher(_publisher))
                    return;
                _publisher = null;
                _message?.Dispose();
                _message = null;
                if (_ros2Unity != null && _ros2Unity.TryRemoveNode(_node))
                    _node = null;
            }
            catch (Exception exception)
            {
                if (!IsShuttingDown)
                    RecordFailure("/clock cleanup failed: " + exception.Message);
            }
        }

        private void WarnInactive(string message)
        {
            if (_warnedInactive)
                return;

            _warnedInactive = true;
            Debug.LogWarning("[Foxglove][R2FU] " + message, this);
        }

        private void RecordFailure(string message)
        {
            if (_failureCount++ % WarningInterval == 0)
                Debug.LogWarning("[Foxglove][R2FU] " + message, this);
        }
    }
}
#endif
