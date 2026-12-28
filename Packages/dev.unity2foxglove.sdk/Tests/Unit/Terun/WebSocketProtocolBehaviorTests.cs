using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class WebSocketProtocolBehaviorTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(4)]
        public void InboundFramesAreBoundedBeforeAllocation(int configuredLimit)
        {
            Assert.Equal(4 * 1024 * 1024, new ManagedWebSocketOptions().MaxInboundFrameBytes);
            int limit = configuredLimit > 0 ? configuredLimit : 4 * 1024 * 1024;
            foreach (int length in new[] { limit, limit + 1 })
            {
                using var stream = new MemoryStream();
                stream.WriteByte(0x82);
                if (length <= 125)
                    stream.WriteByte((byte)(0x80 | length));
                else
                {
                    stream.WriteByte(0xFF);
                    for (int shift = 56; shift >= 0; shift -= 8)
                        stream.WriteByte((byte)((ulong)length >> shift));
                }
                long headerLength = stream.Length;
                if (length == limit)
                    stream.Write(new byte[4 + length], 0, 4 + length);
                stream.Position = 0;
                using var connection = new WsConnection(null, stream, 8, 1024, configuredLimit);
                var frame = connection.ReadFrame(out var result);
                Assert.Equal(length == limit ? WsFrameReadResult.Success : WsFrameReadResult.MessageTooBig, result);
                if (length == limit)
                {
                    Assert.NotNull(frame);
                    Assert.Equal(length, frame.Payload.Length);
                    Assert.Equal(stream.Length, stream.Position);
                }
                else
                {
                    Assert.Null(frame);
                    Assert.Equal(headerLength, stream.Position);
                }
            }
        }

        [Fact]
        public void EstablishedIdleTimeoutHasABoundedDefault()
        {
            Assert.Equal(
                ManagedWebSocketOptions.DefaultEstablishedIdleTimeoutMs,
                new ManagedWebSocketOptions().EstablishedIdleTimeoutMs);
            Assert.Equal(
                ManagedWebSocketOptions.DefaultEstablishedIdleTimeoutMs,
                ManagedWebSocketOptions.NormalizeEstablishedIdleTimeoutMs(0));
            Assert.Equal(
                125,
                ManagedWebSocketOptions.NormalizeEstablishedIdleTimeoutMs(125));
        }

        [Fact]
        public void DeclaredOversizedFrameIsRejectedBeforePayloadRead()
        {
            var bytes = new byte[2 + 8 + 4];
            bytes[0] = 0x82;
            bytes[1] = 0xFF;
            bytes[2] = 0x00; bytes[3] = 0x00; bytes[4] = 0x00; bytes[5] = 0x00;
            bytes[6] = 0x00; bytes[7] = 0x01; bytes[8] = 0x00; bytes[9] = 0x00;
            using var stream = new MemoryStream(bytes);
            var result = WsFrameCodec.ReadFrame(stream, out _, 1024);
            Assert.Equal(WsFrameReadResult.MessageTooBig, result);
            Assert.Equal(10, stream.Position);
        }

        [Fact]
        public void ConfiguredInboundLimitCannotExceedHardFrameCeiling()
        {
            var declaredLength = (ulong)WsFrameCodec.MaxPayloadBytes + 1UL;
            var bytes = new byte[2 + 8];
            bytes[0] = 0x82;
            bytes[1] = 0xFF;
            for (var shift = 56; shift >= 0; shift -= 8)
                bytes[2 + (56 - shift) / 8] = (byte)(declaredLength >> shift);

            using var stream = new MemoryStream(bytes);
            var result = WsFrameCodec.ReadFrame(
                stream,
                out _,
                WsFrameCodec.MaxPayloadBytes * 2);

            Assert.Equal(WsFrameReadResult.MessageTooBig, result);
            Assert.Equal(10, stream.Position);
        }

        [Theory]
        [InlineData("valid", true, "HTTP/1.1 101")]
        [InlineData("http10", false, "")]
        [InlineData("missing-host", false, "HTTP/1.1 400")]
        [InlineData("duplicate-host", false, "")]
        [InlineData("duplicate-protocol", false, "")]
        [InlineData("protocol-case", false, "HTTP/1.1 400")]
        [InlineData("protocol-list", true, "HTTP/1.1 101")]
        public void HandshakeEnforcesHttpHostDuplicateAndSubprotocolGuards(string scenario, bool accepted, string response)
        {
            string request = HandshakeRequest();
            if (scenario == "http10") request = request.Replace("HTTP/1.1", "HTTP/1.0");
            if (scenario == "missing-host") request = request.Replace("Host: localhost\r\n", "");
            if (scenario == "duplicate-host") request = request.Replace("Host: localhost\r\n", "Host: localhost\r\nhOsT: other\r\n");
            if (scenario == "duplicate-protocol") request = request.Replace("Sec-WebSocket-Protocol: ", "sec-websocket-protocol: foxglove.websocket.v1\r\nSec-WebSocket-Protocol: ");
            if (scenario == "protocol-case") request = request.Replace("foxglove.websocket.v1", "FOXGLOVE.WEBSOCKET.V1");
            if (scenario == "protocol-list") request = request.Replace("foxglove.websocket.v1", "other, foxglove.websocket.v1");
            AssertHandshake(request, new ManagedWebSocketOptions(), accepted, response);
        }

        [Theory]
        [InlineData("X-Mode: preview\r\n", true)]
        [InlineData("X Mode: preview\r\n", false)]
        [InlineData("X-Mode : preview\r\n", false)]
        [InlineData("X-Mode\r\n", false)]
        public void HandshakeValidatesExtensionFieldSyntax(string extension, bool accepted)
            => AssertHandshake(HandshakeRequest(extraHeaders: extension), new ManagedWebSocketOptions(),
                accepted, accepted ? "HTTP/1.1 101" : "");

        [Theory]
        [InlineData(false, "", "", false, "HTTP/1.1 403")]
        [InlineData(true, "", "", false, "HTTP/1.1 403")]
        [InlineData(false, "secret", "secret", false, "HTTP/1.1 403")]
        [InlineData(true, "secret", "", false, "HTTP/1.1 401")]
        [InlineData(true, "secret", "wrong", false, "HTTP/1.1 401")]
        [InlineData(true, "secret", "secret", true, "HTTP/1.1 101")]
        [InlineData(true, "secret", "secret", false, "HTTP/1.1 403", "NuLl")]
        public void NullOriginRequiresExplicitOptInAndValidToken(bool allow, string configuredToken, string suppliedToken, bool accepted, string response, string origin = "null")
        {
            var request = HandshakeRequest("/?token=" + suppliedToken, $"Origin: {origin}\r\n");
            AssertHandshake(request, new ManagedWebSocketOptions { AllowOpaqueOrigin = allow, SharedToken = configuredToken }, accepted, response);
        }

        [Fact]
        public void OversizedDataPreservesExistingQueueWithoutDisconnecting()
        {
            var queue = new WsSendQueue(4, 8);
            var first = queue.Enqueue(new QueuedFrame(2, new byte[] { 1, 2 }, FramePriority.Data));
            var oversized = queue.Enqueue(new QueuedFrame(2, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, FramePriority.Data));
            Assert.True(first.Accepted);
            Assert.False(oversized.Accepted);
            Assert.False(oversized.ShouldDisconnect);
            Assert.Equal(1, queue.GetSnapshot().QueuedDataFrames);
            Assert.Equal(2, queue.QueuedBytes);
            Assert.Equal(1, oversized.DroppedDataFrames);
        }

        [Fact]
        public async Task BinarySendCopiesCallerBuffer()
        {
            using var stream = new ProbeStream(Array.Empty<byte>());
            using var connection = new WsConnection(null, stream, 8, 1024);
            var bytes = new byte[] { 1, 2, 3 };
            Assert.True(connection.SendBinary(bytes, FramePriority.Data).Accepted);
            bytes[0] = 99;
            connection.StartSendLoop(null, CancellationToken.None);
            await stream.Flushed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new byte[] { 0x82, 3, 1, 2, 3 }, stream.Output.ToArray());
        }

        [Fact]
        public async Task SendFailureCallbackDoesNotWaitForItsOwnSendLoop()
        {
            using var stream = new ProbeStream(Array.Empty<byte>()) { FailWrites = true };
            using var connection = new WsConnection(null, stream, 8, 1024);
            var observed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.StartSendLoop(() => observed.TrySetResult(connection.WaitForSendLoop(TimeSpan.FromMilliseconds(50))), CancellationToken.None);
            Assert.True(connection.SendBinary(new byte[] { 1 }, FramePriority.Data).Accepted);
            Assert.True(await observed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(connection.WaitForSendLoop(TimeSpan.FromSeconds(5)));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task TransportObserversAreInvokedIndividually(bool throwOnConnect)
        {
            using var backend = new ManagedWsBackend();
            var connected = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
            var disconnected = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
            var text = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var binary = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.OnClientConnected += _ => { if (throwOnConnect) throw new InvalidOperationException("connect observer"); };
            backend.OnClientConnected += id => connected.TrySetResult(id);
            backend.OnClientDisconnected += _ => throw new InvalidOperationException("disconnect observer");
            backend.OnClientDisconnected += id => disconnected.TrySetResult(id);
            backend.OnTextReceived += (_, _) => throw new InvalidOperationException("text observer");
            backend.OnTextReceived += (_, value) => text.TrySetResult(value);
            backend.OnBinaryReceived += (_, _) => throw new InvalidOperationException("binary observer");
            backend.OnBinaryReceived += (_, value) => binary.TrySetResult(value);
            backend.Start("127.0.0.1", 0);
            var listener = (TcpListener)typeof(ManagedWsBackend).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(backend);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new ClientWebSocket();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            client.Options.AddSubProtocol("foxglove.websocket.v1");
            await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token);
            uint id = await connected.Task.WaitAsync(timeout.Token);
            if (!throwOnConnect)
            {
                await client.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("hello")), WebSocketMessageType.Text, true, timeout.Token);
                Assert.Equal("hello", await text.Task.WaitAsync(timeout.Token));
                await client.SendAsync(new ArraySegment<byte>(new byte[] { 7, 8 }), WebSocketMessageType.Binary, true, timeout.Token);
                Assert.Equal(new byte[] { 7, 8 }, await binary.Task.WaitAsync(timeout.Token));
                client.Abort();
            }
            Assert.Equal(id, await disconnected.Task.WaitAsync(timeout.Token));
        }

        [Fact]
        public async Task BroadcastDoesNotPrecedeServerInfoDuringClientPublication()
        {
            using var backend = new ManagedWsBackend();
            var callbackStarted = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseCallback = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.OnClientConnected += id =>
            {
                callbackStarted.TrySetResult(id);
                releaseCallback.Task.GetAwaiter().GetResult();
                backend.SendText(id, "{\"op\":\"serverInfo\"}");
            };

            backend.Start("127.0.0.1", 0);
            var listener = (TcpListener)typeof(ManagedWsBackend).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(backend);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new ClientWebSocket();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            client.Options.AddSubProtocol("foxglove.websocket.v1");
            await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token);
            await callbackStarted.Task.WaitAsync(timeout.Token);

            var firstFrameTask = ReceiveMessageAsync(client, timeout.Token);
            backend.BroadcastDataBinary(new byte[] { 0x01 });
            backend.BroadcastText("{\"op\":\"advertise\",\"topic\":\"/during-publication\"}");
            await Task.WhenAny(firstFrameTask, Task.Delay(1000));
            var prePublicationFrame = firstFrameTask.Status == TaskStatus.RanToCompletion;

            releaseCallback.TrySetResult(true);
            var firstFrame = await firstFrameTask.WaitAsync(timeout.Token);
            Assert.False(prePublicationFrame);
            Assert.Equal(WebSocketMessageType.Text, firstFrame.Type);
            Assert.Contains("\"op\":\"serverInfo\"", Encoding.UTF8.GetString(firstFrame.Payload), StringComparison.Ordinal);
            var controlFrame = await ReceiveMessageAsync(client, timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, controlFrame.Type);
            Assert.Contains("/during-publication", Encoding.UTF8.GetString(controlFrame.Payload), StringComparison.Ordinal);
            client.Abort();
        }

        [Fact]
        public async Task PublicationControlOverflowDisconnectsTheClient()
        {
            using var backend = new ManagedWsBackend(new ManagedWebSocketOptions
            {
                MaxQueuedFramesPerClient = 1,
                MaxQueuedBytesPerClient = 1024
            });
            var callbackStarted = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseCallback = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var disconnected = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.OnClientConnected += id =>
            {
                callbackStarted.TrySetResult(id);
                releaseCallback.Task.GetAwaiter().GetResult();
            };
            backend.OnClientDisconnected += id => disconnected.TrySetResult(id);

            backend.Start("127.0.0.1", 0);
            var listener = (TcpListener)typeof(ManagedWsBackend).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(backend);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new ClientWebSocket();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            client.Options.AddSubProtocol("foxglove.websocket.v1");
            await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token);
            var clientId = await callbackStarted.Task.WaitAsync(timeout.Token);

            backend.BroadcastText("{\"op\":\"advertise\",\"topic\":\"/first\"}");
            backend.BroadcastText("{\"op\":\"advertise\",\"topic\":\"/overflow\"}");
            backend.BroadcastText("{\"op\":\"advertise\",\"topic\":\"/overflow-again\"}");
            releaseCallback.TrySetResult(true);

            Assert.Equal(clientId, await disconnected.Task.WaitAsync(timeout.Token));
            Assert.Equal(1, backend.GetStatsSnapshot().ControlOverflowDisconnects);
        }

        [Fact]
        public async Task BroadcastTextDeliversMessageToMultipleClients()
        {
            using var backend = new ManagedWsBackend();
            var connectedCount = 0;
            var bothConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.OnClientConnected += _ =>
            {
                if (Interlocked.Increment(ref connectedCount) == 2)
                    bothConnected.TrySetResult(true);
            };

            backend.Start("127.0.0.1", 0);
            var listener = (TcpListener)typeof(ManagedWsBackend).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(backend);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client1 = new ClientWebSocket();
            using var client2 = new ClientWebSocket();
            client1.Options.AddSubProtocol("foxglove.websocket.v1");
            client2.Options.AddSubProtocol("foxglove.websocket.v1");
            await client1.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token);
            await client2.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token);
            await bothConnected.Task.WaitAsync(timeout.Token);

            const string payload = "{\"op\":\"advertise\",\"topic\":\"/multi-client\"}";
            var receive1 = ReceiveMessageAsync(client1, timeout.Token);
            var receive2 = ReceiveMessageAsync(client2, timeout.Token);
            backend.BroadcastText(payload);

            var frame1 = await receive1.WaitAsync(timeout.Token);
            var frame2 = await receive2.WaitAsync(timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, frame1.Type);
            Assert.Equal(WebSocketMessageType.Text, frame2.Type);
            Assert.Equal(payload, Encoding.UTF8.GetString(frame1.Payload));
            Assert.Equal(payload, Encoding.UTF8.GetString(frame2.Payload));
            client1.Abort();
            client2.Abort();
        }

        [Fact]
        public void DisposeCompletesPendingCloseWait()
        {
            using var stream = new ProbeStream(Array.Empty<byte>());
            using var connection = new WsConnection(null, stream, 8, 1024);
            connection.Dispose();
            Assert.False(connection.WaitForCloseReceived(TimeSpan.Zero));
        }

        [Fact]
        public void PeerCloseCompletesCloseWaitSuccessfully()
        {
            using var stream = new ProbeStream(Array.Empty<byte>());
            using var connection = new WsConnection(null, stream, 8, 1024);
            connection.MarkCloseReceived();
            Assert.True(connection.WaitForCloseReceived(TimeSpan.Zero));
        }

        private static async Task<(WebSocketMessageType Type, byte[] Payload)> ReceiveMessageAsync(
            ClientWebSocket client,
            CancellationToken cancellationToken)
        {
            var buffer = new byte[1024];
            using var payload = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                payload.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            return (result.MessageType, payload.ToArray());
        }

        private static string HandshakeRequest(string target = "/", string extraHeaders = "") =>
            $"GET {target} HTTP/1.1\r\nHost: localhost\r\nConnection: Upgrade\r\nUpgrade: websocket\r\n" +
            "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n" +
            "Sec-WebSocket-Protocol: foxglove.websocket.v1\r\n" + extraHeaders + "\r\n";

        private static void AssertHandshake(string request, ManagedWebSocketOptions options, bool accepted, string response)
        {
            using var stream = new ProbeStream(Encoding.ASCII.GetBytes(request));
            var handler = new WsHandshakeHandler(options, new HashSet<string>(StringComparer.OrdinalIgnoreCase), new object(), null);
            var result = handler.Handshake(stream);
            Assert.Equal(accepted, result.accepted);
            Assert.Equal(accepted ? "foxglove.websocket.v1" : null, result.subprotocol);
            string actualResponse = Encoding.ASCII.GetString(stream.Output.ToArray());
            if (response.Length == 0) Assert.Equal("", actualResponse);
            else Assert.StartsWith(response, actualResponse);
        }

        private sealed class ProbeStream : Stream
        {
            private readonly MemoryStream _input;
            public readonly MemoryStream Output = new MemoryStream();
            public readonly TaskCompletionSource<bool> Flushed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public bool FailWrites;
            public ProbeStream(byte[] input) => _input = new MemoryStream(input);
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count) => _input.Read(buffer, offset, count);
            public override int ReadByte() => _input.ReadByte();
            public override void Write(byte[] buffer, int offset, int count)
            {
                if (FailWrites) throw new IOException("injected stream failure");
                Output.Write(buffer, offset, count);
            }
            public override void Flush() => Flushed.TrySetResult(true);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                if (disposing) { _input.Dispose(); Output.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
