// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Publishes FrameTransform values of one publisher as /tf messages.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using ROS2;
using Unity.FoxgloveSDK.Schemas;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class Ros2ForUnityTransformNativeBridge
    {
        private sealed partial class Binding
        {
            private void OnFrameTransformReady(FrameTransformMessage frame)
            {
                if (frame == null || !Ros2NativeOutputPolicy.Enabled || _owner.IsShuttingDown)
                    return;

                if (!IsValidFrame(frame))
                    return;

                if (!_owner.TryGetRos2Unity(out var ros2Unity))
                    return;

                if (!TryEnsurePublisher(ros2Unity))
                    return;

                try
                {
                    PopulateTfMessage(_tfMessage, frame);
                    _publisher.Publish(_tfMessage);
                    _warnedPublishFailure = false;
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("ROS2 Transform publish failed for " + DescribeFrame(frame) + ": " + ex.Message);
                }
            }

            private bool TryEnsurePublisher(ROS2UnityComponent ros2Unity)
            {
                if (_owner.IsShuttingDown)
                    return false;

                if (_node != null && _publisher != null)
                    return true;

                if (_node != null || _publisher != null)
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
                        _node = ros2Unity.CreateNode(BuildNodeName(_source, attempt));
                        _publisher = _node.CreatePublisher<tf2_msgs.msg.TFMessage>(TfTopic);
                        _warnedPublishFailure = false;
                        LogReadyOnce();
                        return true;
                    }
                    catch (Exception ex)
                    {
                        lastException = ex;
                        CleanupRos2();

                        if (!CleanupComplete)
                            return false;

                        if (_owner.IsShuttingDown)
                            return false;
                    }
                }

                RecordPublishFailure(
                    "Unable to create ROS2 Transform publisher for " + TfTopic + ": "
                    + (lastException == null ? "unknown failure" : lastException.Message));
                return false;
            }

            private void LogReadyOnce()
            {
                if (_readyLogged)
                    return;

                _readyLogged = true;
                Debug.LogFormat(
                    LogType.Log,
                    LogOption.NoStacktrace,
                    _source,
                    "[Foxglove][R2FU] Transform DDS ready: topic={0} source={1}.",
                    new object[]
                    {
                        TfTopic,
                        _source == null ? "unknown" : _source.Topic
                    });
            }

            private static bool IsValidFrame(FrameTransformMessage frame)
            {
                return frame != null
                       && !string.IsNullOrWhiteSpace(frame.ParentFrameId)
                       && !string.IsNullOrWhiteSpace(frame.ChildFrameId)
                       && !string.Equals(frame.ParentFrameId, frame.ChildFrameId, StringComparison.Ordinal);
            }

            private static void PopulateTfMessage(tf2_msgs.msg.TFMessage message, FrameTransformMessage frame)
            {
                var timestamp = frame.Timestamp;
                var sec = timestamp == null ? 0UL : timestamp.Sec;
                var nsec = timestamp == null ? 0U : timestamp.Nsec;
                var translation = frame.Translation;
                var rotation = frame.Rotation;

                var transform = message.Transforms[0];
                transform.Header.Stamp.Sec = ClampRosTimeSeconds(sec);
                transform.Header.Stamp.Nanosec = Ros2ForUnityRosTime.ClampNanoseconds(sec, nsec);
                transform.Header.Frame_id = frame.ParentFrameId;
                transform.Child_frame_id = frame.ChildFrameId;
                transform.Transform.Translation.X = translation == null ? 0.0 : translation.X;
                transform.Transform.Translation.Y = translation == null ? 0.0 : translation.Y;
                transform.Transform.Translation.Z = translation == null ? 0.0 : translation.Z;
                transform.Transform.Rotation.X = rotation == null ? 0.0 : rotation.X;
                transform.Transform.Rotation.Y = rotation == null ? 0.0 : rotation.Y;
                transform.Transform.Rotation.Z = rotation == null ? 0.0 : rotation.Z;
                transform.Transform.Rotation.W = rotation == null ? 1.0 : rotation.W;
            }

            private static int ClampRosTimeSeconds(ulong seconds)
            {
                if (seconds <= int.MaxValue)
                    return (int)seconds;

                if (!_warnedTimestampClamp)
                {
                    _warnedTimestampClamp = true;
                    Debug.LogWarning(
                        "[Foxglove][R2FU] Transform timestamp seconds exceeded ROS2 builtin_interfaces/Time int32 range; clamping to int.MaxValue.");
                }

                return int.MaxValue;
            }

            private static string DescribeFrame(FrameTransformMessage frame)
                => frame == null
                    ? "unknown"
                    : frame.ParentFrameId + "->" + frame.ChildFrameId;

            private void RecordPublishFailure(string message)
            {
                _publishFailureCount++;
                if (_warnedPublishFailure && _publishFailureCount % WarningIntervalFrames != 0)
                    return;

                _warnedPublishFailure = true;
                Debug.LogWarning("[Foxglove][R2FU] " + message);
            }
        }
    }
}
#endif
