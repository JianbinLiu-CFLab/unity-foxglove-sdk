// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: WsFrameCodec RFC 6455 client frame rejection tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Protocol")]
    public sealed class WsFrameCodecRejectionTests
    {
        [Fact]
                public void WsFrameCodecRejectsUnmaskedClientFrames()
                {
                    var raw = new byte[] { 0x81, 0x02, (byte)'h', (byte)'i' };
                    using var stream = new MemoryStream(raw);
                    var result = WsFrameCodec.ReadFrame(stream, out var frame, 1024);

                    Assert.Equal(WsFrameReadResult.ProtocolError, result);
                    Assert.Null(frame);
                }

        [Theory]
                [InlineData(0x40)]
                [InlineData(0x20)]
                [InlineData(0x10)]
                public void WsFrameCodecRejectsNonZeroRsvBits(byte rsvBit)
                {
                    var raw = BuildMaskedWebSocketFrame((byte)(0x81 | rsvBit), new byte[] { 0x41 });
                    using var stream = new MemoryStream(raw);
                    var result = WsFrameCodec.ReadFrame(stream, out var frame, 1024);

                    Assert.Equal(WsFrameReadResult.ProtocolError, result);
                    Assert.Null(frame);
                }

        [Theory]
                [InlineData(0x3)]
                [InlineData(0x4)]
                [InlineData(0x5)]
                [InlineData(0x6)]
                [InlineData(0x7)]
                [InlineData(0xB)]
                [InlineData(0xC)]
                [InlineData(0xD)]
                [InlineData(0xE)]
                [InlineData(0xF)]
                public void WsFrameCodecRejectsReservedOpcodes(byte opcode)
                {
                    var raw = BuildMaskedWebSocketFrame((byte)(0x80 | opcode), Array.Empty<byte>());
                    using var stream = new MemoryStream(raw);
                    var result = WsFrameCodec.ReadFrame(stream, out var frame, 1024);

                    Assert.Equal(WsFrameReadResult.ProtocolError, result);
                    Assert.Null(frame);
                }

        [Theory]
                [InlineData(WsOpcode.Close)]
                [InlineData(WsOpcode.Ping)]
                [InlineData(WsOpcode.Pong)]
                public void WsFrameCodecRejectsFragmentedControlFrames(byte controlOpcode)
                {
                    var raw = BuildMaskedWebSocketFrame(controlOpcode, Array.Empty<byte>());
                    using var stream = new MemoryStream(raw);
                    var result = WsFrameCodec.ReadFrame(stream, out var frame, 1024);

                    Assert.Equal(WsFrameReadResult.ProtocolError, result);
                    Assert.Null(frame);
                }

        [Theory]
                [InlineData(WsOpcode.Close)]
                [InlineData(WsOpcode.Ping)]
                [InlineData(WsOpcode.Pong)]
                public void WsFrameCodecRejectsOversizedControlFrames(byte controlOpcode)
                {
                    var raw = BuildMaskedWebSocketFrame((byte)(0x80 | controlOpcode), new byte[126]);
                    using var stream = new MemoryStream(raw);
                    var result = WsFrameCodec.ReadFrame(stream, out var frame, 1024);

                    Assert.Equal(WsFrameReadResult.ProtocolError, result);
                    Assert.Null(frame);
                }

        private static byte[] BuildMaskedWebSocketFrame(byte firstByte, byte[] payload)
                {
                    using var ms = new MemoryStream();
                    ms.WriteByte(firstByte);
                    if (payload.Length <= 125)
                    {
                        ms.WriteByte((byte)(0x80 | payload.Length));
                    }
                    else
                    {
                        ms.WriteByte(0x80 | 126);
                        ms.WriteByte((byte)(payload.Length >> 8));
                        ms.WriteByte((byte)(payload.Length & 0xFF));
                    }

                    var mask = new byte[] { 0x11, 0x22, 0x33, 0x44 };
                    ms.Write(mask, 0, 4);
                    for (var i = 0; i < payload.Length; i++)
                        ms.WriteByte((byte)(payload[i] ^ mask[i & 3]));
                    return ms.ToArray();
                }
    }
}
