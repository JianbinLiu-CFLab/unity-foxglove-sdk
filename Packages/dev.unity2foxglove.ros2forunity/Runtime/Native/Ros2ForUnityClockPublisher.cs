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
    public sealed class Ros2ForUnityClockPublisher : GameTimeClockPublisher
    {
        private const int NodeRemovalRetryMilliseconds = 1000;

        private ROS2UnityComponent _ros2Unity;
        private ROS2Node _node;
        private IPublisher<Ros2ForUnityClockMessage> _publisher;
        private Ros2ForUnityClockMessage _message;

        protected override string TransportName => "R2FU";

        private bool IsShuttingDown
            => Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge(gameObject.scene);

        protected override int CountManagers(out FoxgloveManager manager)
        {
            manager = null;
            return IsShuttingDown ? 0 : Ros2NativeOutputPolicy.CountActiveManagers(out manager);
        }

        protected override bool CanPublish(FoxgloveManager manager)
            => !IsShuttingDown && Ros2NativeOutputPolicy.HasActiveProvider(manager);

        protected override bool TryPublish(FoxgloveManager manager, ulong unixNanoseconds)
        {
            if (!EnsurePublisher())
                return false;

            _message.UnixNanoseconds = unixNanoseconds;
            _publisher.Publish(_message);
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

        protected override bool TryReleasePublisher()
        {
            _publisher = null;
            _message?.Dispose();
            _message = null;
            if (_node != null)
                RemoveNode(_ros2Unity, _node);
            _node = null;
            return true;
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
    }
}
#endif
