// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit/Runtime
// Purpose: Payload ownership, copy isolation, and streaming writer checks for Ros2BridgeFrame.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed class Ros2BridgeFramePayloadTests
    {
        private const ulong SampleTimeNs = 1_700_140_067_000_000_000UL;

        [Fact]
        public void BridgeFrameOwnedPayloadPathPreservesPublicCopySemantics()
        {
            var payload = new byte[] { 0, 1, 0, 0, 9, 8, 7 };
            var publicFrame = new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/FrameTransform", Ros2BridgeFrame.CdrEncoding, SampleTimeNs, 1, payload);
            payload[4] = 0xff;
            using var publicPayload = new MemoryStream();
            publicFrame.WritePayloadTo(publicPayload);
            Assert.Equal(9, publicPayload.ToArray()[4]);

            var backing = new byte[] { 99, 0, 1, 0, 0, 4, 5, 6, 88 };
            var ownedSlice = new ReadOnlyMemory<byte>(backing, 1, 7);
            var ownedFrame = Ros2BridgeFrame.CreateOwned("/unity/tf", "foxglove_msgs/msg/FrameTransform", Ros2BridgeFrame.CdrEncoding, SampleTimeNs, 2, ownedSlice);
            using var ownedStream = new MemoryStream();
            ownedFrame.WritePayloadTo(ownedStream);
            Assert.True(ownedStream.ToArray().SequenceEqual(new byte[] { 0, 1, 0, 0, 4, 5, 6 }));

            // Owned frames share the caller buffer rather than cloning it.
            backing[5] = 42;
            Assert.Equal(42, ownedFrame.PayloadMemory.Span[4]);
        }

        [Fact]
        public void FrameWriterStreamingOutputMatchesBufferedBytesAndRejectsNullArguments()
        {
            var frame = new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/FrameTransform", Ros2BridgeFrame.CdrEncoding, SampleTimeNs, 7, new byte[] { 0, 1, 0, 0, 9, 8, 7 });
            var bytes = Ros2BridgeFrameWriter.Write(frame);
            using var stream = new MemoryStream();
            Ros2BridgeFrameWriter.Write(frame, stream);
            Assert.True(stream.ToArray().SequenceEqual(bytes));

            Assert.Throws<ArgumentNullException>(() => Ros2BridgeFrameWriter.Write(frame, null));
            Assert.Throws<ArgumentNullException>(() => Ros2BridgeFrameWriter.Write(null, stream));
        }
    }
}
