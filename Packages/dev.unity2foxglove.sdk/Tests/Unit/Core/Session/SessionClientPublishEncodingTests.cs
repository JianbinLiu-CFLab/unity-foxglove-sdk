// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core/Session
// Purpose: Verifies advertised client encoding reaches the session inbound callback.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core.Session
{
    public sealed class SessionClientPublishEncodingTests
    {
        [Fact]
        public void AdvertisedEncodingsReachInboundCallbackAndUnknownChannelsAreRejected()
        {
            var transport = new ClientPublishTransport();
            var received = new List<(uint client, uint channel, string topic, string encoding, string payload)>();
            using var session = new FoxgloveSession("session-client-encoding", transport);
            session.EnableProtobuf();
            session.OnClientMessageWithEncoding += (client, channel, topic, encoding, payload) =>
                received.Add((client, channel, topic, encoding, Encoding.UTF8.GetString(payload)));

            transport.ReceiveText(11,
                "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/phase175/json\",\"encoding\":\"json\"},{\"id\":2,\"topic\":\"/phase175/protobuf\",\"encoding\":\"protobuf\"}]}");
            transport.ReceiveBinary(11, ClientMessageFrame(1, "json-payload"));
            transport.ReceiveBinary(11, ClientMessageFrame(2, "protobuf-payload"));
            transport.ReceiveBinary(11, ClientMessageFrame(3, "must-not-dispatch"));
            transport.ReceiveText(12, "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/other\",\"encoding\":\"json\"}]}");
            transport.ReceiveBinary(12, ClientMessageFrame(1, "other-payload"));

            Assert.Collection(
                received,
                message =>
                {
                    Assert.Equal("/phase175/json", message.topic);
                    Assert.Equal((11u, 1u), (message.client, message.channel));
                    Assert.Equal("json", message.encoding);
                    Assert.Equal("json-payload", message.payload);
                },
                message =>
                {
                    Assert.Equal("/phase175/protobuf", message.topic);
                    Assert.Equal((11u, 2u), (message.client, message.channel));
                    Assert.Equal("protobuf", message.encoding);
                    Assert.Equal("protobuf-payload", message.payload);
                },
                message => Assert.Equal((12u, 1u, "/other", "json", "other-payload"), message));
        }

        [Fact]
        public void ProtobufClientAdvertiseIsRejectedWhenEncodingIsDisabled()
        {
            var transport = new ClientPublishTransport();
            var received = new List<string>();
            using var session = new FoxgloveSession("session-client-protobuf-disabled", transport);
            session.OnClientMessageWithEncoding += (_, _, _, encoding, _) => received.Add(encoding);
            transport.Connect(11);
            var serverInfo = JObject.Parse(transport.SentTexts[0]);
            Assert.DoesNotContain(
                serverInfo["supportedEncodings"]?.Values<string>() ?? Array.Empty<string>(),
                encoding => string.Equals(encoding, "protobuf", StringComparison.Ordinal));

            transport.ReceiveText(11,
                "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/phase192/protobuf-disabled\",\"encoding\":\"protobuf\"}]}");
            transport.ReceiveBinary(11, ClientMessageFrame(1, "must-not-dispatch"));

            Assert.Empty(received);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MessagePackClientAdvertiseIsAcceptedWhenEncodingIsEnabled(bool useRuntime)
        {
            var transport = new ClientPublishTransport();
            using var direct = useRuntime ? null : new FoxgloveSession("session-client-msgpack", transport);
            using var runtime = useRuntime
                ? new FoxgloveRuntime(transport, new SystemClock(), new Unity.FoxgloveSDK.Schemas.DefaultSchemaRegistry())
                : null;
            direct?.EnableMessageEncoding("msgpack");
            runtime?.EnableMessageEncoding("msgpack");

            for (var generation = 0; generation < (useRuntime ? 2 : 1); generation++)
            {
                runtime?.Start("runtime-client-msgpack", port: 0);
                var session = direct ?? runtime.Session;
                var received = new List<string>();
                transport.SentTexts.Clear();
                session.OnClientMessageWithEncoding += (_, _, _, encoding, _) => received.Add(encoding);
                transport.Connect(11);
                var serverInfo = JObject.Parse(transport.SentTexts[0]);
                Assert.Contains("msgpack", serverInfo["supportedEncodings"]!.Values<string>());

                transport.ReceiveText(11,
                    "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/phase185/messagepack/full-duplex\",\"encoding\":\"msgpack\"}]}");
                transport.ReceiveBinary(11, ClientMessageFrame(1, "msgpack-payload"));

                Assert.Equal(new[] { "msgpack" }, received);
                runtime?.Stop();
            }
        }

        [Fact]
        public void ManagerEnablesMessagePackClientEncodingBeforeRuntimeStarts()
        {
            var server = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var enable = server.IndexOf("_runtime.EnableMessageEncoding(MsgPackEncoding);", StringComparison.Ordinal);
            var start = server.IndexOf("_runtime.StartWithSessionSetup(", StringComparison.Ordinal);

            Assert.True(enable >= 0 && enable < start);
        }

        [Fact]
        public void EncodingConfigurationFreezesNewValuesWhenSessionStarts()
        {
            var transport = new ClientPublishTransport();
            using var session = new FoxgloveSession("session-encoding-freeze", transport);
            session.EnableMessageEncoding("protobuf");
            Assert.True(session.IsProtobufEnabled);
            Assert.True(session.IsMessageEncodingEnabled("protobuf"));
            session.EnableProtobuf();
            session.EnableMessageEncoding("cdr");

            session.Start("127.0.0.1", 8765);

            session.EnableProtobuf();
            session.EnableMessageEncoding("CDR");
            Assert.True(session.IsProtobufEnabled);
            Assert.True(session.IsMessageEncodingEnabled("json"));
            Assert.True(session.IsMessageEncodingEnabled("protobuf"));
            Assert.True(session.IsMessageEncodingEnabled("cdr"));
            Assert.False(session.IsMessageEncodingEnabled("mcap"));
            session.EnableMessageEncoding("json");
            session.EnableMessageEncoding("PROTOBUF");
            Assert.Throws<InvalidOperationException>(() => session.EnableMessageEncoding("mcap"));

            var newTransport = new ClientPublishTransport();
            using var newSession = new FoxgloveSession("session-encoding-new-value", newTransport);
            newSession.Start("127.0.0.1", 8766);
            Assert.Throws<InvalidOperationException>(() => newSession.EnableProtobuf());
        }

        [Fact]
        public void RecorderPersistsOriginalInboundPayloadBeforeSubscriberMutation()
        {
            var transport = new ClientPublishTransport();
            using var stream = new MemoryStream();
            using var recorder = new McapRecorder(stream);
            using var session = new FoxgloveSession("session-client-record-order", transport);
            session.SetRecorder(recorder);
            session.OnClientMessageWithEncoding += (_, _, _, _, payload) => payload[0] = (byte)'X';

            transport.ReceiveText(11,
                "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/phase180/input\",\"encoding\":\"json\"}]}");
            transport.ReceiveBinary(11, ClientMessageFrame(1, "original"));
            session.SetRecorder(null);
            recorder.Close();

            stream.Position = 0;
            using var reader = new McapStreamingReader(stream, leaveOpen: true);
            var result = reader.Read();

            Assert.Equal("original", Encoding.UTF8.GetString(Assert.Single(result.Messages).Data));
            Assert.Equal("input", Assert.Single(result.Summary.Channels).Metadata["unity2foxglove.direction"]);
        }

        [Fact]
        public async Task UnsubscribeWaitsForAnInFlightPublishBeforeClearingDataQueue()
        {
            var transport = new ClientPublishTransport { BlockDataSends = true };
            using var session = new FoxgloveSession("session-publish-unsubscribe-order", transport);
            session.RegisterChannel(new AdvertiseChannel
            {
                Id = 1,
                Topic = "/phase174/unsubscribe-order",
                Encoding = "json",
                SchemaName = "",
                Schema = ""
            });
            transport.Connect(11);
            transport.ReceiveText(11,
                "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":7,\"channelId\":1}]}" );

            var publish = Task.Run(() => session.Publish(1, new byte[] { 1 }, 1));
            Assert.True(transport.DataSendEntered.Wait(TimeSpan.FromSeconds(5)));

            using var unsubscribeStarted = new ManualResetEventSlim();
            var unsubscribe = Task.Run(() =>
            {
                unsubscribeStarted.Set();
                transport.ReceiveText(11, "{\"op\":\"unsubscribe\",\"subscriptionIds\":[7]}");
            });
            Assert.True(unsubscribeStarted.Wait(TimeSpan.FromSeconds(5)));
            var completed = await Task.WhenAny(unsubscribe, Task.Delay(250));
            Assert.NotSame(unsubscribe, completed);

            transport.AllowDataSend.Set();
            await publish;
            await unsubscribe;
            Assert.Equal(1, transport.ClearDataQueueCount);
        }

        [Fact]
        public void AdvertiseAndUnadvertiseShareTheDisconnectLifecycleGate()
        {
            var transport = new ClientPublishTransport();
            var log = FoxgloveSessionWireTests.CaptureSessionWarnings(out var warnings);
            using var session = new FoxgloveSession("session-client-lifecycle", transport, logger: log);
            var lifecycleGate = typeof(FoxgloveSession)
                .GetField("_channelLifecycleLock", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(session);
            Assert.NotNull(lifecycleGate);

            AssertWaitsForLifecycleGate(
                lifecycleGate,
                () => transport.ReceiveText(11,
                    "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/phase187/client\",\"encoding\":\"json\"}]}"));

            AssertWaitsForLifecycleGate(
                lifecycleGate,
                () => transport.ReceiveText(11,
                    "{\"op\":\"unadvertise\",\"channelIds\":[1]}"));

            transport.ReceiveText(11, "{\"op\":\"subscribeConnectionGraph\"}");
            var graphUpdates = transport.SentTexts.FindAll(text => text.Contains("connectionGraphUpdate")).Count;
            Assert.True(graphUpdates > 0);
            transport.ReceiveText(11, "{\"op\":\"unadvertise\",\"channelIds\":null}");
            Assert.Equal(graphUpdates, transport.SentTexts.FindAll(text => text.Contains("connectionGraphUpdate")).Count);
            Assert.Empty(warnings);
        }

        private static void AssertWaitsForLifecycleGate(object lifecycleGate, Action operation)
        {
            using var started = new ManualResetEventSlim();
            using var finished = new ManualResetEventSlim();
            Task task = null;

            Monitor.Enter(lifecycleGate);
            try
            {
                task = Task.Run(() =>
                {
                    started.Set();
                    try
                    {
                        operation();
                    }
                    finally
                    {
                        finished.Set();
                    }
                });

                Assert.True(started.Wait(TimeSpan.FromSeconds(5)), "Concurrent lifecycle operation did not start.");
                Assert.False(
                    finished.Wait(TimeSpan.FromMilliseconds(250)),
                    "Client publish lifecycle operation bypassed the session disconnect gate.");
            }
            finally
            {
                Monitor.Exit(lifecycleGate);
            }

            Assert.True(finished.Wait(TimeSpan.FromSeconds(5)), "Lifecycle operation did not resume after gate release.");
            task.GetAwaiter().GetResult();
        }

        private static byte[] ClientMessageFrame(uint channelId, string payload)
        {
            var payloadBytes = Encoding.UTF8.GetBytes(payload);
            var frame = new byte[5 + payloadBytes.Length];
            frame[0] = ClientOpcode.MessageData;
            BinaryEncoding.WriteU32LE(frame, 1, channelId);
            Buffer.BlockCopy(payloadBytes, 0, frame, 5, payloadBytes.Length);
            return frame;
        }

        private sealed class ClientPublishTransport : IFoxgloveTransport, IClientDataQueueResettableFoxgloveTransport
        {
            public bool IsRunning { get; private set; }
            public bool BlockDataSends { get; set; }
            public ManualResetEventSlim DataSendEntered { get; } = new();
            public ManualResetEventSlim AllowDataSend { get; } = new();
            public int ClearDataQueueCount { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
            public readonly List<string> SentTexts = new();

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Dispose() { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) => SentTexts.Add(json);
            public void SendBinary(uint clientId, byte[] data)
            {
                if (!BlockDataSends)
                    return;
                DataSendEntered.Set();
                AllowDataSend.Wait(TimeSpan.FromSeconds(5));
            }
            public void ClearDataQueue(uint clientId) => ClearDataQueueCount++;
            public void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
            public void Disconnect(uint clientId) => OnClientDisconnected?.Invoke(clientId);
            public void ReceiveText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void ReceiveBinary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);
        }
    }
}
