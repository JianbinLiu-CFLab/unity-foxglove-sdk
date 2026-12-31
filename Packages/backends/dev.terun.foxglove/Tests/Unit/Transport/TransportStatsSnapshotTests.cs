// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Transport observability stats snapshots (pure-logic checks migrated
//          from Phase36Validation). The two real-socket checks
//          (TestDisconnectedClientDropsRetained, TestRuntimeAccessorLifecycle)
//          intentionally remain in the console runner as integration tests.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    /// <summary>
    /// Transport stats snapshot counters, immutability, and unsupported fallback.
    /// Ported from Phase36Validation (pure-logic subset: 36A, 36B-1..6).
    /// </summary>
    [Trait("Domain", "Transport")]
    public class TransportStatsSnapshotTests
    {
        [Fact]
        public void UnsupportedTransportReturnsUnsupported()
        {
            var fake = new Phase36FakeTransport();
            var runtime = new FoxgloveRuntime(fake, new SystemClock(), new DefaultSchemaRegistry());
            var snap = runtime.GetTransportStatsSnapshot();

            Assert.True(!snap.Supported, "36A-1: unsupported transport returns Supported=false");
            Assert.True(!snap.IsRunning, "36A-1b: unsupported transport reports not running");
            Assert.True(snap.ActiveClientCount == 0, "36A-1c: unsupported transport has 0 clients");
            Assert.True(snap.Clients.Count == 0, "36A-1d: unsupported transport has empty client list");
        }

        [Fact]
        public void EmptyBackendHasZeroCounters()
        {
            var backend = new ManagedWsBackend();
            var snap = backend.GetStatsSnapshot();

            Assert.True(snap.Supported, "36B-1: managed backend snapshot is supported");
            Assert.True(!snap.IsRunning, "36B-1b: not running before start");
            Assert.True(snap.ActiveClientCount == 0, "36B-1c: zero active clients");
            Assert.True(snap.TotalAcceptedClients == 0, "36B-1d: zero accepted");
            Assert.True(snap.TotalDisconnectedClients == 0, "36B-1e: zero disconnected");
            Assert.True(snap.TotalDroppedDataFrames == 0, "36B-1f: zero dropped data");
            Assert.True(snap.ControlOverflowDisconnects == 0, "36B-1g: zero control overflow disconnects");
            Assert.True(snap.TotalQueuedFrames == 0, "36B-1h: zero queued frames");
            Assert.True(snap.TotalQueuedBytes == 0, "36B-1i: zero queued bytes");
        }

        [Fact]
        public void QueueSnapshotCounts()
        {
            var q = new WsSendQueue(maxFrames: 10, maxQueuedBytes: 1024 * 1024);

            q.Enqueue(C(1));
            q.Enqueue(C(2));
            q.Enqueue(D(10));
            q.Enqueue(D(11));
            q.Enqueue(D(12));

            var snap = q.GetSnapshot();
            Assert.True(snap.QueuedFrames == 5, "36B-2: total queued frames");
            Assert.True(snap.QueuedControlFrames == 2, "36B-2b: control frame count");
            Assert.True(snap.QueuedDataFrames == 3, "36B-2c: data frame count");
            Assert.True(snap.QueuedBytes == 5, "36B-2d: queued bytes");
            Assert.True(snap.DroppedDataFrames == 0, "36B-2e: no drops yet");
        }

        [Fact]
        public void DataOverflowIncrementsDropped()
        {
            var q = new WsSendQueue(maxFrames: 3, maxQueuedBytes: 1024 * 1024);
            q.Enqueue(D(1));
            q.Enqueue(D(2));
            q.Enqueue(D(3));
            var result = q.Enqueue(D(4));

            var snap = q.GetSnapshot();
            Assert.True(result.Accepted);
            Assert.Equal(1, result.DroppedDataFrames);
            Assert.Equal(3, snap.QueuedFrames);
            Assert.Equal(1, snap.DroppedDataFrames);
            foreach (var expected in new byte[] { 2, 3, 4 })
            {
                Assert.True(q.TryDequeue(out var next));
                Assert.Equal(expected, next.Payload[0]);
            }
        }

        [Fact]
        public void ControlOverflowDisconnectObservable()
        {
            var q = new WsSendQueue(maxFrames: 2, maxQueuedBytes: 1024 * 1024);
            q.Enqueue(C(1));
            q.Enqueue(C(2));
            var result = q.Enqueue(C(3));

            Assert.True(!result.Accepted, "36B-4: control overflow frame not accepted");
            Assert.True(result.ShouldDisconnect, "36B-4b: control overflow requests disconnect");
            Assert.True(result.DroppedDataFrames == 0, "36B-4c: no data frames were available to drop");
            Assert.Equal(2, q.Count);
        }

        /// <summary>Control traffic evicts data and goes to the front of a full queue.</summary>
        [Fact]
        public void ControlFrameDisplacesDataAndDequeuesFirst()
        {
            var queue = new WsSendQueue(maxFrames: 3, maxQueuedBytes: 1024);
            queue.Enqueue(D(1));
            queue.Enqueue(D(2));
            queue.Enqueue(D(3));

            var result = queue.Enqueue(C(9));
            Assert.True(result.Accepted);
            Assert.Equal(1, result.DroppedDataFrames);
            Assert.Equal(3, queue.Count);
            Assert.True(queue.TryDequeue(out var first));
            Assert.Equal(FramePriority.Control, first.Priority);
            Assert.Equal(9, first.Payload[0]);
        }

        /// <summary>Dropping queued data for a seek preserves the control backlog.</summary>
        [Fact]
        public void ClearingDataPreservesQueuedControlFrames()
        {
            var queue = new WsSendQueue(maxFrames: 4, maxQueuedBytes: 1024);
            queue.Enqueue(D(1));
            queue.Enqueue(C(9));
            queue.Enqueue(D(2));

            Assert.Equal(2, queue.ClearDataFrames());
            Assert.Equal(1, queue.Count);
            Assert.True(queue.TryDequeue(out var remaining));
            Assert.Equal(FramePriority.Control, remaining.Priority);
            Assert.Equal(9, remaining.Payload[0]);
        }

        /// <summary>A frame larger than the byte limit is dropped without evicting valid queued data.</summary>
        [Fact]
        public void OversizedDataFrameDoesNotEvictExistingBacklog()
        {
            var queue = new WsSendQueue(maxFrames: 10, maxQueuedBytes: 4);
            var accepted = new byte[] { 1, 0, 0, 0 };
            Assert.True(queue.Enqueue(new QueuedFrame(WsOpcode.Binary, accepted, FramePriority.Data)).Accepted);

            var result = queue.Enqueue(new QueuedFrame(WsOpcode.Binary, new byte[5], FramePriority.Data));
            Assert.False(result.Accepted);
            Assert.False(result.ShouldDisconnect);
            Assert.Equal(1, result.DroppedDataFrames);
            Assert.Equal(1, queue.Count);
            Assert.Equal(1, queue.DroppedDataFramesSnapshot);
            Assert.True(queue.TryDequeue(out var remaining));
            Assert.Equal(accepted, remaining.Payload);
        }

        /// <summary>Frame headers encode the length at each WebSocket boundary.</summary>
        [Theory]
        [InlineData(125, new byte[] { 0x82, 125 })]
        [InlineData(126, new byte[] { 0x82, 126, 0, 126 })]
        [InlineData(65535, new byte[] { 0x82, 126, 255, 255 })]
        [InlineData(65536, new byte[] { 0x82, 127, 0, 0, 0, 0, 0, 1, 0, 0 })]
        public void BinaryHeaderEncodesTheExactLengthBoundary(int payloadLength, byte[] expected)
        {
            var bytes = new byte[10];
            var length = WsFrameCodec.WriteFrameHeader(WsOpcode.Binary, payloadLength, bytes);
            Assert.Equal(expected, bytes.AsSpan(0, length).ToArray());
        }

        /// <summary>A completed queue drains existing frames and rejects new frames.</summary>
        [Fact]
        public void CompletingTheQueueTwicePreservesFramesForDrain()
        {
            var queue = new WsSendQueue(maxFrames: 2, maxQueuedBytes: 1024);
            queue.Enqueue(D(1));
            queue.Complete();
            queue.Complete();

            Assert.True(queue.IsCompleted);
            Assert.False(queue.Enqueue(D(2)).Accepted);
            Assert.True(queue.TryDequeue(out var remaining));
            Assert.Equal(1, remaining.Payload[0]);
            Assert.False(queue.TryDequeue(out _));
        }

        [Fact]
        public void SnapshotImmutability()
        {
            var q = new WsSendQueue(maxFrames: 10, maxQueuedBytes: 1024 * 1024);
            q.Enqueue(D(1));
            q.Enqueue(D(2));

            var snap1 = q.GetSnapshot();
            Assert.True(snap1.QueuedFrames == 2, "36B-5: snapshot 1 has 2 frames");

            q.Enqueue(D(3));
            q.Enqueue(D(4));

            Assert.True(snap1.QueuedFrames == 2, "36B-5b: old snapshot unchanged after enqueue");

            var snap2 = q.GetSnapshot();
            Assert.True(snap2.QueuedFrames == 4, "36B-5c: new snapshot reflects current state");
        }

        [Fact]
        public void QueueByteCapacityCheckDoesNotOverflowNearIntMax()
        {
            var q = new WsSendQueue(maxFrames: 10, maxQueuedBytes: int.MaxValue);
            var queuedBytes = typeof(WsSendQueue).GetField(
                "_queuedBytes",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(queuedBytes);
            queuedBytes.SetValue(q, int.MaxValue);

            var result = q.Enqueue(D(1));

            Assert.False(result.Accepted);
            Assert.False(result.ShouldDisconnect);
            Assert.Equal(1, result.DroppedDataFrames);
            Assert.Equal(int.MaxValue, q.QueuedBytes);
        }

        [Fact]
        public void SnapshotClientsNotMutable()
        {
            var backend = new ManagedWsBackend();
            var snap = backend.GetStatsSnapshot();
            Assert.True(snap.Supported, "36B-6: managed backend snapshot is supported");
            Assert.True(!(snap.Clients is System.Collections.Generic.List<TransportClientStats>),
                "36B-6b: Clients is not a mutable List");
        }

        [Fact]
        public void LifetimeDroppedDataFramesAreCountedOnceAcrossActiveAndRetiredClient()
        {
            using var backend = new ManagedWsBackend(new ManagedWebSocketOptions
            {
                MaxQueuedFramesPerClient = 1,
                MaxQueuedBytesPerClient = 1024
            });
            using var connection = new WsConnection(new TcpClient(), new MemoryStream(), 1, 1024);
            var clients = Clients(backend);
            clients[1] = connection;

            backend.SendDataBinary(1, new byte[] { 1 });
            backend.SendDataBinary(1, new byte[] { 2 });
            Assert.Equal(1, backend.GetStatsSnapshot().TotalDroppedDataFrames);

            backend.ClearDataQueue(1);
            Assert.Equal(2, backend.GetStatsSnapshot().TotalDroppedDataFrames);

            var disconnect = typeof(ManagedWsBackend).GetMethod(
                "DisconnectClient",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(disconnect);
            disconnect.Invoke(backend, new object[] { 1u, connection, false });

            Assert.Equal(2, backend.GetStatsSnapshot().TotalDroppedDataFrames);
            Assert.Empty(clients);
        }

        [Fact]
        public void LivenessPingEvictionUpdatesLifetimeDropCounter()
        {
            using var backend = new ManagedWsBackend(new ManagedWebSocketOptions
            {
                MaxQueuedFramesPerClient = 1,
                MaxQueuedBytesPerClient = 1024
            });
            using var connection = new WsConnection(new TcpClient(), new MemoryStream(), 1, 1024);
            using var cancellation = new CancellationTokenSource();
            using var pingObserved = new ManualResetEventSlim(false);
            var droppedByPing = -1;

            Assert.True(connection.SendBinary(new byte[] { 1 }, FramePriority.Data).Accepted);
            connection.StartLivenessMonitor(
                timeoutMs: 30,
                onTimeout: cancellation.Cancel,
                onPingEnqueued: result =>
                {
                    droppedByPing = result.DroppedDataFrames;
                    backend.RecordLivenessEnqueueResult(result);
                    pingObserved.Set();
                    cancellation.Cancel();
                },
                parentToken: cancellation.Token);

            Assert.True(pingObserved.Wait(TimeSpan.FromSeconds(2)));
            Assert.Equal(1, droppedByPing);
            Assert.Equal(1, backend.GetStatsSnapshot().TotalDroppedDataFrames);
        }

        [Fact]
        public void AllowedOriginsReturnsIndependentSnapshot()
        {
            using var backend = new ManagedWsBackend();
            backend.AddAllowedOrigin("https://first.example");

            var snapshot = backend.AllowedOrigins;
            backend.AddAllowedOrigin("https://second.example");

            Assert.Single(snapshot);
            Assert.Contains("https://first.example", snapshot);
            Assert.DoesNotContain("https://second.example", snapshot);
        }

        [Fact]
        public void RuntimeStatsSnapshotTracksStartAndStopLifecycle()
        {
            using var runtime = new FoxgloveRuntime();
            Assert.False(runtime.GetTransportStatsSnapshot().IsRunning);

            runtime.Start("stats-lifecycle", "127.0.0.1", 0);
            var running = runtime.GetTransportStatsSnapshot();
            Assert.True(running.IsRunning);
            Assert.True(running.Supported);

            runtime.Stop();
            Assert.False(runtime.GetTransportStatsSnapshot().IsRunning);
        }

        [Fact]
        public void DisconnectedClientDropsAreRetainedInAggregateStats()
        {
            var backend = new ManagedWsBackend(new ManagedWebSocketOptions
            {
                MaxQueuedFramesPerClient = 4,
                MaxQueuedBytesPerClient = 128 * 1024
            });
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("retained-drops", "127.0.0.1", 0);
            runtime.RegisterChannel(new Unity.FoxgloveSDK.Protocol.AdvertiseChannel
            {
                Id = 1,
                Topic = "/retained/drop",
                Encoding = "json",
                SchemaName = string.Empty,
                Schema = string.Empty
            });

            var port = Assert.IsType<int>(backend.BoundPort);
            TcpClient client = null;
            try
            {
                client = ConnectSubscribedRawClient(port, channelId: 1, subscriptionId: 7001);
                Assert.True(SpinWait.SpinUntil(() => runtime.GetTransportStatsSnapshot().ActiveClientCount == 1, TimeSpan.FromSeconds(2)));
                Assert.True(SpinWait.SpinUntil(() => runtime.HasChannelDemand(1), TimeSpan.FromSeconds(2)));

                var payload = new byte[256 * 1024];
                for (var i = 0; i < payload.Length; i++)
                    payload[i] = (byte)(i & 0xff);

                long droppedBeforeDisconnect = 0;
                for (var i = 0; i < 2000; i++)
                {
                    runtime.Publish(1, payload, (ulong)i);
                    if ((i & 15) != 15)
                        continue;

                    droppedBeforeDisconnect = runtime.GetTransportStatsSnapshot().TotalDroppedDataFrames;
                    if (droppedBeforeDisconnect > 0)
                        break;
                }

                Assert.True(droppedBeforeDisconnect > 0);
                client.Dispose();
                client = null;

                Assert.True(SpinWait.SpinUntil(() => runtime.GetTransportStatsSnapshot().ActiveClientCount == 0, TimeSpan.FromSeconds(3)));
                Assert.True(runtime.GetTransportStatsSnapshot().TotalDroppedDataFrames >= droppedBeforeDisconnect);
            }
            finally
            {
                client?.Dispose();
                runtime.Stop();
            }
        }

        private static TcpClient ConnectSubscribedRawClient(int port, uint channelId, uint subscriptionId)
        {
            var client = new TcpClient { SendTimeout = 2000, ReceiveTimeout = 2000 };
            client.Connect("127.0.0.1", port);
            var stream = client.GetStream();
            var key = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
            var request =
                "GET / HTTP/1.1\r\n" +
                $"Host: 127.0.0.1:{port}\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                $"Sec-WebSocket-Key: {key}\r\n" +
                "Sec-WebSocket-Version: 13\r\n" +
                $"Sec-WebSocket-Protocol: {Unity.FoxgloveSDK.Protocol.Subprotocol.SdkV1}\r\n\r\n";
            var requestBytes = System.Text.Encoding.ASCII.GetBytes(request);
            stream.Write(requestBytes, 0, requestBytes.Length);

            var buffer = new byte[4096];
            var offset = 0;
            while (offset < buffer.Length)
            {
                var b = stream.ReadByte();
                if (b < 0)
                    break;
                buffer[offset++] = (byte)b;
                if (offset >= 4 && buffer[offset - 4] == '\r' && buffer[offset - 3] == '\n'
                    && buffer[offset - 2] == '\r' && buffer[offset - 1] == '\n')
                    break;
            }
            Assert.StartsWith("HTTP/1.1 101", System.Text.Encoding.ASCII.GetString(buffer, 0, offset), StringComparison.Ordinal);

            var subscribe = System.Text.Encoding.UTF8.GetBytes(
                "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":" + subscriptionId + ",\"channelId\":" + channelId + "}]}");
            var mask = new byte[] { 0x12, 0x34, 0x56, 0x78 };
            var header = new byte[6];
            header[0] = 0x81;
            header[1] = (byte)(0x80 | subscribe.Length);
            Array.Copy(mask, 0, header, 2, mask.Length);
            for (var i = 0; i < subscribe.Length; i++)
                subscribe[i] ^= mask[i % 4];
            stream.Write(header, 0, header.Length);
            stream.Write(subscribe, 0, subscribe.Length);
            return client;
        }

        private static QueuedFrame D(byte b) =>
            new(WsOpcode.Binary, new[] { b }, FramePriority.Data);

        private static QueuedFrame C(byte b) =>
            new(WsOpcode.Text, new[] { b }, FramePriority.Control);

        private static ConcurrentDictionary<uint, WsConnection> Clients(ManagedWsBackend backend)
        {
            var field = typeof(ManagedWsBackend).GetField(
                "_clients",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            return Assert.IsType<ConcurrentDictionary<uint, WsConnection>>(field.GetValue(backend));
        }

        private sealed class Phase36FakeTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
            public event System.Action<uint> OnClientConnected { add { } remove { } }
            public event System.Action<uint> OnClientDisconnected { add { } remove { } }
            public event System.Action<uint, string> OnTextReceived { add { } remove { } }
            public event System.Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Start(string host, int port) { }
            public void Stop() { }
            public void SendText(uint clientId, string json) { }
            public void BroadcastText(string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastBinary(byte[] data) { }
            public void Dispose() { }
        }
    }
}
