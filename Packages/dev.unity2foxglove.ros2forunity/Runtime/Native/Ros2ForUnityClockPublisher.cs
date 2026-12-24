// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Publish Unity game time on /clock for ROS 2 nodes that use simulation time.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Threading.Tasks;
using ROS2;
using Unity.FoxgloveSDK.Components;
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
        private const double RetryIntervalSeconds = 1d;
        private const int WarningInterval = 10;
        private const int NodeRemovalRetryMilliseconds = 1000;

        /// <summary>The instance whose last publish succeeded. The others wait until it stops or fails.</summary>
        private static Ros2ForUnityClockPublisher _active;

        [Tooltip("The FoxgloveManager whose game time is published. Only needed if several Managers use ROS2 For Unity.")]
        [SerializeField] private FoxgloveManager _manager;

        private ROS2UnityComponent _ros2Unity;
        private ROS2Node _node;
        private IPublisher<Ros2ForUnityClockMessage> _publisher;
        private Ros2ForUnityClockMessage _message;
        private ulong _lastNs;
        private double _nextRepeatAt;
        private double _retryAt;
        private int _failureCount;
        private string _inactiveReason;

        private bool IsShuttingDown
            => Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge(gameObject.scene);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _active = null;

        private void OnEnable()
        {
            _inactiveReason = null;
            Application.quitting += CleanupNative;
        }

        private void OnDisable()
        {
            Application.quitting -= CleanupNative;
            StopPublishing();
        }

        private void FixedUpdate() => PublishIfDue();

        private void Update() => PublishIfDue();

        private void PublishIfDue()
        {
            if (!TryGetClockTime(out var nowNs))
            {
                StopPublishing();
                return;
            }

            // Nodes that start while game time is stopped also need one message to get a valid time.
            var now = Time.realtimeSinceStartupAsDouble;
            var repeats = _lastNs != 0UL && now >= _nextRepeatAt;
            if ((nowNs <= _lastNs && !repeats) || now < _retryAt)
                return;

            try
            {
                if (!EnsurePublisher())
                    return;

                _message.UnixNanoseconds = nowNs;
                _publisher.Publish(_message);
                _active = this;
                _lastNs = nowNs;
                _nextRepeatAt = now + RepeatIntervalSeconds;
                _failureCount = 0;
            }
            catch (Exception exception)
            {
                // Another instance can take over until this one tries again.
                StopPublishing();
                _retryAt = now + RetryIntervalSeconds;
                if (_failureCount++ % WarningInterval == 0)
                    Debug.LogWarning("[Foxglove][R2FU] Publishing /clock failed: " + exception.Message, this);
            }
        }

        private bool TryGetClockTime(out ulong nowNs)
        {
            nowNs = 0UL;
            if (IsShuttingDown)
                return false;

            var manager = _manager;
            if (manager == null && Ros2NativeOutputPolicy.CountActiveManagers(out manager) > 1)
            {
                WarnInactive(
                    "/clock is not published because several FoxgloveManagers use ROS2 For Unity. "
                    + "Assign the one to follow to Manager on this Clock Publisher.");
                return false;
            }
            if (!Ros2NativeOutputPolicy.HasActiveProvider(manager))
                return false;
            if (!manager.FollowsGameTime)
            {
                WarnInactive(
                    "/clock is not published because FoxgloveManager does not follow Unity game time. "
                    + "Set Time Source to Simulation, and do not use MCAP replay or playback control.");
                return false;
            }

            if (_active != null && _active != this)
            {
                WarnInactive("Another Clock Publisher already publishes /clock. This one waits until the other one stops.");
                return false;
            }

            _inactiveReason = null;
            nowNs = manager.NowNs;
            return true;
        }

        private bool EnsurePublisher()
        {
            if (_publisher != null && !_publisher.IsDisposed && _ros2Unity != null && _ros2Unity.Ok())
                return true;

            StopPublishing();
            if (!Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(gameObject.scene))
                return false;

            if (_ros2Unity == null && !TryGetComponent(out _ros2Unity))
            {
                // Let Unity call Start on the new component before it creates a node.
                _ros2Unity = gameObject.AddComponent<ROS2UnityComponent>();
                return false;
            }

            if (!_ros2Unity.Ok())
                throw new InvalidOperationException("The ROS2 For Unity runtime is not ready.");

            _node = _ros2Unity.CreateNode("u2f_clock_" + unchecked((uint)GetInstanceID()).ToString("x8"));
            _publisher = _node.CreatePublisher<Ros2ForUnityClockMessage>(ClockTopic);
            _message = new Ros2ForUnityClockMessage();
            return true;
        }

        private void StopPublishing()
        {
            CleanupNative();
            if (_active == this)
                _active = null;
        }

        private void CleanupNative()
        {
            _publisher = null;
            _message?.Dispose();
            _message = null;
            if (_node == null)
                return;

            RemoveNode(_ros2Unity, _node);
            _node = null;
        }

        /// <summary>
        /// Removes the node together with its publisher. A callback on the same executor can hold them for any time,
        /// so this keeps trying, also after the Clock Publisher is disabled or destroyed.
        /// </summary>
        private static async void RemoveNode(ROS2UnityComponent ros2Unity, ROS2Node node)
        {
            try
            {
                var ownerThreadId = Environment.CurrentManagedThreadId;
                if (ros2Unity != null)
                    ros2Unity.TryRemoveNode(node);
                else
                    node.TryDispose();

                // The component releases a node in use later, but only while it is active. TryDispose can block for
                // a moment, so it is not called at once. A released node has no clock, also after a native error.
                while (node.clock != null)
                {
                    await Task.Delay(NodeRemovalRetryMilliseconds);

                    // Unity continues on the main thread. No other thread can release the node.
                    if (Environment.CurrentManagedThreadId != ownerThreadId)
                        return;

                    node.TryDispose();
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private void WarnInactive(string reason)
        {
            if (_inactiveReason == reason)
                return;

            _inactiveReason = reason;
            Debug.LogWarning("[Foxglove][R2FU] " + reason, this);
        }
    }
}
#endif
