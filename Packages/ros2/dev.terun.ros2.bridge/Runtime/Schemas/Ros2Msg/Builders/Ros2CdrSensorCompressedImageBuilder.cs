// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Schemas/Ros2Msg/Builders
// Purpose: ROS 2 CDR builder for standard sensor_msgs/msg/CompressedImage payloads.

using System;

namespace Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg
{
    /// <summary>Builds CDR payloads for standard ROS 2 sensor_msgs/msg/CompressedImage.</summary>
    public static class Ros2CdrSensorCompressedImageBuilder
    {
        /// <summary>ROS2 schema name serialized by this CompressedImage CDR builder.</summary>
        public const string SchemaName = "sensor_msgs/msg/CompressedImage";

        /// <summary>Serialize a compressed image with a ROS 2 Header, format, and byte data.</summary>
        public static byte[] Serialize(ulong unixNs, string frameId, byte[] data, string format)
            => SerializeOwned(unixNs, frameId, data, format).ToArray();

        /// <summary>Like <c>Serialize</c>, but returns the only copy of the payload, in <paramref name="sendBuffer"/> if there is one.</summary>
        internal static ReadOnlyMemory<byte> SerializeOwned(
            ulong unixNs, string frameId, byte[] data, string format, Ros2BridgeSendBuffer sendBuffer = null)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            format = string.IsNullOrWhiteSpace(format) ? "jpeg" : format;
            // The payload keeps this buffer, so it must not grow.
            var capacity = 32
                           + Ros2CdrWriter.GetMaximumStringBytes(frameId)
                           + Ros2CdrWriter.GetMaximumStringBytes(format)
                           + data.Length;
            var writer = sendBuffer == null
                ? new Ros2CdrWriter(capacity)
                : new Ros2CdrWriter(sendBuffer.Rent(capacity));
            Ros2CdrGeometryWriter.WriteTime(writer, unixNs);
            writer.WriteString(frameId);
            writer.WriteString(format);
            writer.WriteByteArray(data);
            return writer.Detach();
        }
    }
}
