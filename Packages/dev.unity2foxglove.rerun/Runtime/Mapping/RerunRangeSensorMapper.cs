// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Msg = global::Foxglove;
using Result = Unity.FoxgloveSDK.Components.FoxRunTransportPublishResult;

namespace Unity.FoxgloveSDK.Rerun
{
    internal static class RerunRangeSensorMapper
    {
        internal static Result Cloud(RerunOutputSession output, Msg.PointCloud cloud, string topic,
            RerunTimelineSnapshot time, long budget, bool unityLeftHanded)
        {
            var stride = cloud.PointStride;
            if (stride == 0 || cloud.Data.Length == 0 || cloud.Data.Length % stride != 0
                || cloud.Data.Length > budget || !Identity(cloud.Pose))
                return Result.Rejected("Expected a nonempty raw point cloud with a valid stride and identity pose.");
            var count = (int)(cloud.Data.Length / stride);
            if (!RerunPointCloudIngressMapper.FitsQueue(count, budget))
                return Result.Rejected("Point cloud exceeds the Rerun queue budget.");

            var fields = new PointCloudPackedField[cloud.Fields.Count];
            for (var i = 0; i < fields.Length; i++)
            {
                var field = cloud.Fields[i];
                fields[i] = new PointCloudPackedField(field.Name, field.Offset, (PointCloudPackedNumericType)field.Type);
            }
            using var frame = new PackedPointCloudFrame(0, cloud.FrameId, 1, (uint)count, fields, stride,
                cloud.Data.ToByteArray(), true);
            return Packed(output, frame, topic, time, budget, unityLeftHanded);
        }

        internal static Result Packed(RerunOutputSession output, PackedPointCloudFrame frame, string topic,
            RerunTimelineSnapshot time, long budget, bool unityLeftHanded)
        {
            if (string.IsNullOrWhiteSpace(frame.FrameId))
                return Result.Rejected("Point cloud requires a frame.");
            if (!RerunPointCloudIngressMapper.TryConvert(frame, budget, out var values, out var reason,
                    unityLeftHanded, allowMissingRays: true))
                return Result.Rejected(reason);
            return RerunSensorMapper.Enqueued(output, output.WritePoints3D(
                RerunSensorMapper.SensorPath(frame.FrameId, "points", topic), values, time));
        }

        internal static Result Scan(RerunOutputSession output, Msg.LaserScan scan, string topic,
            RerunTimelineSnapshot time, long budget)
        {
            var count = scan.Ranges.Count;
            if (string.IsNullOrWhiteSpace(scan.FrameId) || count == 0 || !Identity(scan.Pose)
                || !RerunSensorMapper.Finite(scan.StartAngle) || !RerunSensorMapper.Finite(scan.EndAngle)
                || !RerunPointCloudIngressMapper.FitsQueue(count, budget))
                return Result.Rejected("Expected a framed LaserScan with finite angles and identity pose within budget.");

            var increment = count == 1 ? 0 : (scan.EndAngle - scan.StartAngle) / (count - 1);
            if (!RerunSensorMapper.Finite(increment) || !RerunSensorMapper.Finite(increment * (count - 1)))
                return Result.Rejected("LaserScan angle span exceeds the supported range.");
            var ranges = new float[count];
            for (var i = 0; i < count; i++)
                ranges[i] = (float)scan.Ranges[i];
            var projected = RerunLaserScanProjection.ProjectToXz(ranges, (float)scan.StartAngle,
                (float)increment, float.Epsilon, float.MaxValue);
            if (projected.Count == 0)
                return Result.Rejected("LaserScan has no finite positive returns.");

            var points = new RerunPoint3DValue[projected.Count];
            for (var i = 0; i < points.Length; i++)
            {
                var p = projected[i];
                if (!RerunSensorMapper.Finite(p.X) || !RerunSensorMapper.Finite(p.Z))
                    return Result.Rejected("LaserScan projected coordinates are not finite.");
                points[i] = new RerunPoint3DValue(-p.Z, 0, -p.X, 0xffffffff, 0.01f);
            }
            return RerunSensorMapper.Enqueued(output, output.WritePoints3D(
                RerunSensorMapper.SensorPath(scan.FrameId, "scan", topic), points, time));
        }

        private static bool Identity(Msg.Pose pose)
            => pose == null || (pose.Position == null
                    || pose.Position.X == 0 && pose.Position.Y == 0 && pose.Position.Z == 0)
                && (pose.Orientation == null || pose.Orientation.X == 0 && pose.Orientation.Y == 0
                    && pose.Orientation.Z == 0 && Math.Abs(pose.Orientation.W) == 1);
    }
}
