// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Publishes the optional TF anchor that belongs to a PointCloud2 frame.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class Ros2ForUnityPackedPointCloudBridge
    {
        private sealed partial class Binding
        {
            private string DescribeTfAnchor()
            {
                if (!_source.PublishPackedPointCloudTfAnchor)
                    return "disabled";

                var parentFrame = _source.PackedPointCloudTfParentFrame;
                var childFrame = _source.PackedPointCloudTfChildFrame;
                if (string.IsNullOrWhiteSpace(parentFrame)
                    || string.IsNullOrWhiteSpace(childFrame)
                    || string.Equals(parentFrame, childFrame, StringComparison.Ordinal))
                {
                    return "skipped parent=" + parentFrame + " child=" + childFrame;
                }

                return TfAnchorTopic + " " + parentFrame + "->" + childFrame;
            }

            private void PrewarmTfAnchorPublisher()
            {
                if (!_source.PublishPackedPointCloudTfAnchor || _node == null || _tfAnchorPublisher != null)
                    return;

                var parentFrame = _source.PackedPointCloudTfParentFrame;
                var childFrame = _source.PackedPointCloudTfChildFrame;
                if (string.IsNullOrWhiteSpace(parentFrame)
                    || string.IsNullOrWhiteSpace(childFrame)
                    || string.Equals(parentFrame, childFrame, StringComparison.Ordinal))
                {
                    return;
                }

                try
                {
                    _tfAnchorPublisher = _node.CreatePublisher<tf2_msgs.msg.TFMessage>(TfAnchorTopic);
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("Unable to create ROS2 PointCloud2 TF anchor publisher for " + childFrame + ": " + ex.Message);
                }
            }

            private void PublishTfAnchor(PackedPointCloudFrame frame)
            {
                if (!_source.PublishPackedPointCloudTfAnchor || _node == null)
                    return;

                var parentFrame = _source.PackedPointCloudTfParentFrame;
                var childFrame = _source.PackedPointCloudTfChildFrame;
                if (string.IsNullOrWhiteSpace(parentFrame)
                    || string.IsNullOrWhiteSpace(childFrame)
                    || string.Equals(parentFrame, childFrame, StringComparison.Ordinal))
                {
                    return;
                }

                try
                {
                    _tfAnchorPublisher ??= _node.CreatePublisher<tf2_msgs.msg.TFMessage>(TfAnchorTopic);
                    _tfAnchorPublisher.Publish(BuildTfAnchorMessage(frame, parentFrame, childFrame));
                }
                catch (Exception ex)
                {
                    RecordPublishFailure("ROS2 PointCloud2 TF anchor publish failed for " + childFrame + ": " + ex.Message);
                }
            }

            private tf2_msgs.msg.TFMessage BuildTfAnchorMessage(
                PackedPointCloudFrame frame,
                string parentFrame,
                string childFrame)
            {
                var unixNs = frame == null ? 0UL : frame.UnixNs;
                ResolveDynamicTfAnchor(out var translation, out var rotation);

                var rosTime = Ros2ForUnityRosTime.ToBuiltinTime(unixNs);
                _tfAnchorTransform.Header.Stamp.Sec = rosTime.Sec;
                _tfAnchorTransform.Header.Stamp.Nanosec = rosTime.Nanosec;
                _tfAnchorTransform.Header.Frame_id = parentFrame;
                _tfAnchorTransform.Child_frame_id = childFrame;
                _tfAnchorTransform.Transform.Translation.X = translation.x;
                _tfAnchorTransform.Transform.Translation.Y = translation.y;
                _tfAnchorTransform.Transform.Translation.Z = translation.z;
                _tfAnchorTransform.Transform.Rotation.X = rotation.x;
                _tfAnchorTransform.Transform.Rotation.Y = rotation.y;
                _tfAnchorTransform.Transform.Rotation.Z = rotation.z;
                _tfAnchorTransform.Transform.Rotation.W = rotation.w;
                return _tfAnchorMessage;
            }

            private void ResolveDynamicTfAnchor(out Vector3 translation, out Quaternion rotation)
            {
                var pose = PackedPointCloudTfAnchorResolver.Resolve(
                    _source.transform.position.x,
                    _source.transform.position.y,
                    _source.transform.position.z,
                    _source.transform.rotation.x,
                    _source.transform.rotation.y,
                    _source.transform.rotation.z,
                    _source.transform.rotation.w,
                    _source.PackedPointCloudTfTranslation.x,
                    _source.PackedPointCloudTfTranslation.y,
                    _source.PackedPointCloudTfTranslation.z,
                    _source.PackedPointCloudTfRotationRos.x,
                    _source.PackedPointCloudTfRotationRos.y,
                    _source.PackedPointCloudTfRotationRos.z,
                    _source.PackedPointCloudTfRotationRos.w);
                translation = new Vector3(pose.TranslationX, pose.TranslationY, pose.TranslationZ);
                rotation = new Quaternion(pose.RotationX, pose.RotationY, pose.RotationZ, pose.RotationW);
            }
        }
    }
}
#endif
