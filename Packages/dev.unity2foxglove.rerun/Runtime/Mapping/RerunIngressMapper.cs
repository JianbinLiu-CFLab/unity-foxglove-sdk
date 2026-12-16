// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Numerics;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.RerunSDK.Core;

namespace Unity.FoxgloveSDK.Rerun
{
    internal static class RerunIngressMapper
    {
        internal static FoxRunTransportPublishResult Write(RerunOutputSession output,
            in FoxRunIngressFrame frame, RerunTimelineSnapshot time, long queueBudget)
        {
            if (string.IsNullOrWhiteSpace(frame.Topic?.Trim('/')))
                return FoxRunTransportPublishResult.Rejected("Missing ROS topic.");
            var kind = frame.Cloud != null ? "points" : frame.Image != null ? "image" : "imu";
            var path = new RerunEntityPath("ros2/" + frame.Topic.Trim('/') + "/" + kind
                + "/frame_" + FrameSegment(frame.FrameId)).Value;
            bool accepted;
            if (frame.Cloud != null)
            {
                if (!RerunPointCloudIngressMapper.TryConvert(frame.Cloud, queueBudget, out var points, out var reason))
                    return FoxRunTransportPublishResult.Rejected(reason);
                accepted = output.WritePoints3D(path, points, time);
            }
            else if (frame.Image != null)
            {
                var mime = frame.Image.Format.ToLowerInvariant() switch
                {
                    "jpeg" or "jpg" => "image/jpeg",
                    "png" => "image/png",
                    _ => null
                };
                if (mime == null)
                    return FoxRunTransportPublishResult.Rejected("Expected a JPEG or PNG frame.");
                accepted = output.WriteEncodedImage(path, frame.Image.Data, mime, time);
            }
            else
            {
                var imu = frame.Imu;
                return PublishImu(output, path, imu, time);
            }
            return accepted ? FoxRunTransportPublishResult.Accepted()
                : FoxRunTransportPublishResult.Failed(output.Diagnostics.LastError ?? "Rerun queue rejected sample.");
        }

        internal static FoxRunTransportPublishResult PublishImu(RerunOutputSession output, string path,
            ImuNativeFrame imu, RerunTimelineSnapshot time)
        {
            var norm = imu.Orientation.LengthSquared();
            var rotate = imu.HasOrientation && norm >= 1e-12f && !float.IsInfinity(norm);
            if (!imu.HasAngularVelocity && !imu.HasLinearAcceleration && !rotate)
                return FoxRunTransportPublishResult.Rejected("No available IMU measurements.");
            return WriteImu(output, path, imu, rotate, time)
                ? FoxRunTransportPublishResult.Accepted()
                : FoxRunTransportPublishResult.Failed(output.Diagnostics.LastError ?? "Rerun queue rejected IMU sample.");
        }

        private static bool WriteImu(RerunOutputSession output, string path, ImuNativeFrame imu, bool rotate,
            RerunTimelineSnapshot time)
        {
            if (imu.HasAngularVelocity && !WriteVector(output, path + "/angular_velocity", imu.AngularVelocity, time))
                return false;
            if (imu.HasLinearAcceleration && !WriteVector(output, path + "/linear_acceleration", imu.LinearAcceleration, time))
                return false;
            if (!rotate)
                return true;
            var q = Quaternion.Normalize(imu.Orientation);
            return output.WriteTransform3D(path + "/orientation", 0, 0, 0, -q.Y, q.Z, -q.X, q.W, time);
        }

        private static bool WriteVector(RerunOutputSession output, string path, Vector3 flu, RerunTimelineSnapshot time)
            => output.WriteScalar(path + "/x", -flu.Y, time)
                && output.WriteScalar(path + "/y", flu.Z, time)
                && output.WriteScalar(path + "/z", -flu.X, time);

        internal static string FrameSegment(string frameId)
        {
            var segment = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(frameId ?? string.Empty))
            {
                if (b >= 'A' && b <= 'Z' || b >= 'a' && b <= 'z' || b >= '0' && b <= '9')
                    segment.Append((char)b);
                else
                    segment.Append('_').Append(b.ToString("X2"));
            }
            return segment.ToString();
        }
    }
}
