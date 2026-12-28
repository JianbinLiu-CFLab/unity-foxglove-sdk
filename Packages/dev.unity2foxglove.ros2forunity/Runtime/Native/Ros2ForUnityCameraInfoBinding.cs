// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: CameraInfo and TF anchor DDS binding for ROS2 For Unity.
#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using UnityEngine;
namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class Ros2ForUnityCameraNativeBridge
    {
        private sealed class InfoBinding : BindingBase
        {
            private readonly FoxgloveCameraInfoPublisher _source;
            private IPublisher<sensor_msgs.msg.CameraInfo> _publisher;
            private IPublisher<tf2_msgs.msg.TFMessage> _tfAnchorPublisher;

            internal override bool CleanupComplete
                => base.CleanupComplete
                   && _publisher == null
                   && _tfAnchorPublisher == null;
            private bool _subscribed;

            internal override bool IsActive => _subscribed;

            public InfoBinding(Ros2ForUnityCameraNativeBridge owner, FoxgloveCameraInfoPublisher source, string topic)
                : base(owner, topic)
            {
                _source = source;
            }

            public override void Subscribe()
            {
                if (_subscribed || _source == null)
                    return;

                _source.SensorCameraInfoReady += OnFrameReady;
                _subscribed = true;
            }

            public override bool IsStillEligible()
                => IsEligible(_source) && NormalizeTopic(_source.SensorCameraInfoTopic, DefaultCameraInfoTopic) == Topic;

            public void PrewarmPublisher(ROS2UnityComponent ros2Unity)
            {
                if (ros2Unity == null || _source == null || Owner.IsShuttingDown)
                    return;

                if (TryEnsurePublisher(ros2Unity))
                    PrewarmTfAnchorPublisher();
            }

            public override void Dispose()
            {
                if (_subscribed && _source != null)
                    _source.SensorCameraInfoReady -= OnFrameReady;

                _subscribed = false;
                CleanupRos2();
            }

            private void OnFrameReady(SensorCameraInfoFrame frame)
            {
                if (frame == null || !Ros2NativeOutputPolicy.Enabled || Owner.IsShuttingDown)
                    return;

                if (!Owner.TryGetRos2Unity(out var ros2Unity))
                    return;

                if (!TryEnsurePublisher(ros2Unity))
                    return;

                try
                {
                    PublishTfAnchor(frame);
                    using var message = Ros2ForUnityCameraMessageBuilder.BuildCameraInfo(frame);
                    _publisher.Publish(message);
                    WarnedPublishFailure = false;
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("ROS2 CameraInfo publish failed for " + Topic + ": " + ex.Message);
                }
            }

            private bool TryEnsurePublisher(ROS2UnityComponent ros2Unity)
            {
                if (Owner.IsShuttingDown)
                    return false;

                if (Node != null && _publisher != null)
                    return true;

                if (Node != null || _publisher != null || _tfAnchorPublisher != null)
                {
                    CleanupRos2();
                    if (!CleanupComplete)
                        return false;
                }

                Exception lastException = null;
                for (var attempt = 0; attempt < MaxNodeCreateAttempts; attempt++)
                {
                    try
                    {
                        Node = ros2Unity.CreateNode(BuildNodeName(_source, "info", attempt));
                        _publisher = Node.CreatePublisher<sensor_msgs.msg.CameraInfo>(Topic);
                        WarnedPublishFailure = false;
                        LogReadyOnce();
                        return true;
                    }
                    catch (Exception ex)
                    {
                        lastException = ex;
                        CleanupRos2();

                        if (!CleanupComplete)
                            return false;

                        if (Owner.IsShuttingDown)
                            return false;
                    }
                }

                RecordPublishFailure("Unable to create ROS2 CameraInfo publisher for " + Topic + ": "
                                     + (lastException == null ? "unknown failure" : lastException.Message));
                return false;
            }

            private void LogReadyOnce()
            {
                if (ReadyLogged)
                    return;

                ReadyLogged = true;
                Debug.LogFormat(
                    LogType.Log,
                    LogOption.NoStacktrace,
                    _source,
                    "[Foxglove][R2FU] CameraInfo DDS ready: topic={0} tf={1}.",
                    new object[]
                    {
                        Topic,
                        DescribeTfAnchor()
                    });
            }

            private string DescribeTfAnchor()
            {
                if (!_source.PublishCameraTfAnchor)
                    return "disabled";

                var parentFrame = _source.CameraTfParentFrame;
                var childFrame = _source.CameraTfChildFrame;
                if (string.IsNullOrWhiteSpace(parentFrame)
                    || string.IsNullOrWhiteSpace(childFrame)
                    || string.Equals(parentFrame, childFrame, StringComparison.Ordinal))
                {
                    return "skipped parent=" + parentFrame + " child=" + childFrame;
                }

                return TfAnchorTopic + " " + parentFrame + "->" + childFrame;
            }

            private void PublishTfAnchor(SensorCameraInfoFrame frame)
            {
                if (!_source.PublishCameraTfAnchor || Node == null)
                    return;

                var parentFrame = _source.CameraTfParentFrame;
                var childFrame = _source.CameraTfChildFrame;
                if (string.IsNullOrWhiteSpace(parentFrame)
                    || string.IsNullOrWhiteSpace(childFrame)
                    || string.Equals(parentFrame, childFrame, StringComparison.Ordinal))
                {
                    return;
                }

                try
                {
                    PrewarmTfAnchorPublisher();
                    if (_tfAnchorPublisher == null)
                        return;

                    using var message = BuildTfAnchorMessage(frame, parentFrame, childFrame);
                    _tfAnchorPublisher.Publish(message);
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("ROS2 Camera TF anchor publish failed for " + childFrame + ": " + ex.Message);
                }
            }

            private void PrewarmTfAnchorPublisher()
            {
                if (!_source.PublishCameraTfAnchor || Node == null || _tfAnchorPublisher != null)
                    return;

                var parentFrame = _source.CameraTfParentFrame;
                var childFrame = _source.CameraTfChildFrame;
                if (string.IsNullOrWhiteSpace(parentFrame)
                    || string.IsNullOrWhiteSpace(childFrame)
                    || string.Equals(parentFrame, childFrame, StringComparison.Ordinal))
                {
                    return;
                }

                try
                {
                    _tfAnchorPublisher = Node.CreatePublisher<tf2_msgs.msg.TFMessage>(TfAnchorTopic);
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("Unable to create ROS2 Camera TF anchor publisher for " + childFrame + ": " + ex.Message);
                }
            }

            private tf2_msgs.msg.TFMessage BuildTfAnchorMessage(
                SensorCameraInfoFrame frame,
                string parentFrame,
                string childFrame)
            {
                var translation = _source.CameraTfTranslation;
                var rotation = _source.CameraTfRotation;

                return new tf2_msgs.msg.TFMessage
                {
                    Transforms = new[]
                    {
                        new geometry_msgs.msg.TransformStamped
                        {
                            Header = new std_msgs.msg.Header
                            {
                                Stamp = Ros2ForUnityRosTime.ToBuiltinTime(frame.UnixNs),
                                Frame_id = parentFrame
                            },
                            Child_frame_id = childFrame,
                            Transform = new geometry_msgs.msg.Transform
                            {
                                Translation = new geometry_msgs.msg.Vector3
                                {
                                    X = translation.X,
                                    Y = translation.Y,
                                    Z = translation.Z
                                },
                                Rotation = new geometry_msgs.msg.Quaternion
                                {
                                    X = rotation.X,
                                    Y = rotation.Y,
                                    Z = rotation.Z,
                                    W = rotation.W
                                }
                            }
                        }
                    }
                };
            }

            private void CleanupRos2()
            {
                if (_publisher != null)
                {
                    if (Node == null)
                        return;
                    else
                    {
                        try
                        {
                            if (!Node.RemovePublisher<sensor_msgs.msg.CameraInfo>(_publisher))
                                return;
                            _publisher = null;
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning("[Foxglove][R2FU] CameraInfo cleanup failed: " + ex.Message);
                            return;
                        }
                    }
                }

                if (_tfAnchorPublisher != null)
                {
                    if (Node == null)
                        return;
                    else
                    {
                        try
                        {
                            if (!Node.RemovePublisher<tf2_msgs.msg.TFMessage>(_tfAnchorPublisher))
                                return;
                            _tfAnchorPublisher = null;
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning("[Foxglove][R2FU] CameraInfo TF cleanup failed: " + ex.Message);
                            return;
                        }
                    }
                }

                CleanupNode();
            }
        }
    }
}
#endif
