// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using UnityEngine;
using Msg = global::Foxglove;
using Result = Unity.FoxgloveSDK.Components.FoxRunTransportPublishResult;

namespace Unity.FoxgloveSDK.Rerun
{
    internal sealed class RerunSensorMapper
    {
        private readonly Dictionary<string, (RerunPinhole Lens, ulong Start)> _lenses =
            new Dictionary<string, (RerunPinhole, ulong)>();
        private readonly Dictionary<string, ulong> _firstOpticalTime = new Dictionary<string, ulong>();

        internal static string UnsupportedMode(Type type)
        {
            if (type == typeof(Msg.RawImage))
                return "Raw RGB images are unsupported. Select JPEG.";
            if (type == typeof(Msg.CompressedVideo))
                return "H.264/H.265 video is unsupported. Select JPEG.";
            if (type == typeof(Msg.CompressedPointCloud))
                return "Draco is unsupported. Select raw point cloud output.";
            return null;
        }

        internal static bool Supports(Type type)
            => type == typeof(Msg.FrameTransform) || type == typeof(Msg.CameraCalibration)
                || type == typeof(Msg.CompressedImage) || type == typeof(SensorCameraInfoFrame)
                || type == typeof(Msg.PointCloud) || type == typeof(PackedPointCloudFrame)
                || type == typeof(Msg.LaserScan) || type == typeof(ImuNativeFrame)
                || type == typeof(Msg.SceneUpdate) || UnsupportedMode(type) != null;

        internal Result Write(RerunOutputSession output, in FoxRunOrdinaryPayloadRequest request,
            RerunTimelineSnapshot time, long queueBudget)
        {
            switch (request.Value)
            {
                case Msg.SceneUpdate scene:
                    return RerunScenePrimitiveMapper.Write(output, scene, request.Topic, time, queueBudget);
                case Msg.PointCloud cloud:
                    return RerunRangeSensorMapper.Cloud(output, cloud, request.Topic, time, queueBudget, request.UnityLeftHanded);
                case PackedPointCloudFrame packed:
                    return RerunRangeSensorMapper.Packed(output, packed, request.Topic, time, queueBudget, request.UnityLeftHanded);
                case Msg.LaserScan scan:
                    return RerunRangeSensorMapper.Scan(output, scan, request.Topic, time, queueBudget);
                case ImuNativeFrame imu:
                    if (string.IsNullOrWhiteSpace(imu.FrameId))
                        return Result.Rejected("IMU requires a frame.");
                    var path = "sensors/imu/" + RerunIngressMapper.FrameSegment(imu.FrameId)
                        + "/" + RerunIngressMapper.FrameSegment(request.Topic.Trim('/'));
                    return RerunIngressMapper.PublishImu(output, path, imu, time);
                case Msg.FrameTransform transform:
                    return Transform(output, transform, request.UnityLeftHanded, time);
                case Msg.CameraCalibration calibration:
                    return Calibration(output, calibration.FrameId, calibration.Width, calibration.Height,
                        calibration.DistortionModel, calibration.D, calibration.K, time, request.LogTimeNs);
                case SensorCameraInfoFrame info:
                    return Calibration(output, info.FrameId, info.Width, info.Height,
                        info.DistortionModel, info.D, info.K, time, request.LogTimeNs);
                case Msg.CompressedImage image:
                    return Image(output, image, request.Topic, time, request.LogTimeNs, queueBudget);
                default:
                    return Result.Rejected(UnsupportedMode(request.Value.GetType()) ?? "Unsupported Rerun sensor value.");
            }
        }

        internal static string SensorPath(string frameId, string kind, string topic)
            => FramePath(frameId) + "/" + kind + "/" + RerunIngressMapper.FrameSegment(topic.Trim('/'));

        private static string FramePath(string id)
            => "frames/" + RerunIngressMapper.FrameSegment(id);

