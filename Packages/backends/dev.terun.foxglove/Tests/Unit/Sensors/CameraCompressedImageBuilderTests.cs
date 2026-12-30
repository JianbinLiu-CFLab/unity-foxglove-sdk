// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Camera CompressedImage protobuf builder output matches the official message.

using System.Linq;
using Foxglove.Schemas;
using Google.Protobuf;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>Camera CompressedImage builder fields and serialized protobuf payload.</summary>
    [Trait("Domain", "Sensors")]
    public sealed class CameraCompressedImageBuilderTests
    {
        [Fact]
        public void BuilderProducesOfficialCompressedImageWithRawJpegBytes()
        {
            var jpeg = new byte[] { 0xff, 0xd8, 0x11, 0x22, 0xff, 0xd9 };
            const ulong unixNs = 1_234_567_890UL;

            var message = CameraCompressedImageBuilder.Create(unixNs, "unity_camera", jpeg, "jpeg");
            Assert.True(((IMessage)message).Descriptor.FullName == "foxglove.CompressedImage", "48A-1: builder returns official CompressedImage message");
            Assert.True(message.Timestamp != null && message.Timestamp.Seconds == 1 && message.Timestamp.Nanos == 234_567_890, "48A-2: protobuf timestamp preserves unix ns");
            Assert.True(message.FrameId == "unity_camera", "48A-3: frame_id is preserved");
            Assert.True(message.Format == "jpeg", "48A-4: image format is preserved");
            Assert.True(message.Data.ToByteArray().SequenceEqual(jpeg), "48A-5: protobuf data stores raw JPEG bytes");

            var payload = CameraCompressedImageBuilder.Serialize(unixNs, "unity_camera", jpeg, "jpeg");
            var parsed = Foxglove.CompressedImage.Parser.ParseFrom(payload);
            Assert.True(parsed.Data.ToByteArray().SequenceEqual(jpeg), "48A-6: serialized protobuf payload roundtrips raw JPEG bytes");
            Assert.True(payload.Length >= jpeg.Length, "48A-7: serialized protobuf payload contains the JPEG data bytes");
        }
    }
}
