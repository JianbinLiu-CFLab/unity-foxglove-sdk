// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Genuine runtime behavior tests closing Plan 230-P2 protocol, recording, replay, and registry coverage gaps.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class ProtocolAndRuntimeLifecycleBehaviorTests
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

        [Fact]
        public void RuntimeStopDetachesRecorderExactlyOnceBeforeSessionDispose()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "runtime-stop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var mcapPath = Path.Combine(tempDir, "stop-order.mcap");
            try
            {
                var transport = new LifecycleEventStubTransport();
                var detachFromTransportCount = 0;
                var fileClosedBeforeSessionDispose = false;
                var recorderClearedBeforeSessionDispose = false;
                FoxgloveSession activeSession = null;
                var recorderField = typeof(FoxgloveSession).GetField(
                    "_recorder",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(recorderField);

                transport.OnClientConnectedRemoved = () =>
                {
                    detachFromTransportCount++;
                    recorderClearedBeforeSessionDispose = recorderField.GetValue(activeSession) == null;
                    try
                    {
                        using var exclusive = new FileStream(mcapPath, FileMode.Open, FileAccess.Read, FileShare.None);
                        fileClosedBeforeSessionDispose = exclusive.Length > 0;
                    }
                    catch (IOException)
                    {
                        fileClosedBeforeSessionDispose = false;
                    }
                };

                using (var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry()))
                {
                    runtime.EnableRecording(mcapPath);
                    runtime.Start("runtime-stop-session", "127.0.0.1", 0);
                    activeSession = runtime.Session;
                    Assert.NotNull(activeSession);

                    activeSession.RegisterChannel(new AdvertiseChannel
                    {
                        Id = 1,
                        Topic = "/lifecycle/ch",
                        Encoding = "json",
                        SchemaName = "std_msgs/String",
                        Schema = "{}",
                        SchemaEncoding = "jsonschema"
                    });
                    activeSession.Publish(1, Encoding.UTF8.GetBytes("{\"data\":\"ok\"}"), 1_000_000UL);

                    runtime.Stop();
                    Assert.Null(runtime.Session);
                    Assert.Equal(1, detachFromTransportCount);
                    Assert.True(recorderClearedBeforeSessionDispose,
                        "RecordingController must detach and clear session._recorder strictly before session.Dispose().");
                    Assert.True(fileClosedBeforeSessionDispose,
                        "MCAP recorder handle must be finalized and closed strictly before session.Dispose().");

                    // Verify finalized MCAP immediately after the first Stop(), before runtime.Dispose().
                    long sizeAfterFirstStop;
                    using (var stream = new FileStream(mcapPath, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        sizeAfterFirstStop = stream.Length;
                        using var reader = new McapIndexedReader(stream, leaveOpen: true);
                        var messages = reader.ReadMessages();
                        Assert.Single(messages);
                        Assert.Equal(1_000_000UL, messages[0].LogTime);
                    }

                    // Second Stop() must remain idempotent without detaching again or modifying the MCAP file.
                    runtime.Stop();
                    Assert.Equal(1, detachFromTransportCount);
                    Assert.Equal(sizeAfterFirstStop, new FileInfo(mcapPath).Length);
                }
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void RecordingControllerDetachClearsSessionAtomicallyAndIsIdempotent()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "recording-detach-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var mcapPath = Path.Combine(tempDir, "atomic-detach.mcap");
            try
            {
                var transport = new LifecycleEventStubTransport();
                var parameters = new FoxgloveParameterStore();
                parameters.Register("gain", new JValue(1.0), "float64", writable: true);
                using (var session = new FoxgloveSession("recording-detach-session", transport, schemaRegistry: new DefaultSchemaRegistry()))
                using (var controller = new RecordingController(null, new SystemClock()))
                {
                    controller.Enable(mcapPath);
                    controller.AttachToSession(parameters, session);
                    Assert.True(controller.IsEnabled);

                    parameters.Register("gain2", new JValue(2.5), "float64", writable: true);
                    controller.DetachFromSession();
                    controller.DetachFromSession();

                    // After detach, further parameter updates must not write to the closed recorder.
                    parameters.Register("after_detach", new JValue(9.9), "float64", writable: true);
                }

                using var stream = File.OpenRead(mcapPath);
                using var reader = new McapIndexedReader(stream, leaveOpen: true);
                var metadataRecords = reader.MetadataIndexes
                    .Select(index => reader.ReadMetadata(index))
                    .Where(record => record != null)
                    .ToList();
                var recordedParamNames = metadataRecords
                    .Where(record => string.Equals(record.Name, "foxglove.parameters", StringComparison.Ordinal))
                    .Select(record => JObject.Parse(record.Metadata["value"]))
                    .Select(obj => obj.Property("name", StringComparison.OrdinalIgnoreCase)?.Value?.Value<string>())
                    .Where(name => !string.IsNullOrEmpty(name))
                    .ToList();
                Assert.Contains("gain2", recordedParamNames);
                Assert.DoesNotContain("after_detach", recordedParamNames);

                var snapshotJson = metadataRecords
                    .Where(record => string.Equals(record.Name, "foxglove.parameters.snapshot", StringComparison.Ordinal))
                    .Select(record => record.Metadata["value"])
                    .ToList();
                Assert.All(snapshotJson, json => Assert.DoesNotContain("after_detach", json, StringComparison.Ordinal));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void McapReplayEngineHistoryCapRetainsLatestMessagesAndTickReusesCallerBuffer()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "replay-history-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var mcapPath = Path.Combine(tempDir, "history-cap.mcap");
            try
            {
                // Write messages with intentionally out-of-order timestamps to verify History sorting and capping.
                using (var fs = File.Create(mcapPath))
                using (var recorder = new McapRecorder(fs))
                {
                    recorder.AddChannel(1, "/replay/hist", "json", "replay.Msg", "jsonschema", "{}");
                    foreach (var i in new ulong[] { 5, 2, 8, 1, 7, 3, 6, 4 })
                    {
                        var payload = Encoding.UTF8.GetBytes("{\"i\":" + i + "}");
                        recorder.WriteMessage(1, i * 1_000_000UL, payload);
                    }
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(mcapPath);

                var capped = new List<McapMessage>();
                var returned = engine.History(0UL, 10_000_000UL, capped, maxMessages: 3);
                Assert.Same(capped, returned);
                Assert.Equal(3, capped.Count);
                Assert.Equal(new[] { 6_000_000UL, 7_000_000UL, 8_000_000UL }, capped.Select(m => m.LogTime).ToArray());

                engine.Seek(0UL);
                engine.Play();
                var tickBuffer = new List<McapMessage>(8);
                var tick1 = engine.Tick(3_000_000UL, tickBuffer);
                Assert.Same(tickBuffer, tick1);
                Assert.Equal(new[] { 1_000_000UL, 2_000_000UL, 3_000_000UL }, tick1.Select(m => m.LogTime).ToArray());

                var tick2 = engine.Tick(5_000_000UL, tickBuffer);
                Assert.Same(tickBuffer, tick2);
                Assert.Equal(new[] { 4_000_000UL, 5_000_000UL }, tick2.Select(m => m.LogTime).ToArray());

                // Warm up idle tick and verify caller-buffer identity/capacity are preserved.
                // Note: production McapReplayEngine.SortPending currently passes method group
                // CompareMessages under C# 9.0 (2x delegate allocation ~= 160 bytes per Tick);
                // keeping production code untouched in this test PR, assert bounded overhead.
                _ = engine.Tick(5_000_000UL, tickBuffer);
                var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                var idleTick = engine.Tick(5_000_000UL, tickBuffer);
                var allocAfter = GC.GetAllocatedBytesForCurrentThread();
                Assert.Same(tickBuffer, idleTick);
                Assert.Empty(idleTick);
                Assert.Equal(8, tickBuffer.Capacity);
                Assert.InRange(allocAfter - allocBefore, 0L, 256L);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void McapWriterWritesBufferedRecordsReadableByIndexedReader()
        {
            using var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("mcap-writer-test", "unity2foxglove");
                writer.WriteSchema(1, "mcap.Sample", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
                writer.WriteChannel(1, 1, "/mcap/sample", "json", new Dictionary<string, string>());
                var metaOffset = (ulong)stream.Position;
                writer.WriteMetadata("mcap.meta", new Dictionary<string, string> { { "key", "value" } });
                var metaLength = (ulong)stream.Position - metaOffset;
                writer.WriteMessage(1, 1, 500UL, 500UL, Encoding.UTF8.GetBytes("{\"v\":42}"));
                writer.WriteDataEnd();
                var summaryStart = (ulong)stream.Position;
                writer.WriteSchema(1, "mcap.Sample", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
                writer.WriteChannel(1, 1, "/mcap/sample", "json", new Dictionary<string, string>());
                writer.WriteMetadataIndex(metaOffset, metaLength, "mcap.meta");
                writer.WriteStatistics(1, 1, 1, 0, 1, 0, 500UL, 500UL, new Dictionary<ushort, ulong> { { 1, 1 } });
                writer.WriteFooter(summaryStart, 0UL, 0u);
                writer.WriteMagic();
                writer.Flush();
            }

            stream.Position = 0;
            using var reader = new McapIndexedReader(stream, leaveOpen: true);
            Assert.Single(reader.Schemas);
            Assert.Single(reader.Channels);
            Assert.Single(reader.MetadataIndexes);
            var messages = reader.ReadMessages();
            Assert.Single(messages);
            Assert.Equal("{\"v\":42}", Encoding.UTF8.GetString(messages[0].Data));
        }

        [Fact]
        public void SubscriptionRegistryRemoveChannelRemovesAcrossClientsViaReverseIndex()
        {
            var registry = new SubscriptionRegistry();
            registry.AddSubscription(clientId: 1, subscriptionId: 10, channelId: 100);
            registry.AddSubscription(clientId: 1, subscriptionId: 11, channelId: 200);
            registry.AddSubscription(clientId: 2, subscriptionId: 20, channelId: 100);
            registry.AddSubscription(clientId: 3, subscriptionId: 30, channelId: 300);

            var removed = registry.RemoveChannel(100);

            Assert.Equal(2, removed.Count);
            Assert.Contains((1u, 10u, 100u), removed);
            Assert.Contains((2u, 20u, 100u), removed);
            Assert.Empty(registry.RemoveChannel(100));
            Assert.Single(registry.RemoveChannel(200));
            Assert.Single(registry.RemoveChannel(300));
        }

        [Fact]
        public void ConnectionGraphRegistryGetSnapshotReturnsIsolatedTopologyCopy()
        {
            var graph = new ConnectionGraphRegistry();
            graph.AddPublishedTopic("/robot/odom", "pub-1");
            graph.AddSubscribedTopic("/robot/cmd", "sub-1");
            graph.AddAdvertisedService("/robot/reset", "srv-1");

            var snapshot = graph.GetSnapshot();
            graph.AddPublishedTopic("/robot/late", "pub-2");
            graph.AddPublishedTopic("/robot/odom", "pub-extra");
            graph.RemovePublishedTopic("/robot/odom", "pub-1");
            graph.AddSubscribedTopic("/robot/cmd", "sub-extra");
            graph.AddAdvertisedService("/robot/reset", "srv-extra");

            Assert.Single(snapshot.PublishedTopics);
            Assert.Equal("/robot/odom", snapshot.PublishedTopics[0].Name);
            Assert.Equal(new[] { "pub-1" }, snapshot.PublishedTopics[0].PublisherIds);
            Assert.Single(snapshot.SubscribedTopics);
            Assert.Equal("/robot/cmd", snapshot.SubscribedTopics[0].Name);
            Assert.Equal(new[] { "sub-1" }, snapshot.SubscribedTopics[0].SubscriberIds);
            Assert.Single(snapshot.AdvertisedServices);
            Assert.Equal("/robot/reset", snapshot.AdvertisedServices[0].Name);
            Assert.Equal(new[] { "srv-1" }, snapshot.AdvertisedServices[0].ProviderIds);
        }

        /// <summary>Service call terminal state is immutable, Unregister clears handlers, and duplicate pending call ids are rejected.</summary>
        [Fact]
        public void ServiceCallTerminalStateUnregisterAndDuplicatePendingIdGuardHold()
        {
            var call = new FoxgloveServiceCall();
            call.Complete("json", new byte[] { 1 });
            call.Fail("late failure");
            call.Complete("json", new byte[] { 2 });

            Assert.True(call.IsCompleted);
            Assert.Null(call.FailureMessage);
            Assert.Equal(new byte[] { 1 }, call.ResponsePayload);

            var registry = new FoxgloveServiceRegistry();
            var id = registry.Register(
                new ServiceDescriptor { Name = "/demo", Type = "demo" },
                _ => JToken.Parse("{}"));
            Assert.NotNull(registry.GetHandler(id));
            Assert.True(registry.Unregister(id));
            Assert.Null(registry.GetHandler(id));

            var firstPayload = Encoding.UTF8.GetBytes("{\"first\":true}");
            var secondPayload = Encoding.UTF8.GetBytes("{\"second\":true}");
            Assert.True(registry.TryEnqueue(1, 10, 7, "json", firstPayload, out var first, out var firstError));
            Assert.NotNull(first);
            Assert.Null(firstError);
            Assert.False(registry.TryEnqueue(2, 10, 7, "json", secondPayload, out var duplicate, out var duplicateError));
            Assert.Null(duplicate);
            Assert.Contains("Duplicate", duplicateError, StringComparison.OrdinalIgnoreCase);

            registry.CompleteResponse(7, 10, "json", Encoding.UTF8.GetBytes("{}"));
            var drained = Assert.Single(registry.DrainCompleted());
            Assert.Equal(1U, drained.ServiceId);
            Assert.Contains("first", Encoding.UTF8.GetString(drained.Payload), StringComparison.Ordinal);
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

        private sealed class LifecycleEventStubTransport : IFoxgloveTransport
        {
            private Action<uint> _onClientConnected;
            public Action OnClientConnectedRemoved;
            public bool IsRunning { get; private set; }
            public int ClientCount => 0;
            public event Action<uint> OnClientConnected
            {
                add => _onClientConnected += value;
                remove
                {
                    _onClientConnected -= value;
                    OnClientConnectedRemoved?.Invoke();
                }
            }
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() => Stop();
        }
    }
}
