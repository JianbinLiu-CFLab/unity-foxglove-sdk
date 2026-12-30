// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core/Session
// Purpose: Session batch budgets, channel routing with id 0, client-scoped queue clears,
//          playback-disabled drain replies, op extraction parity, asset bounds, and status wire shape.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core.Session
{
    /// <summary>Covers session hardening, routing, asset bounds, op parsing parity, and status wire format.</summary>
    [Trait("Domain", "Session")]
    public sealed class SessionHardeningAndRoutingTests
    {
        private static readonly byte[] OkPayload = Encoding.UTF8.GetBytes("{\"ok\":true}");

        /// <summary>SubscriptionRegistry deduplicates repeated subscriptions and removes channels cleanly from its reverse index.</summary>
        [Fact]
        public void SubscriptionRegistryDedupesAndRemovesChannelCleanly()
        {
            var registry = new SubscriptionRegistry();
            Assert.True(registry.TryAddSubscriptions(1, new[] { (10U, 42U), (10U, 42U) }, out _, out _));
            var subscribers = registry.GetSubscribersForChannel(42);
            Assert.Single(subscribers);
            Assert.Equal(1U, subscribers[0].clientId);
            Assert.Equal(10U, subscribers[0].subscriptionId);

            var removed = registry.RemoveChannel(42);
            Assert.Single(removed);
            Assert.False(registry.HasSubscribersForChannel(42));
            Assert.Equal(0, registry.ClientCount);
        }

        [Fact]
        public void ClientAdvertiseBatchBudgetAndSchemaSizeRejectAtomically()
        {
            var transport = new RecordingSessionTransport();
            using var session = new FoxgloveSession("adv-budget", transport);
            var received = new List<uint>();
            session.OnClientMessage += (_, channelId, _, _) => received.Add(channelId);
            transport.Connect(7);

            transport.Text(7, JsonConvert.SerializeObject(new Advertise
            {
                Channels = new List<AdvertiseChannel> { new AdvertiseChannel { Id = 1, Topic = "/client/valid", Encoding = "json" } }
            }));
            transport.Binary(7, BuildClientMessageFrame(1, "ok"));
            Assert.Equal(new[] { 1u }, received);
            received.Clear();

            var oversized = Enumerable.Range(2, 300)
                .Select(i => new AdvertiseChannel { Id = (uint)i, Topic = "/client/over/" + i, Encoding = "json" })
                .ToList();
            transport.Text(7, JsonConvert.SerializeObject(new Advertise { Channels = oversized }));
            transport.Binary(7, BuildClientMessageFrame(301, "must-not-route"));
            Assert.Empty(received);

            transport.Binary(7, BuildClientMessageFrame(1, "still-ok"));
            Assert.Equal(new[] { 1u }, received);

            transport.Text(7, JsonConvert.SerializeObject(new Advertise
            {
                Channels = new List<AdvertiseChannel>
                {
                    new AdvertiseChannel
                    {
                        Id = 500,
                        Topic = "/client/huge_schema",
                        Encoding = "json",
                        SchemaName = "Huge",
                        SchemaEncoding = "jsonschema",
                        Schema = new string('x', 1024 * 1024 + 1)
                    }
                }
            }));
            received.Clear();
            transport.Binary(7, BuildClientMessageFrame(500, "must-not-route"));
            Assert.Empty(received);
        }

        [Fact]
        public void ClientSubscribeBatchBudgetRejectsAtomically()
        {
            var transport = new RecordingSessionTransport();
            using var session = new FoxgloveSession("sub-budget", transport);
            transport.Connect(9);

            for (uint i = 1; i <= 1101; i++)
                session.RegisterChannel(new AdvertiseChannel { Id = i, Topic = "/server/" + i, Encoding = "json" });

            transport.Text(9, JsonConvert.SerializeObject(new SubscribeMessage
            {
                Subscriptions = new List<Subscription> { new Subscription { Id = 1, ChannelId = 1 } }
            }));
            session.Publish(1, Encoding.UTF8.GetBytes("{}"), 10);
            Assert.Single(transport.BinariesFor(9));
            transport.ClearBinaries(9);

            var oversized = Enumerable.Range(2, 1100)
                .Select(i => new Subscription { Id = (uint)i, ChannelId = (uint)i })
                .ToList();
            transport.Text(9, JsonConvert.SerializeObject(new SubscribeMessage { Subscriptions = oversized }));
            session.Publish(1101, Encoding.UTF8.GetBytes("{}"), 11);
            Assert.Empty(transport.BinariesFor(9));

            session.Publish(1, Encoding.UTF8.GetBytes("{}"), 12);
            Assert.Single(transport.BinariesFor(9));
        }

        [Fact]
        public void NamedParameterUnsubscribeRemovesEmptyClient()
        {
            var subs = new ParameterSubscriptionRegistry();
            subs.Subscribe(42, new[] { "/param/name" });
            Assert.Contains(42u, subs.GetSubscribedClientIds());
            subs.Unsubscribe(42, new[] { "/param/name" });
            Assert.DoesNotContain(42u, subs.GetSubscribedClientIds());
        }

        [Fact]
        public void ConflictingChannelReregisterPreservesOriginalGraphTopic()
        {
            var transport = new RecordingSessionTransport();
            using var session = new FoxgloveSession("graph-reregister", transport);
            transport.Connect(3);
            transport.Text(3, "{\"op\":\"subscribeConnectionGraph\"}");
            transport.ClearTexts(3);

            session.RegisterChannel(new AdvertiseChannel { Id = 77, Topic = "/topic/old", Encoding = "json" });
            Assert.Throws<InvalidOperationException>(() =>
                session.RegisterChannel(new AdvertiseChannel { Id = 77, Topic = "/topic/new", Encoding = "json" }));

            var graph = transport.TextsFor(3)
                .Select(TryParseJson)
                .LastOrDefault(j => j?["op"]?.ToString() == "connectionGraphUpdate");
            Assert.NotNull(graph);
            Assert.True(HasPublishedTopic(graph, "/topic/old"));
            Assert.False(HasPublishedTopic(graph, "/topic/new"));
        }

        [Fact]
        public void AssetRegistryReadsValidFileAndRejectsOversizedTraversalAndEmptyRoot()
        {
            var root = Path.Combine(Path.GetTempPath(), "terun-asset-bounds-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                File.WriteAllText(Path.Combine(root, "ok.txt"), "asset-ok");
                File.WriteAllBytes(Path.Combine(root, "too-large.bin"), new byte[16]);

                var assets = new FoxgloveAssetRegistry();
                assets.RegisterRoot("package://bounds/", root, maxBytes: 12);

                Assert.True(assets.TryRead("package://bounds/ok.txt", out var bytes, out var error));
                Assert.Equal("asset-ok", Encoding.UTF8.GetString(bytes));
                Assert.True(string.IsNullOrEmpty(error));

                Assert.False(assets.TryRead("package://bounds/too-large.bin", out bytes, out error));
                Assert.Null(bytes);
                Assert.Contains("size limit", error, StringComparison.OrdinalIgnoreCase);

                Assert.False(assets.TryRead("package://bounds/../outside.txt", out bytes, out error));
                Assert.Null(bytes);
                Assert.Contains("Path traversal", error, StringComparison.OrdinalIgnoreCase);

                Assert.Throws<ArgumentException>(() => assets.RegisterRoot("package://bad/", "   "));
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }

        [Fact]
        public void SharedChannelRoutingSupportsSubscriptionIdZeroDeduplicatesAndClearsOnlyUnsubscribingClient()
        {
            var zeroTransport = new RecordingSessionTransport();
            using (var session = new FoxgloveSession("zero-id", zeroTransport))
            {
                session.RegisterChannel(new AdvertiseChannel { Id = 77, Topic = "/route/zero", Encoding = "json", SchemaName = "", Schema = "" });
                var subscribeZero = JsonConvert.SerializeObject(new SubscribeMessage
                {
                    Subscriptions = new List<Subscription> { new Subscription { Id = 0, ChannelId = 77 } }
                });
                zeroTransport.Text(11, subscribeZero);
                zeroTransport.Text(11, subscribeZero);

                session.Publish(77, OkPayload, 1);
                var frame = Assert.Single(zeroTransport.BinariesFor(11));
                Assert.True(BinaryEncoding.TryDecodeServerMessageData(frame, out var subId, out _, out _));
                Assert.Equal(0u, subId);

                zeroTransport.Text(11, JsonConvert.SerializeObject(new UnsubscribeMessage { SubscriptionIds = new List<uint> { 0 } }));
                zeroTransport.ClearBinaries(11);
                session.Publish(77, OkPayload, 2);
                Assert.Empty(zeroTransport.BinariesFor(11));
            }

            var queueTransport = new RecordingSessionTransport();
            using (var session = new FoxgloveSession("queue-clear", queueTransport))
            {
                session.RegisterChannel(new AdvertiseChannel { Id = 80, Topic = "/route/a", Encoding = "json", SchemaName = "", Schema = "" });
                session.RegisterChannel(new AdvertiseChannel { Id = 81, Topic = "/route/b", Encoding = "json", SchemaName = "", Schema = "" });

                queueTransport.Text(44, JsonConvert.SerializeObject(new SubscribeMessage
                {
                    Subscriptions = new List<Subscription>
                    {
                        new Subscription { Id = 0, ChannelId = 80 },
                        new Subscription { Id = 2, ChannelId = 81 }
                    }
                }));
                queueTransport.Text(55, JsonConvert.SerializeObject(new SubscribeMessage
                {
                    Subscriptions = new List<Subscription> { new Subscription { Id = 1, ChannelId = 80 } }
                }));

                session.PublishReplay(80, OkPayload, 4, "replay", "/route/a");
                session.PublishReplay(81, OkPayload, 5, "replay", "/route/b");
                queueTransport.Text(44, JsonConvert.SerializeObject(new UnsubscribeMessage { SubscriptionIds = new List<uint> { 0 } }));

                Assert.Equal(new[] { 44u }, queueTransport.ClearDataQueueClientIds);
                Assert.Equal(0, queueTransport.ClearDataQueuesCount);
                Assert.Empty(queueTransport.BinariesFor(44));
                Assert.Single(queueTransport.BinariesFor(55));

                session.PublishReplay(81, OkPayload, 6, "replay", "/route/b");
                var later = Assert.Single(queueTransport.BinariesFor(44));
                Assert.True(BinaryEncoding.TryDecodeServerMessageData(later, out var remainingSubId, out _, out _));
                Assert.Equal(2u, remainingSubId);
            }
        }

        [Fact]
        public void PlaybackDrainRespondsWhenPlaybackDisablesAfterEnqueue()
        {
            const uint clientId = 1402;
            var transport = new RecordingSessionTransport();
            using var session = new FoxgloveSession("playback-disabled", transport);
            var runtime = new ToggleablePlaybackContext();
            runtime.EnablePlayback();
            session.SetRuntimeContext(runtime);

            transport.Connect(clientId);
            transport.ClearBinaries(clientId);
            transport.Binary(clientId, BuildPlaybackControlFrame("req-disabled", hasSeek: true));
            runtime.DisablePlayback();
            session.DrainPlaybackControls();

            Assert.Equal(0, runtime.AppliedPlaybackControls);
            var frame = Assert.Single(transport.BinariesFor(clientId));
            Assert.Equal(ServerOpcode.PlaybackState, frame[0]);
            var idLength = (int)BinaryEncoding.ReadU32LE(frame, 15);
            Assert.Equal("req-disabled", Encoding.UTF8.GetString(frame, 19, idLength));
            Assert.Equal(0, frame[14]);
        }

        [Theory]
        [InlineData(@"{""op"":""subscribe"",""id"":1}", "subscribe")]
        [InlineData(@"{""id"":1,""op"":""unsubscribe""}", "unsubscribe")]
        [InlineData(@"{""op"":""advertise"",""channels"":[{""id"":1,""topic"":""/t""}]}", "advertise")]
        [InlineData(@"{""id"":1,""channels"":[]}", null)]
        [InlineData(@"{}", null)]
        [InlineData(@"{""op"":null}", "")]
        [InlineData(@"{""op"":123}", "123")]
        [InlineData(@"{""op"":""\u4e2d\u6587""}", "\u4e2d\u6587")]
        [InlineData("  { \"op\" : \"subscribe\" , \"id\" : 1 }  ", "subscribe")]
        [InlineData(@"{""data"":{""op"":""nested""},""op"":""top""}", "top")]
        [InlineData(@"{""op"":""top"",""data"":{""op"":""nested""}}", "top")]
        [InlineData(@"{""op"":""subscribe"",""op"":""advertise""}", "advertise")]
        public void TryReadOpFieldMatchesJsonObjectParsingAcrossEdgeCases(string json, string expected)
        {
            var expectedFromJObject = JObject.Parse(json)["op"]?.ToString();
            var actual = FoxgloveSession.TryReadOpField(json);
            Assert.Equal(expectedFromJObject, actual);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void StatusAndRemoveStatusMessagesKeepOfficialWireShape()
        {
            var status = JObject.Parse(JsonConvert.SerializeObject(new StatusMessage
            {
                Level = FoxgloveStatusLevel.Error,
                Message = "WireTest",
                Id = "wire/status"
            }));
            Assert.Equal("status", (string)status["op"]);
            Assert.Equal(2, (int)status["level"]);
            Assert.Equal("wire/status", (string)status["id"]);

            var withoutId = JObject.Parse(JsonConvert.SerializeObject(new StatusMessage
            {
                Level = FoxgloveStatusLevel.Info,
                Message = "No id"
            }));
            Assert.Null(withoutId["id"]);

            var remove = JObject.Parse(JsonConvert.SerializeObject(new RemoveStatusMessage
            {
                StatusIds = new List<string> { "wire/status" }
            }));
            Assert.Equal("removeStatus", (string)remove["op"]);
            Assert.IsType<JArray>(remove["statusIds"]);
        }

        /// <summary>ClearSession removes client channels, stale graph entries, and pending service calls while retaining service definitions.</summary>
        [Fact]
        public void ClearSessionRemovesClientChannelsGraphAndPendingServiceCallsOnly()
        {
            var transport = new RecordingSessionTransport();
            var services = new FoxgloveServiceRegistry();
            var serviceId = services.Register(
                new ServiceDescriptor { Name = "/session/keep", Type = "session.Keep" },
                _ => JToken.Parse("{}"));
            services.Enqueue(serviceId, 99, 7, "json", Encoding.UTF8.GetBytes("{}"));

            using var session = new FoxgloveSession(
                "clear-session",
                transport,
                new FixedTestClock(123),
                new DefaultSchemaRegistry(),
                null,
                new FoxgloveParameterStore(),
                services);

            transport.Text(7, JsonConvert.SerializeObject(new Advertise
            {
                Channels = new List<AdvertiseChannel>
                {
                    new AdvertiseChannel { Id = 42, Topic = "/client/topic", Encoding = "json" }
                }
            }));
            session.ClearSession();

            var delivered = false;
            session.OnClientMessage += (_, _, _, _) => delivered = true;
            transport.Binary(7, BuildClientMessageFrame(42, "stale"));
            Assert.False(delivered);

            transport.Text(7, "{\"op\":\"subscribeConnectionGraph\"}");
            var graphJson = transport.TextsFor(7).LastOrDefault();
            Assert.NotNull(graphJson);
            Assert.DoesNotContain("/client/topic", graphJson, StringComparison.Ordinal);

            Assert.NotNull(services.GetById(serviceId));
            Assert.Empty(services.GetPendingCalls());
        }

        /// <summary>Dispose detaches OnClientMessage subscribers so post-dispose frames never invoke them.</summary>
        [Fact]
        public void DisposeDetachesClientMessageSubscribers()
        {
            var transport = new RecordingSessionTransport();
            var session = new FoxgloveSession("dispose-detach", transport, new FixedTestClock(0), new DefaultSchemaRegistry());
            var invoked = false;
            session.OnClientMessage += (_, _, _, _) => invoked = true;

            session.Dispose();

            var field = typeof(FoxgloveSession).GetField(
                "OnClientMessage",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(field);
            Assert.Null(field.GetValue(session));
            transport.Binary(1, BuildClientMessageFrame(1, "after-dispose"));
            Assert.False(invoked);
        }

        /// <summary>DrainServiceCalls fails registered services lacking handlers and sends service responses over reliable control priority.</summary>
        [Fact]
        public void ServiceDrainFailsRegisteredServiceWithoutHandlerAndUsesControlPriority()
        {
            var noHandlerTransport = new PrioritizedSessionTransport();
            var noHandlerServices = new FoxgloveServiceRegistry();
            var noHandlerId = noHandlerServices.Register(
                new ServiceDescriptor { Name = "/session/no_handler", Type = "session.NoHandler" });
            using (var session = new FoxgloveSession(
                "no-handler",
                noHandlerTransport,
                new FixedTestClock(10),
                new DefaultSchemaRegistry(),
                null,
                new FoxgloveParameterStore(),
                noHandlerServices))
            {
                noHandlerTransport.Binary(3, BuildServiceCallFrame(noHandlerId, 777, "{}"));
                Assert.Single(noHandlerServices.GetPendingCalls());

                session.DrainServiceCalls();

                var failure = noHandlerTransport.SentText
                    .Select(t => JObject.Parse(t.Text))
                    .FirstOrDefault(j => j["op"]?.ToString() == "serviceCallFailure");
                Assert.NotNull(failure);
                Assert.Contains("No handler", failure["message"]?.ToString(), StringComparison.OrdinalIgnoreCase);
                Assert.Empty(noHandlerServices.GetPendingCalls());
            }

            var priorityTransport = new PrioritizedSessionTransport();
            var priorityServices = new FoxgloveServiceRegistry();
            var handledId = priorityServices.Register(
                new ServiceDescriptor { Name = "/session/ok", Type = "session.Ok" },
                _ => JToken.Parse("{\"ok\":true}"));
            using (var session = new FoxgloveSession(
                "service-priority",
                priorityTransport,
                new FixedTestClock(10),
                new DefaultSchemaRegistry(),
                null,
                new FoxgloveParameterStore(),
                priorityServices))
            {
                priorityTransport.Binary(3, BuildServiceCallFrame(handledId, 123, "{}"));
                session.DrainServiceCalls();
                Assert.Single(priorityTransport.ControlBinary);
                Assert.Empty(priorityTransport.DataBinary);
            }
        }

        /// <summary>Parameter subscribe-all survives named updates and broadcasts reach client id 0.</summary>
        [Fact]
        public void ParameterSubscriptionSemanticsAndClientZeroBroadcastHold()
        {
            var subs = new ParameterSubscriptionRegistry();
            subs.Subscribe(10, null);
            subs.Subscribe(10, new[] { "/only" });
            Assert.True(subs.IsSubscribed(10, "/other"));

            subs.Unsubscribe(10, new[] { "/only" });
            Assert.True(subs.IsSubscribed(10, "/other"));

            subs.Unsubscribe(10, null);
            Assert.False(subs.IsSubscribed(10, "/other"));

            var transport = new PrioritizedSessionTransport();
            var parameters = new FoxgloveParameterStore();
            parameters.Register("/zero-client", JToken.FromObject(1), "number", true);
            using var session = new FoxgloveSession(
                "client-zero",
                transport,
                new FixedTestClock(1),
                new DefaultSchemaRegistry(),
                null,
                parameters,
                new FoxgloveServiceRegistry());

            transport.Text(0, JsonConvert.SerializeObject(new SubscribeParameterUpdates
            {
                ParameterNames = new List<string> { "/zero-client" }
            }));
            session.BroadcastParameterValues(new[] { "/zero-client" });

            Assert.Contains(
                transport.SentText,
                t => t.ClientId == 0 && t.Text.Contains("zero-client", StringComparison.Ordinal));
        }

        /// <summary>Live and replay publishes both route through the prioritized data binary queue.</summary>
        [Fact]
        public void LiveAndReplayPublishUsePrioritizedDataQueue()
        {
            var transport = new PrioritizedSessionTransport();
            using var session = new FoxgloveSession("priority", transport, new FixedTestClock(1), new DefaultSchemaRegistry());
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/session/priority", Encoding = "json" });
            transport.Connect(7);
            transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":11,\"channelId\":1}]}");

            session.Publish(1, new byte[] { 1 }, 2);
            Assert.Single(transport.DataBinary);
            Assert.Empty(transport.ControlBinary);

            session.PublishReplay(1, new byte[] { 2 }, 3);
            Assert.Equal(2, transport.DataBinary.Count);
            Assert.Empty(transport.ControlBinary);
        }

        /// <summary>Subscribe and unsubscribe catch connection-graph broadcast failures without aborting session dispatch.</summary>
        [Fact]
        public void SubscribeAndUnsubscribeCatchConnectionGraphBroadcastFailures()
        {
            var transport = new ThrowingGraphSendTransport();
            using var session = new FoxgloveSession("graph-throw", transport, new FixedTestClock(1), new DefaultSchemaRegistry());
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/session/topic", Encoding = "json" });

            transport.Text(7, "{\"op\":\"subscribeConnectionGraph\"}");
            transport.ThrowOnSendText = true;

            transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":11,\"channelId\":1}]}");
            Assert.True(transport.SendTextThrowCount > 0);
            var throwsAfterSubscribe = transport.SendTextThrowCount;

            transport.Text(7, "{\"op\":\"unsubscribe\",\"subscriptionIds\":[11]}");
            Assert.True(transport.SendTextThrowCount > throwsAfterSubscribe);
        }

        private static byte[] BuildServiceCallFrame(uint serviceId, uint callId, string json)
        {
            var enc = Encoding.UTF8.GetBytes("json");
            var payload = Encoding.UTF8.GetBytes(json);
            var frame = new byte[13 + enc.Length + payload.Length];
            frame[0] = ClientOpcode.ServiceCallRequest;
            BinaryEncoding.WriteU32LE(frame, 1, serviceId);
            BinaryEncoding.WriteU32LE(frame, 5, callId);
            BinaryEncoding.WriteU32LE(frame, 9, (uint)enc.Length);
            Buffer.BlockCopy(enc, 0, frame, 13, enc.Length);
            Buffer.BlockCopy(payload, 0, frame, 13 + enc.Length, payload.Length);
            return frame;
        }

        private sealed class FixedTestClock : IFoxgloveClock
        {
            public FixedTestClock(ulong nowNs) => NowNs = nowNs;
            public ulong NowNs { get; }
        }

        private sealed class PrioritizedSessionTransport : IFoxgloveTransport, IPrioritizedFoxgloveTransport
        {
            public readonly List<(uint ClientId, string Text)> SentText = new();
            public readonly List<(uint ClientId, byte[] Data)> ControlBinary = new();
            public readonly List<(uint ClientId, byte[] Data)> DataBinary = new();
            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) => SentText.Add((uint.MaxValue, json));
            public void BroadcastBinary(byte[] data) { }
            public void BroadcastDataBinary(byte[] data) { }
            public void SendText(uint clientId, string json) => SentText.Add((clientId, json));
            public void SendBinary(uint clientId, byte[] data) => ControlBinary.Add((clientId, data));
            public void SendDataBinary(uint clientId, byte[] data) => DataBinary.Add((clientId, data));
            public void Dispose() => Stop();
            public void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
            public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Binary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);
        }

        private sealed class ThrowingGraphSendTransport : IFoxgloveTransport
        {
            public bool ThrowOnSendText;
            public int SendTextThrowCount;
            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json)
            {
                if (!ThrowOnSendText)
                    return;

                SendTextThrowCount++;
                throw new InvalidOperationException("connection graph send failure");
            }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() => Stop();
            public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
        }

        private static byte[] BuildClientMessageFrame(uint channelId, string payload)
        {
            var bytes = Encoding.UTF8.GetBytes(payload);
            var frame = new byte[5 + bytes.Length];
            frame[0] = ClientOpcode.MessageData;
            BinaryEncoding.WriteU32LE(frame, 1, channelId);
            Buffer.BlockCopy(bytes, 0, frame, 5, bytes.Length);
            return frame;
        }

        private static byte[] BuildPlaybackControlFrame(string requestId, bool hasSeek)
        {
            var id = Encoding.UTF8.GetBytes(requestId);
            var frame = new byte[19 + id.Length];
            frame[0] = ClientOpcode.PlaybackControlRequest;
            frame[1] = 1;
            BinaryEncoding.WriteF32LE(frame, 2, 1f);
            frame[6] = hasSeek ? (byte)1 : (byte)0;
            BinaryEncoding.WriteU64LE(frame, 7, 1_000_000UL);
            BinaryEncoding.WriteU32LE(frame, 15, (uint)id.Length);
            Buffer.BlockCopy(id, 0, frame, 19, id.Length);
            return frame;
        }

        private static bool HasPublishedTopic(JObject graph, string topic)
            => graph["publishedTopics"] is JArray topics
               && topics.OfType<JObject>().Any(t => t["name"]?.ToString() == topic);

        private static JObject TryParseJson(string text)
        {
            try { return JObject.Parse(text); }
            catch { return null; }
        }

        private sealed class ToggleablePlaybackContext : IRuntimeContext
        {
            public bool PlaybackEnabled { get; private set; }
            public int AppliedPlaybackControls { get; private set; }
            public FoxgloveAssetRegistry Assets { get; } = new FoxgloveAssetRegistry();

            public void EnablePlayback() => PlaybackEnabled = true;
            public void DisablePlayback() => PlaybackEnabled = false;
            public ulong GetPlaybackStartNs() => 0;
            public ulong GetPlaybackEndNs() => 10_000_000;
            public void ApplyPlaybackCommand(byte cmd, float speed, bool hasSeek, ulong seekNs) { }
            public void ReplaySeek(ulong timeNs) { }
            public void ReplayPlay() { }
            public void ReplayPause() { }
            public void RequestReplaySubscriberBackfill() { }

            public PlaybackClock.PlaybackStateSnapshot GetPlaybackState(bool didSeek, string requestId)
                => new PlaybackClock.PlaybackStateSnapshot { Status = 1, CurrentTimeNs = 123_456_789UL, Speed = 1f, DidSeek = didSeek, RequestId = requestId };

            public PlaybackClock.PlaybackStateSnapshot ApplyPlaybackControl(byte cmd, float speed, bool hasSeek, ulong seekNs, string requestId)
            {
                AppliedPlaybackControls++;
                return GetPlaybackState(hasSeek, requestId);
            }
        }

        private sealed class RecordingSessionTransport : IFoxgloveTransport, IReplayResettableFoxgloveTransport, IClientDataQueueResettableFoxgloveTransport
        {
            private readonly HashSet<uint> _clients = new HashSet<uint>();
            private readonly Dictionary<uint, List<string>> _texts = new Dictionary<uint, List<string>>();
            private readonly Dictionary<uint, List<byte[]>> _binaries = new Dictionary<uint, List<byte[]>>();

            public bool IsRunning { get; private set; }
            public int ClearDataQueuesCount { get; private set; }
            public List<uint> ClearDataQueueClientIds { get; } = new List<uint>();
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Dispose() { }
            public void BroadcastText(string json) { foreach (var id in _clients) SendText(id, json); }
            public void BroadcastBinary(byte[] data) { foreach (var id in _clients) SendBinary(id, data); }

            public void SendText(uint clientId, string json)
            {
                if (!_texts.TryGetValue(clientId, out var list))
                    _texts[clientId] = list = new List<string>();
                list.Add(json);
            }

            public void SendBinary(uint clientId, byte[] data)
            {
                if (!_binaries.TryGetValue(clientId, out var list))
                    _binaries[clientId] = list = new List<byte[]>();
                list.Add(data);
            }

            public void ClearDataQueues() { ClearDataQueuesCount++; _binaries.Clear(); }
            public void ClearDataQueue(uint clientId) { ClearDataQueueClientIds.Add(clientId); _binaries.Remove(clientId); }
            public IReadOnlyList<string> TextsFor(uint clientId) => _texts.TryGetValue(clientId, out var list) ? list : Array.Empty<string>();
            public IReadOnlyList<byte[]> BinariesFor(uint clientId) => _binaries.TryGetValue(clientId, out var list) ? list : Array.Empty<byte[]>();
            public void ClearTexts(uint clientId) { if (_texts.TryGetValue(clientId, out var list)) list.Clear(); }
            public void ClearBinaries(uint clientId) { if (_binaries.TryGetValue(clientId, out var list)) list.Clear(); }
            public void Connect(uint clientId) { _clients.Add(clientId); OnClientConnected?.Invoke(clientId); }
            public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Binary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);
        }

        [Fact]
        public void FoxgloveRuntimeRegistriesMessageDataAndServerInfoContractsHold()
        {
            using var defaultRuntime = new FoxgloveRuntime();
            var transport = new ManagedWsBackend();
            var schemas = new DefaultSchemaRegistry();
            using var customRuntime = new FoxgloveRuntime(transport, new SystemClock(), schemas);
            Assert.NotNull(defaultRuntime);
            Assert.NotNull(customRuntime);

            schemas.Replace(new SchemaEntry { Name = "foxglove.FrameTransform", Encoding = "jsonschema", Content = "{}" });
            Assert.True(schemas.TryGetSchema("foxglove.FrameTransform", out _));

            var channels = new ChannelRegistry();
            channels.Register(new AdvertiseChannel { Id = 1, Topic = "/test/pose", Encoding = "json", SchemaName = "foxglove.PoseInFrame" });
            Assert.Equal(1, channels.Count);

            var subs = new SubscriptionRegistry();
            subs.AddSubscription(clientId: 1, subscriptionId: 100, channelId: 1);
            subs.AddSubscription(clientId: 2, subscriptionId: 200, channelId: 1);
            Assert.Equal(2, subs.GetSubscribersForChannel(1).Count());

            var payload = Encoding.UTF8.GetBytes("{\"test\":true}");
            var frame = BinaryEncoding.EncodeServerMessageData(100, 0x1122334455667788UL, payload);
            Assert.Equal(1 + 4 + 8 + payload.Length, frame.Length);
            Assert.Equal(ServerOpcode.MessageData, frame[0]);
            Assert.True(BinaryEncoding.TryDecodeServerMessageData(frame, out var subId, out var time, out var decoded));
            Assert.Equal(100u, subId);
            Assert.Equal(0x1122334455667788UL, time);
            Assert.Equal(payload.Length, decoded.Length);

            var clientPayload = Encoding.UTF8.GetBytes("client-data");
            var clientFrame = new byte[1 + 4 + clientPayload.Length];
            clientFrame[0] = ClientOpcode.MessageData;
            BinaryEncoding.WriteU32LE(clientFrame, 1, 42);
            Buffer.BlockCopy(clientPayload, 0, clientFrame, 5, clientPayload.Length);
            Assert.True(BinaryEncoding.TryDecodeClientMessageData(clientFrame, out var channelId, out var decodedClient));
            Assert.Equal(42u, channelId);
            Assert.Equal(clientPayload.Length, decodedClient.Length);

            var info = new ServerInfo
            {
                Name = "Test",
                Capabilities = new List<Capability> { Capability.Time, Capability.ClientPublish },
                SupportedEncodings = new List<string> { "json" }
            };
            var json = JsonConvert.SerializeObject(info);
            Assert.Contains("\"op\":\"serverInfo\"", json, StringComparison.Ordinal);
            Assert.Contains("\"time\"", json, StringComparison.Ordinal);
            Assert.Contains("\"clientPublish\"", json, StringComparison.Ordinal);
            Assert.Equal("Test", JsonConvert.DeserializeObject<ServerInfo>(json)?.Name);
            Assert.NotNull(typeof(IFoxgloveTransport).GetMethod("SendText"));
        }
    }
}