        private static Result Transform(RerunOutputSession output, Msg.FrameTransform value,
            bool unityLeftHanded, RerunTimelineSnapshot time)
        {
            if (string.IsNullOrWhiteSpace(value.ParentFrameId) || string.IsNullOrWhiteSpace(value.ChildFrameId)
                || value.ChildFrameId == value.ParentFrameId || value.Translation == null || value.Rotation == null)
                return Result.Rejected("FrameTransform requires distinct parent and child frames and a pose.");
            var p = value.Translation;
            var q = value.Rotation;
            var pose = unityLeftHanded
                ? RerunFrameTransformConverter.FromUnity(
                    new Vector3((float)p.X, (float)p.Y, (float)p.Z),
                    new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W))
                : new Pose(new Vector3((float)-p.Y, (float)p.Z, (float)-p.X),
                    new Quaternion((float)-q.Y, (float)q.Z, (float)-q.X, (float)q.W));
            if (!RerunFrameTransformConverter.IsValid(pose))
                return Result.Rejected("FrameTransform requires finite coordinates and a unit quaternion.");
            return Enqueued(output, output.WriteTransform3D(FramePath(value.ChildFrameId),
                pose.position.x, pose.position.y, pose.position.z,
                pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w,
                time, "tf#/" + FramePath(value.ParentFrameId)));
        }

        private Result Image(RerunOutputSession output, Msg.CompressedImage image, string topic,
            RerunTimelineSnapshot time, ulong stamp, long queueBudget)
        {
            if (string.IsNullOrWhiteSpace(image.FrameId) || string.IsNullOrWhiteSpace(topic.Trim('/'))
                || !(string.Equals(image.Format, "jpeg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(image.Format, "jpg", StringComparison.OrdinalIgnoreCase))
                || image.Data.Length < 4 || image.Data[0] != 0xff || image.Data[1] != 0xd8
                || image.Data.Length > queueBudget)
                return Result.Rejected("Expected a framed JPEG image within the queue budget.");
            var optical = FramePath(image.FrameId) + "/optical";
            var path = optical + "/pinhole/image/" + RerunIngressMapper.FrameSegment(topic.Trim('/'));
            lock (_firstOpticalTime)
            {
                return Enqueued(output, EnsureOpticalFrame(output, optical, time, stamp)
                    && output.WriteEncodedImage(path, image.Data.ToByteArray(), "image/jpeg", time));
            }
        }

        private Result Calibration(RerunOutputSession output, string frameId, uint width, uint height,
            string model, IReadOnlyList<double> distortion, IReadOnlyList<double> k, RerunTimelineSnapshot time, ulong stamp)
        {
            if (string.IsNullOrWhiteSpace(frameId) || width == 0 || width > int.MaxValue
                || height == 0 || height > int.MaxValue || k.Count != 9
                || k[1] != 0 || k[3] != 0 || k[6] != 0 || k[7] != 0 || k[8] != 1
                || !Finite(k[0]) || !Finite(k[4]) || (float)k[0] <= 0 || (float)k[4] <= 0
                || !Finite(k[2]) || !Finite(k[5]))
                return Result.Rejected("Invalid or unsupported camera intrinsics.");
            if (model.Length != 0 && model != "plumb_bob"
                && model != "none")
                return Result.Rejected("Unsupported camera distortion model.");
            foreach (var coefficient in distortion)
                if (coefficient != 0)
                    return Result.Rejected("Pinhole requires undistorted images.");

            var lens = new RerunPinhole((int)width, (int)height,
                (float)k[0], (float)k[4], (float)k[2], (float)k[5]);
            var optical = FramePath(frameId) + "/optical";
            lock (_firstOpticalTime)
            {
                var hasLens = _lenses.TryGetValue(optical, out var cached);
                var previous = cached.Lens;
                if (hasLens && cached.Start <= stamp && previous.Width == lens.Width
                    && previous.Height == lens.Height && previous.Fx == lens.Fx && previous.Fy == lens.Fy
                    && previous.Cx == lens.Cx && previous.Cy == lens.Cy)
                    return Result.Accepted();
                if (!EnsureOpticalFrame(output, optical, time, stamp)
                    || !output.WritePinhole(optical + "/pinhole", lens, time))
                    return Enqueued(output, false);
                if (!hasLens || stamp >= cached.Start)
                    _lenses[optical] = (lens, stamp);
                return Result.Accepted();
            }
        }

        private bool EnsureOpticalFrame(RerunOutputSession output, string path, RerunTimelineSnapshot time, ulong stamp)
        {
            if (_firstOpticalTime.TryGetValue(path, out var first) && first <= stamp)
                return true;
            if (!output.WriteTransform3D(path, 0, 0, 0, 1, 0, 0, 0, time))
                return false;
            _firstOpticalTime[path] = stamp;
            return true;
        }

        internal static bool Finite(double value) => value >= -float.MaxValue && value <= float.MaxValue;

        internal static Result Enqueued(RerunOutputSession output, bool accepted)
            => accepted ? Result.Accepted()
                : Result.Failed(output.Diagnostics.LastError ?? "Rerun queue rejected sensor sample.");
    }
}
