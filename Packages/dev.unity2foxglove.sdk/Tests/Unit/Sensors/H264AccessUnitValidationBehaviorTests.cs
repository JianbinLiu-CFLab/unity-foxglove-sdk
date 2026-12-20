// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Runtime behavior tests for H.264 Annex-B access-unit validation used by OpenH264 executable checking and sidecar packetization.

using System;
using Foxglove.Schemas.Video;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class H264AccessUnitValidationBehaviorTests
    {
        [Fact]
        public void AcceptsKeyFrameWithSpsPpsAndIdrAndRejectsIncompleteOrNonVclPayloads()
        {
            var sps = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x0A };
            var pps = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x68, 0xCE, 0x38, 0x80 };
            var idr = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x00 };
            var nonIdrSlice = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x41, 0x9A, 0x24, 0x00 };

            Assert.True(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(sps, pps, idr)));
            Assert.True(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(nonIdrSlice));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Array.Empty<byte>()));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(sps, pps)));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(idr));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(sps, idr)));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(pps, idr)));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(new byte[] { 0x11, 0x22, 0x33, 0x44 }));
        }

        private static byte[] Concat(params byte[][] parts)
        {
            var total = 0;
            foreach (var part in parts)
                total += part.Length;
            var buffer = new byte[total];
            var offset = 0;
            foreach (var part in parts)
            {
                Buffer.BlockCopy(part, 0, buffer, offset, part.Length);
                offset += part.Length;
            }
            return buffer;
        }
    }
}
