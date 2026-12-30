// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: RFC 6455 frame decoding/rejection, disposal race handling,
//          zero-byte send-queue normalization, and connect-callback failure cleanup.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    /// <summary>Covers frame codec boundaries, disposal races, queue normalization, and connect failure cleanup.</summary>
    [Trait("Domain", "Transport")]
    public sealed class WebSocketFrameAndQueueEdgeTests
    {
        [Fact]
        public void FrameCodecDecodesMaskedBinaryAndContinuationFrames()
        {
            var payload = Encoding.UTF8.GetBytes("known masked client frame");
            var frame = ReadFrameFromBytes(BuildClientFrame(WsOpcode.Binary, payload, masked: true, fin: true));

            Assert.NotNull(frame);
            Assert.True(frame.Fin);
            Assert.Equal(WsOpcode.Binary, frame.Opcode);
            Assert.True(frame.Payload.SequenceEqual(payload));

            var continuation = ReadFrameFromBytes(BuildClientFrame(0x0, Encoding.UTF8.GetBytes("tail"), masked: true, fin: true));
            Assert.NotNull(continuation);
            Assert.Equal(WsOpcode.Continuation, continuation.Opcode);
        }

        [Fact]
        public void FrameCodecRejectsInvalidClientFramesAndOversizedHeaderBeforeMask()
        {
            var unmasked = BuildClientFrame(WsOpcode.Text, Encoding.UTF8.GetBytes("unmasked"), masked: false, fin: true);
            using (var unmaskedStream = new MemoryStream(unmasked))
            {
                var first = (byte)unmaskedStream.ReadByte();
                Assert.Equal(
                    WsFrameReadResult.ProtocolError,
                    WsFrameCodec.ReadFrameAfterFirstHeaderByte(unmaskedStream, first, out var unmaskedFrame, WsFrameCodec.MaxPayloadBytes));
                Assert.Null(unmaskedFrame);
            }
            Assert.Null(ReadFrameFromBytes(BuildClientFrame(WsOpcode.Ping, Encoding.UTF8.GetBytes("x"), masked: true, fin: false)));
            Assert.Null(ReadFrameFromBytes(BuildClientFrame(WsOpcode.Ping, new byte[126], masked: true, fin: true)));
            Assert.Null(ReadFrameFromBytes(BuildClientFrame(WsOpcode.Text, Encoding.UTF8.GetBytes("hi"), masked: true, fin: true, reservedBits: 0x40)));
            Assert.Null(ReadFrameFromBytes(BuildClientFrame(0x3, Encoding.UTF8.GetBytes("reserved"), masked: true, fin: true)));

            using var oversized = new MemoryStream(BuildOversizedMaskedFrameHeader());
            Assert.False(WsFrameCodec.TryReadFrame(oversized, out var rejected));
            Assert.Null(rejected);
            Assert.Equal(WsFrameCodec.MaxFrameHeaderBytes, oversized.Position);
        }

        [Fact]
        public void FrameCodecTreatsRemoteAbortAggregateAsCleanEnd()
        {
            using var stream = new ThrowingReadStream(
                new AggregateException(
                    new IOException(
                        "Unable to write data to the transport connection.",
                        new SocketException((int)SocketError.ConnectionAborted))));

            Assert.False(WsFrameCodec.TryReadFrame(stream, out var frame));
            Assert.Null(frame);
        }

        [Fact]
        public void ReceiveLoopIgnoresSslStreamDisposalRaceWithoutErrorLog()
        {
            var logger = new ErrorCountLogger();
            using var backend = new ManagedWsBackend(logger);
            using var tcpClient = new TcpClient();
            using var stream = new ThrowingReadStream(new AggregateException(new ObjectDisposedException("MobileAuthenticatedStream")));
            using var conn = new WsConnection(
                tcpClient,
                stream,
                ManagedWebSocketOptions.DefaultMaxQueuedFrames,
                ManagedWebSocketOptions.DefaultMaxQueuedBytes);

            var receiveLoop = typeof(ManagedWsBackend).GetMethod(
                "ReceiveLoop",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(receiveLoop);
            receiveLoop.Invoke(backend, new object[] { 1u, conn, CancellationToken.None });

            Assert.Equal(0, logger.ErrorCount);
        }

        [Fact]
        public void ZeroSendQueueByteLimitFallsBackToUsableDefault()
        {
            var queue = new WsSendQueue(maxFrames: 1, maxQueuedBytes: 0);
            var result = queue.Enqueue(new QueuedFrame(
                WsOpcode.Text,
                Encoding.UTF8.GetBytes(new string('s', 128)),
                FramePriority.Control));

            Assert.True(result.Accepted);
            Assert.False(result.ShouldDisconnect);
            Assert.Equal(128, queue.QueuedBytes);
            Assert.Equal(
                ManagedWebSocketOptions.DefaultMaxQueuedBytes,
                ManagedWebSocketOptions.NormalizeMaxQueuedBytes(0));
        }

        [Fact]
        public void QueuedFrameTreatsNullPayloadAsEmptyArray()
        {
            var direct = new QueuedFrame(WsOpcode.Binary, null, FramePriority.Data);
            Assert.NotNull(direct.Payload);
            Assert.Empty(direct.Payload);
            Assert.Equal(0, direct.SizeBytes);

            var prefixed = new QueuedFrame(WsOpcode.Binary, new byte[] { 1, 2 }, null, FramePriority.Data);
            Assert.NotNull(prefixed.Payload);
            Assert.Empty(prefixed.Payload);
            Assert.Equal(2, prefixed.SizeBytes);

            var queue = new WsSendQueue(maxFrames: 2, maxQueuedBytes: 64);
            Assert.True(queue.Enqueue(direct).Accepted);
            Assert.Equal(0, queue.QueuedBytes);
        }

        [Fact]
        public void ExceptionInClientConnectedCallbackDisconnectsRegisteredClient()
        {
            var port = GetFreeTcpPort();
            var logger = new ErrorCountLogger();
            using var backend = new ManagedWsBackend(logger);
            backend.OnClientConnected += _ => throw new InvalidOperationException("connected callback failure");
            backend.Start("127.0.0.1", port);

            using var client = new TcpClient { ReceiveTimeout = 5000, SendTimeout = 5000 };
            client.Connect("127.0.0.1", port);
            using var stream = client.GetStream();
            stream.ReadTimeout = 5000;
            stream.WriteTimeout = 5000;

            var handshake = Encoding.ASCII.GetBytes(
                "GET / HTTP/1.1\r\n"
                + "Host: 127.0.0.1\r\n"
                + "Upgrade: websocket\r\n"
                + "Connection: Upgrade\r\n"
                + "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n"
                + "Sec-WebSocket-Version: 13\r\n"
                + "Sec-WebSocket-Protocol: foxglove.sdk.v1\r\n\r\n");
            stream.Write(handshake, 0, handshake.Length);
            stream.Flush();

            var response = ReadHttpResponse(stream);
            Assert.StartsWith("HTTP/1.1 101", response, StringComparison.Ordinal);
            Assert.True(SpinWait.SpinUntil(() => backend.GetStatsSnapshot().ActiveClientCount == 0, TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void ReceiveLoopReassemblesFragmentedBinaryAcrossPingAndRejectsMalformedSequences()
        {
            var (pingTexts, pingBinaries, pingErrors) = RunReceiveLoop(
                BuildClientFrame(WsOpcode.Binary, new byte[] { 1, 2 }, masked: true, fin: false),
                BuildClientFrame(WsOpcode.Continuation, new byte[] { 3 }, masked: true, fin: false),
                BuildClientFrame(WsOpcode.Ping, Encoding.UTF8.GetBytes("ok"), masked: true, fin: true),
                BuildClientFrame(WsOpcode.Continuation, new byte[] { 4, 5 }, masked: true, fin: true));
            Assert.Empty(pingTexts);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, Assert.Single(pingBinaries));
            Assert.Equal(0, pingErrors);

            var orphan = RunReceiveLoop(BuildClientFrame(WsOpcode.Continuation, Encoding.UTF8.GetBytes("tail"), masked: true, fin: true));
            Assert.Empty(orphan.Texts);
            Assert.Empty(orphan.Binaries);

            var nested = RunReceiveLoop(
                BuildClientFrame(WsOpcode.Text, Encoding.UTF8.GetBytes("start"), masked: true, fin: false),
                BuildClientFrame(WsOpcode.Binary, new byte[] { 9 }, masked: true, fin: true));
            Assert.Empty(nested.Texts);
            Assert.Empty(nested.Binaries);

            var oversized = new List<byte[]> { BuildClientFrame(WsOpcode.Binary, new byte[65535], masked: true, fin: false) };
            for (var i = 0; i < 64; i++)
                oversized.Add(BuildClientFrame(WsOpcode.Continuation, new byte[65535], masked: true, fin: i == 63));
            var oversizedResult = RunReceiveLoop(oversized.ToArray());
            Assert.Empty(oversizedResult.Texts);
            Assert.Empty(oversizedResult.Binaries);

            var tooManyFrames = new List<byte[]> { BuildClientFrame(WsOpcode.Text, Encoding.UTF8.GetBytes("start"), masked: true, fin: false) };
            for (var i = 0; i < ManagedWebSocketOptions.DefaultMaxQueuedFrames; i++)
                tooManyFrames.Add(BuildClientFrame(WsOpcode.Continuation, Array.Empty<byte>(), masked: true, fin: false));
            tooManyFrames.Add(BuildClientFrame(WsOpcode.Continuation, Encoding.UTF8.GetBytes("tail"), masked: true, fin: true));
            var tooManyResult = RunReceiveLoop(tooManyFrames.ToArray());
            Assert.Empty(tooManyResult.Texts);
            Assert.Empty(tooManyResult.Binaries);
        }

        private static (List<string> Texts, List<byte[]> Binaries, int ErrorCount) RunReceiveLoop(params byte[][] frames)
        {
            var input = frames.SelectMany(frame => frame).ToArray();
            using var stream = new BufferedDuplexStream(input);
            var logger = new ErrorCountLogger();
            using var backend = new ManagedWsBackend(logger);
            using var tcpClient = new TcpClient();
            using var conn = new WsConnection(
                tcpClient,
                stream,
                ManagedWebSocketOptions.DefaultMaxQueuedFrames,
                ManagedWebSocketOptions.DefaultMaxQueuedBytes);
            var texts = new List<string>();
            var binaries = new List<byte[]>();
            backend.OnTextReceived += (_, text) => texts.Add(text);
            backend.OnBinaryReceived += (_, data) => binaries.Add(data);

            var receiveLoop = typeof(ManagedWsBackend).GetMethod("ReceiveLoop", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(receiveLoop);
            receiveLoop.Invoke(backend, new object[] { 1u, conn, CancellationToken.None });
            return (texts, binaries, logger.ErrorCount);
        }

        private sealed class BufferedDuplexStream : Stream
        {
            private readonly MemoryStream _input;
            public BufferedDuplexStream(byte[] input) => _input = new MemoryStream(input ?? Array.Empty<byte>());
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => _input.Position; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => _input.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) { }
        }

        private static WsFrame ReadFrameFromBytes(byte[] frameBytes)
        {
            using var stream = new MemoryStream(frameBytes);
            return WsFrameCodec.TryReadFrame(stream, out var frame) ? frame : null;
        }

        private static byte[] BuildClientFrame(byte opcode, byte[] payload, bool masked, bool fin, byte reservedBits = 0)
        {
            using var ms = new MemoryStream();
            ms.WriteByte((byte)((fin ? 0x80 : 0x00) | (reservedBits & 0x70) | opcode));

            var maskFlag = masked ? 0x80 : 0x00;
            if (payload.Length <= 125)
            {
                ms.WriteByte((byte)(maskFlag | payload.Length));
            }
            else
            {
                ms.WriteByte((byte)(maskFlag | 126));
                ms.WriteByte((byte)(payload.Length >> 8));
                ms.WriteByte((byte)payload.Length);
            }

            if (masked)
            {
                var mask = new byte[] { 0x12, 0x34, 0x56, 0x78 };
                ms.Write(mask, 0, mask.Length);
                for (var i = 0; i < payload.Length; i++)
                    ms.WriteByte((byte)(payload[i] ^ mask[i % mask.Length]));
            }
            else
            {
                ms.Write(payload, 0, payload.Length);
            }
            return ms.ToArray();
        }

        private static byte[] BuildOversizedMaskedFrameHeader()
        {
            var length = (ulong)WsFrameCodec.MaxPayloadBytes + 1UL;
            return new byte[]
            {
                (byte)(0x80 | WsOpcode.Binary),
                (byte)(0x80 | 127),
                (byte)(length >> 56),
                (byte)(length >> 48),
                (byte)(length >> 40),
                (byte)(length >> 32),
                (byte)(length >> 24),
                (byte)(length >> 16),
                (byte)(length >> 8),
                (byte)length,
                0x12,
                0x34,
                0x56,
                0x78
            };
        }

        private static string ReadHttpResponse(Stream stream)
        {
            var bytes = new MemoryStream();
            var tail = new byte[4];
            while (true)
            {
                var value = stream.ReadByte();
                if (value < 0)
                    break;
                bytes.WriteByte((byte)value);
                tail[0] = tail[1];
                tail[1] = tail[2];
                tail[2] = tail[3];
                tail[3] = (byte)value;
                if (tail[0] == '\r' && tail[1] == '\n' && tail[2] == '\r' && tail[3] == '\n')
                    break;
            }
            return Encoding.ASCII.GetString(bytes.ToArray());
        }

        private static int GetFreeTcpPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        private sealed class ErrorCountLogger : IFoxgloveLogger
        {
            public int ErrorCount { get; private set; }
            public void LogWarning(string message) { }
            public void LogError(string message) => ErrorCount++;
        }

        private sealed class ThrowingReadStream : Stream
        {
            private readonly Exception _exception;
            public ThrowingReadStream(Exception exception) => _exception = exception;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw _exception;
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) { }
        }
    }
}
