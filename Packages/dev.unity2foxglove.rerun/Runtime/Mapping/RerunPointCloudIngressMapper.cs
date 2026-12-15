// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.RerunSDK.Core;
using Numeric = Unity.FoxgloveSDK.Schemas.PointCloud.PointCloudPackedNumericType;

namespace Unity.FoxgloveSDK.Rerun
{
    internal static class RerunPointCloudIngressMapper
    {
        internal static bool FitsQueue(int pointCount, long queueBudget)
            => Math.Max(1024L, pointCount * 32L) <= queueBudget;

        internal static bool TryConvert(PackedPointCloudFrame cloud, long queueBudget,
            out RerunPoint3DValue[] points, out string reason, bool unityLeftHanded = false)
        {
            points = null;
            reason = "Unsupported point layout. Expected little-endian XYZ and optional rgb, rgba or intensity.";
            if (!BitConverter.IsLittleEndian || cloud.ValidCount == 0)
                return false;
            PointCloudPackedField x = null, y = null, z = null, color = null, intensity = null;
            foreach (var field in cloud.Fields)
            {
                switch (field.Name)
                {
                    case "x": x = field; break;
                    case "y": y = field; break;
                    case "z": z = field; break;
                    case "rgba":
                    case "rgb": color = field; break;
                    case "intensity": intensity = field; break;
                }
            }
            if (!ValidField(x, cloud.PointStep) || !ValidField(y, cloud.PointStep) || !ValidField(z, cloud.PointStep))
                return false;
            if (color != null)
            {
                if ((color.Type != Numeric.Uint32 && color.Type != Numeric.Float32)
                    || color.Offset + 4L > cloud.PointStep)
                    return false;
            }
            else if (intensity != null && !ValidField(intensity, cloud.PointStep))
                return false;

            if (!FitsQueue(cloud.ValidCount, queueBudget))
            {
                reason = "Point cloud exceeds the Rerun queue budget.";
                return false;
            }
            var values = new RerunPoint3DValue[cloud.ValidCount];
            var data = cloud.Data;
            for (int i = 0; i < values.Length; i++)
            {
                var offset = i * (int)cloud.PointStep;
                var forward = Read(data, offset, x);
                var left = Read(data, offset, y);
                var up = Read(data, offset, z);
                if (!Finite(forward) || !Finite(left) || !Finite(up))
                {
                    reason = "Point cloud contains non-finite coordinates.";
                    return false;
                }
                uint rgba = 0xffffffff;
                if (color != null)
                {
                    var packed = BitConverter.ToUInt32(data, offset + (int)color.Offset);
                    rgba = (packed << 8) | (color.Name == "rgba" ? packed >> 24 : 255u);
                }
                else if (intensity != null)
                {
                    var value = Read(data, offset, intensity);
                    if (!Finite(value))
                    {
                        reason = "Point cloud contains non-finite intensity.";
                        return false;
                    }
                    var gray = (uint)Math.Min(255f, Math.Max(0f, value));
                    rgba = gray * 0x01010100u | 255u;
                }
                values[i] = unityLeftHanded
                    ? new RerunPoint3DValue(forward, left, -up, rgba, 0.01f)
                    : new RerunPoint3DValue(-left, up, -forward, rgba, 0.01f);
            }
            points = values;
            reason = string.Empty;
            return true;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool ValidField(PointCloudPackedField field, uint step)
        {
            if (field == null)
                return false;
            var width = field.Type switch
            {
                Numeric.Uint8 or Numeric.Int8 => 1,
                Numeric.Uint16 or Numeric.Int16 => 2,
                Numeric.Uint32 or Numeric.Int32 or Numeric.Float32 => 4,
                Numeric.Float64 => 8,
                _ => 0
            };
            return width > 0 && field.Offset + (long)width <= step;
        }

        private static float Read(byte[] data, int offset, PointCloudPackedField field)
        {
            offset += (int)field.Offset;
            return field.Type switch
            {
                Numeric.Uint8 => data[offset],
                Numeric.Int8 => unchecked((sbyte)data[offset]),
                Numeric.Uint16 => BitConverter.ToUInt16(data, offset),
                Numeric.Int16 => BitConverter.ToInt16(data, offset),
                Numeric.Uint32 => BitConverter.ToUInt32(data, offset),
                Numeric.Int32 => BitConverter.ToInt32(data, offset),
                Numeric.Float64 => (float)BitConverter.ToDouble(data, offset),
                _ => BitConverter.ToSingle(data, offset)
            };
        }
    }
}
