// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core/Session
// Purpose: Client session recovery, asset responses, playback correlation, and status delivery.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// <summary>Verifies Foxglove client message handling through the transport contract.</summary>
    [Trait("Domain", "Session")]
    public sealed partial class FoxgloveSessionWireTests
    {
        private static readonly DefaultSchemaRegistry WireCoreSchemas = BuildWireCoreSchemaRegistry();

        /// <summary>Every client receives the same session identity and wire capabilities.</summary>
        [Fact]
        public void ServerInfoPreservesSessionIdentityAcrossClients()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("ContentTest", transport);
            transport.ConnectWireClient(1);
            transport.ConnectWireClient(2);

            Assert.Equal(2, transport.TextFrames.Count);
            foreach (var frame in transport.TextFrames)
            {
                var info = JObject.Parse(frame.Json);
                Assert.Equal("serverInfo", (string)info["op"]);
                Assert.Equal("ContentTest", (string)info["name"]);
                Assert.False(string.IsNullOrEmpty((string)info["sessionId"]));
                Assert.Equal(session.SessionId, (string)info["sessionId"]);
                Assert.True(Assert.IsType<JArray>(info["capabilities"]).Count >= 2);
                Assert.Contains("json", Assert.IsType<JArray>(info["supportedEncodings"]).Values<string>());
                Assert.Null(info["metadata"]);
            }

            using var other = new FoxgloveSession("ContentTest", new WireSessionTransport());
            Assert.NotEqual(session.SessionId, other.SessionId);
        }

        /// <summary>Late clients receive private snapshots only when channels exist.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void AdvertiseSnapshotsAreSentOnlyToTheConnectingClient(int channelCount)
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            for (var id = 1U; id <= channelCount; id++)
                session.RegisterChannel(new AdvertiseChannel { Id = id, Topic = $"/t{id}", Encoding = "json" });
            transport.ClearWireMessages();

            foreach (var clientId in new uint[] { 1, 2 })
            {
                transport.ConnectWireClient(clientId);
                var messages = transport.TextFrames.Select(frame => JObject.Parse(frame.Json)).ToArray();
                Assert.All(transport.TextFrames, frame => Assert.Equal(clientId, frame.ClientId));
                Assert.Equal(channelCount == 0 ? 1 : 2, messages.Length);
                Assert.Equal("serverInfo", (string)messages[0]["op"]);
                if (channelCount > 0)
                {
                    Assert.Equal("advertise", (string)messages[1]["op"]);
                    Assert.Equal(channelCount, Assert.IsType<JArray>(messages[1]["channels"]).Count);
                }
                Assert.Empty(transport.BroadcastTexts);
                transport.ClearWireMessages();
            }
        }

        /// <summary>The runtime advertises newly registered channels and announces their removal.</summary>
        [Fact]
        public void RuntimeChannelChangesReachTheWire()
        {
            var transport = new WireSessionTransport();
            using var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
            var channel = new AdvertiseChannel { Id = 1, Topic = "/t", Encoding = "json" };
            Assert.Throws<InvalidOperationException>(() => runtime.RegisterChannel(channel));
            Assert.Throws<InvalidOperationException>(() => runtime.Publish(1, new byte[] { 1 }));

            runtime.Start("wire");
            transport.ConnectWireClient(1);
            runtime.RegisterChannel(channel);
            Assert.Equal(1, runtime.Session.Channels.Count);
            var advertise = JObject.Parse(Assert.Single(transport.BroadcastTexts));
            Assert.Equal("advertise", (string)advertise["op"]);
            Assert.Equal(1U, (uint)Assert.Single(Assert.IsType<JArray>(advertise["channels"]))["id"]);

            transport.ClearWireMessages();
            runtime.UnregisterChannel(1);
            Assert.Equal(0, runtime.Session.Channels.Count);
            var unadvertise = JObject.Parse(Assert.Single(transport.BroadcastTexts));
            Assert.Equal("unadvertise", (string)unadvertise["op"]);
            Assert.Equal(1U, (uint)Assert.Single(Assert.IsType<JArray>(unadvertise["channelIds"])));
        }

        /// <summary>Channel and subscription messages serialize their documented fields.</summary>
        [Fact]
        public void ChannelAndSubscriptionMessagesKeepTheirWireShape()
        {
            var channel = new AdvertiseChannel { Id = 1, Topic = "/t", Encoding = "json" };
            Assert.Equal(string.Empty, channel.SchemaName);
            Assert.Equal(string.Empty, channel.Schema);
            channel.SchemaName = null;
            channel.Schema = null;
            Assert.Equal(string.Empty, channel.SchemaName);
            Assert.Equal(string.Empty, channel.Schema);

            var advertise = JObject.FromObject(new Advertise { Channels = new List<AdvertiseChannel> { channel } });
            Assert.Equal("advertise", (string)advertise["op"]);
            var descriptor = Assert.Single(Assert.IsType<JArray>(advertise["channels"]));
            Assert.Equal(string.Empty, (string)descriptor["schemaName"]);
            Assert.Equal(string.Empty, (string)descriptor["schema"]);
            Assert.Null(descriptor["schemaEncoding"]);
            Assert.DoesNotContain(advertise.Descendants(), token => token.Type == JTokenType.Null);

            var unadvertise = JObject.FromObject(new Unadvertise { ChannelIds = new List<uint> { 1, 2, 3 } });
            Assert.Equal("unadvertise", (string)unadvertise["op"]);
            Assert.Equal(new uint[] { 1, 2, 3 }, unadvertise["channelIds"].Values<uint>());

            var subscribe = JObject.FromObject(new SubscribeMessage
            {
                Subscriptions = new List<Subscription>
                {
                    new Subscription { Id = 100, ChannelId = 1 },
                    new Subscription { Id = 200, ChannelId = 2 }
                }
            });
            Assert.Equal("subscribe", (string)subscribe["op"]);
            var subscriptions = Assert.IsType<JArray>(subscribe["subscriptions"]);
            Assert.Equal(new uint[] { 100, 200 }, subscriptions.Select(item => (uint)item["id"]));
            Assert.Equal(new uint[] { 1, 2 }, subscriptions.Select(item => (uint)item["channelId"]));

            var unsubscribe = JObject.FromObject(new UnsubscribeMessage { SubscriptionIds = new List<uint> { 100, 200 } });
            Assert.Equal("unsubscribe", (string)unsubscribe["op"]);
            Assert.Equal(new uint[] { 100, 200 }, unsubscribe["subscriptionIds"].Values<uint>());
        }

        /// <summary>Publications reach only subscribers and carry each client's own subscription id.</summary>
        [Fact]
        public void PublishUsesEachClientsSubscriptionId()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/t", Encoding = "json" });
            transport.ConnectWireClient(1);
            transport.ConnectWireClient(2);
            transport.ConnectWireClient(3);
            transport.ReceiveWireText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":11,\"channelId\":1}]}");
            transport.ReceiveWireText(2, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":22,\"channelId\":1}]}");

            session.Publish(1, Encoding.UTF8.GetBytes("x"));

            Assert.Equal(2, transport.BinaryFrames.Count);
            Assert.Equal(11U, BinaryEncoding.ReadU32LE(Assert.Single(transport.BinaryFrames, frame => frame.ClientId == 1).Frame, 1));
            Assert.Equal(22U, BinaryEncoding.ReadU32LE(Assert.Single(transport.BinaryFrames, frame => frame.ClientId == 2).Frame, 1));
        }

        [Fact]
        public void RepeatingAnAcceptedSubscriptionRequestsReplayBackfillAgain()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            var context = new WirePlaybackContext();
            session.SetRuntimeContext(context);
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/replay", Encoding = "json" });
            transport.ConnectWireClient(1);
            const string subscribe = "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":11,\"channelId\":1}]}";
            transport.ReceiveWireText(1, subscribe);
            Assert.Equal(1, context.BackfillRequests);
            transport.ReceiveWireText(1, subscribe);
            Assert.Equal(2, context.BackfillRequests);
        }

        /// <summary>Unknown channels and removed subscriptions cannot cause phantom delivery.</summary>
        [Fact]
        public void UnknownAndUnsubscribedChannelsDeliverNoPublication()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            transport.ConnectWireClient(1);
            transport.ReceiveWireText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":999}]}");
            session.Publish(999, Encoding.UTF8.GetBytes("{}"));
            Assert.Empty(transport.BinaryFrames);

            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/t", Encoding = "json" });
            session.Publish(1, Encoding.UTF8.GetBytes("{}"));
            Assert.Empty(transport.BinaryFrames);

            transport.ReceiveWireText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":1}]}");
            transport.ReceiveWireText(1, "{\"op\":\"unsubscribe\",\"subscriptionIds\":[100]}");
            session.Publish(1, Encoding.UTF8.GetBytes("{}"));
            Assert.Empty(transport.BinaryFrames);
        }

        /// <summary>A rejected channel replacement preserves the existing delivery route.</summary>
        [Fact]
        public void ConflictingReregistrationKeepsTheOriginalSubscription()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/t", Encoding = "json" });
            transport.ConnectWireClient(1);
            transport.ReceiveWireText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":1}]}");
            Assert.Throws<InvalidOperationException>(() =>
                session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/t2", Encoding = "json" }));

            session.Publish(1, Encoding.UTF8.GetBytes("{}"));
            var response = Assert.Single(transport.BinaryFrames);
            Assert.Equal(1U, response.ClientId);
            Assert.Equal(100U, BinaryEncoding.ReadU32LE(response.Frame, 1));
        }

        /// <summary>The core camera schema is advertised with its encoding and title.</summary>
        [Fact]
        public void CompressedImageChannelUsesTheRegisteredCoreSchema()
        {
            const string schemaName = "foxglove.CompressedImage";
            Assert.True(WireCoreSchemas.TryGetSchema(schemaName, out var schema));
            Assert.Equal("jsonschema", schema.Encoding);
            Assert.Equal(schemaName, (string)JObject.Parse(schema.Content)["title"]);

            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport, schemaRegistry: WireCoreSchemas);
            session.RegisterSchemaChannel(30, "/unity/camera", schemaName);
            var advertise = JObject.Parse(Assert.Single(transport.BroadcastTexts));
            var channel = Assert.Single(Assert.IsType<JArray>(advertise["channels"]));
            Assert.Equal(schemaName, (string)channel["schemaName"]);
            Assert.Equal("jsonschema", (string)channel["schemaEncoding"]);
            Assert.Equal(schemaName, (string)JObject.Parse((string)channel["schema"])["title"]);
        }

        /// <summary>Compressed JPEG bytes, frame identity, and timestamps survive JSON serialization.</summary>
        [Fact]
        public void CompressedImagePayloadAndTimestampSurviveSerialization()
        {
            var bytes = new byte[] { 0x01, 0x02, 0x03, 0xFF };
            var message = new CompressedImageMessage
            {
                Timestamp = FoxgloveTimeUtil.ToFoxgloveTime(1777645831933000000UL),
                FrameId = "camera",
                Data = Convert.ToBase64String(bytes),
                Format = "jpeg"
            };
            var image = JObject.Parse(JsonConvert.SerializeObject(message));
            Assert.Equal(1777645831U, (uint)image["timestamp"]["sec"]);
            Assert.Equal(933000000U, (uint)image["timestamp"]["nsec"]);
            Assert.Equal("camera", (string)image["frame_id"]);
            Assert.Equal("jpeg", (string)image["format"]);
            Assert.Equal(bytes, Convert.FromBase64String((string)image["data"]));
        }

        /// <summary>A client can subscribe and receive after sending an unrecognized operation.</summary>
        [Fact]
        public void UnrecognizedOperationLeavesTheClientUsable()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            transport.ConnectWireClient(1);
            transport.ReceiveWireText(1, "{\"op\":\"unknownOp\",\"data\":{}}");

            VerifyWireClientReceivesPublication(session, transport);
        }

        /// <summary>A bad JSON message is diagnosed and subsequent client traffic still works.</summary>
        [Fact]
        public void MalformedJsonLeavesTheClientUsable()
        {
            var transport = new WireSessionTransport();
            var logger = new WireSessionLogger();
            using var session = new FoxgloveSession("wire", transport, logger: logger);
            transport.ConnectWireClient(1);
            transport.ReceiveWireText(1, "not json at all");

            Assert.Contains(logger.Warnings, warning =>
                warning.Contains("Malformed JSON from client 1", StringComparison.Ordinal)
                && warning.Contains("JsonReaderException", StringComparison.Ordinal));
            VerifyWireClientReceivesPublication(session, transport);

            foreach (var op in new[] { "subscribe", "unsubscribe" })
            {
                logger.Warnings.Clear();
                var field = op == "subscribe" ? "subscriptions" : "subscriptionIds";
                transport.ReceiveWireText(1, $"{{\"op\":\"{op}\",\"{field}\":{{}}}}");
                var warning = Assert.Single(logger.Warnings);
                Assert.StartsWith(op + " error: Newtonsoft.Json.JsonSerializationException", warning);
                Assert.Contains(nameof(FoxgloveSession) + ".Handle", warning, StringComparison.Ordinal);
                Assert.True(session.HasChannelDemand(77));
            }

            logger.Warnings.Clear();
            transport.ClearWireMessages();
            foreach (var request in new[] {
                "{\"op\":\"unsubscribe\",\"subscriptionIds\":null}",
                "{\"op\":\"unsubscribe\"}",
                "{\"op\":\"unsubscribe\",\"subscriptionIds\":[]}" })
            {
                transport.ReceiveWireText(1, request);
                Assert.True(session.HasChannelDemand(77));
            }
            var unsubscribe = typeof(FoxgloveSession).GetMethod("HandleUnsubscribe",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(unsubscribe);
            unsubscribe.Invoke(session, new object[] { 1U, "null" });
            Assert.Empty(logger.Warnings);
            session.Publish(77, new byte[] { 1 });
            Assert.Equal(991U, BinaryEncoding.ReadU32LE(Assert.Single(transport.BinaryFrames).Frame, 1));
            transport.ReceiveWireText(1, "{\"op\":\"unsubscribe\",\"subscriptionIds\":[991]}");
            Assert.False(session.HasChannelDemand(77));
        }

        /// <summary>An unsupported asset URI returns one correlated binary error to the requester.</summary>
        [Fact]
        public void FetchAssetFailurePreservesRequestIdAndErrorPayload()
        {
            const string unsupportedUri = "http://example.invalid/file";
            var transport = new WireSessionTransport();
            using var runtime = new FoxgloveRuntime();
            runtime.RegisterAssetRoot("asset://test/", Path.GetTempPath());
            using var session = new FoxgloveSession("wire", transport);
            session.SetRuntimeContext(runtime);
            transport.ConnectWireClient(1);
            transport.ConnectWireClient(2);
            transport.ReceiveWireText(1, $"{{\"op\":\"fetchAsset\",\"requestId\":1,\"uri\":\"{unsupportedUri}\"}}");

            var response = Assert.Single(transport.BinaryFrames);
            Assert.Equal(1U, response.ClientId);
            Assert.True(response.Frame.Length >= 10);
            Assert.Equal(ServerOpcode.FetchAssetResponse, response.Frame[0]);
            Assert.Equal(1U, BinaryEncoding.ReadU32LE(response.Frame, 1));
            Assert.Equal(1, response.Frame[5]);
            Assert.Equal((uint)(response.Frame.Length - 10), BinaryEncoding.ReadU32LE(response.Frame, 6));
            var message = Encoding.UTF8.GetString(response.Frame, 10, response.Frame.Length - 10);
            Assert.StartsWith("No asset root", message, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith(unsupportedUri, message, StringComparison.Ordinal);
        }

        /// <summary>A fresh service call stays pending and its timeout returns a correlated failure.</summary>
        [Fact]
        public void ServiceTimeoutReportsOnlyExpiredCalls()
        {
            var timestamp = Stopwatch.Frequency;
            var services = new FoxgloveServiceRegistry(() => timestamp);
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport, serviceRegistry: services);
            session.RegisterService(new ServiceDescriptor
            {
                Name = "/test",
                Type = "/test",
                Request = new ServiceSchemaDescriptor { SchemaName = "/req" },
                Response = new ServiceSchemaDescriptor { SchemaName = "/resp" }
            });
            transport.ConnectWireClient(1);
            transport.ClearWireMessages();

            var request = new byte[19];
            request[0] = ClientOpcode.ServiceCallRequest;
            BinaryEncoding.WriteU32LE(request, 1, 1);
            BinaryEncoding.WriteU32LE(request, 5, 10);
            BinaryEncoding.WriteU32LE(request, 9, 4);
            Encoding.UTF8.GetBytes("json{}", request.AsSpan(13));
            transport.ReceiveWireBinary(1, request);

            var timeout = TimeSpan.FromSeconds(1);
            timestamp += Stopwatch.Frequency / 2;
            services.SweepTimeouts(timeout);
            Assert.Empty(services.DrainCompleted());
            Assert.Empty(transport.TextFrames);

            timestamp += Stopwatch.Frequency;
            services.SweepTimeouts(timeout);
            session.DrainServiceCalls();
            var failure = JObject.Parse(Assert.Single(transport.TextFrames).Json);
            Assert.Equal("serviceCallFailure", (string)failure["op"]);
            Assert.Equal(10U, (uint)failure["callId"]);
            Assert.Contains("timed out", (string)failure["message"], StringComparison.Ordinal);
        }

        /// <summary>Playback replies preserve request order and stay with the originating client.</summary>
        [Theory]
        [InlineData(1, 0)]
        [InlineData(1, 1)]
        [InlineData(5, 0)]
        [InlineData(3, 3)]
        [InlineData(FoxgloveSession.MaxPendingPlaybackControls / 2 + 1, FoxgloveSession.MaxPendingPlaybackControls / 2 + 1)]
        public void PlaybackRepliesKeepRequestIdsPerClient(int desktopCount, int webCount)
        {
            const uint desktopClientId = 7;
            const uint webClientId = 8;
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            session.SetRuntimeContext(new WirePlaybackContext());
            transport.ConnectWireClient(desktopClientId);
            transport.ConnectWireClient(webClientId);
            transport.ClearWireMessages();

            var desktopIds = Enumerable.Range(0, desktopCount).Select(index => $"desktop-{index}").ToArray();
            var webIds = Enumerable.Range(0, webCount).Select(index => $"web-{index}").ToArray();
            for (var index = 0; index < Math.Max(desktopIds.Length, webIds.Length); index++)
            {
                if (index < desktopIds.Length)
                    transport.ReceiveWireBinary(desktopClientId, EncodeWirePlaybackRequest(desktopIds[index]));
                if (index < webIds.Length)
                    transport.ReceiveWireBinary(webClientId, EncodeWirePlaybackRequest(webIds[index]));
            }
            if (desktopCount + webCount > FoxgloveSession.MaxPendingPlaybackControls)
            {
                Assert.Collection(transport.BinaryFrames,
                    first => Assert.Equal((desktopClientId, desktopIds[0]), (first.ClientId, DecodeWirePlaybackReply(first.Frame))),
                    second => Assert.Equal((webClientId, webIds[0]), (second.ClientId, DecodeWirePlaybackReply(second.Frame))));
                Assert.All(transport.BinaryFrames, reply => Assert.Equal(0, reply.Frame[14]));
            }
            session.DrainPlaybackControls();

            Assert.Equal(desktopIds, transport.BinaryFrames.Where(frame => frame.ClientId == desktopClientId)
                .Select(frame => DecodeWirePlaybackReply(frame.Frame)));
            Assert.Equal(webIds, transport.BinaryFrames.Where(frame => frame.ClientId == webClientId)
                .Select(frame => DecodeWirePlaybackReply(frame.Frame)));
            Assert.Empty(transport.BroadcastBinaries);
        }

        /// <summary>Only connected clients receive status broadcasts after a disconnect.</summary>
        [Fact]
        public void StatusBroadcastExcludesTheDisconnectedClient()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            transport.ConnectWireClient(7);
            transport.ConnectWireClient(8);
            transport.ClearWireMessages();

            session.PublishStatus(FoxgloveStatusLevel.Warning, "Slow client", "transport/slow-client");

            var status = JObject.Parse(Assert.Single(transport.BroadcastTexts));
            Assert.Equal("status", (string)status["op"]);
            Assert.Equal(1, (int)status["level"]);
            Assert.Equal("Slow client", (string)status["message"]);
            Assert.Equal("transport/slow-client", (string)status["id"]);
            Assert.Single(transport.TextFrames, frame => frame.ClientId == 7);
            Assert.Single(transport.TextFrames, frame => frame.ClientId == 8);

            transport.ClearWireMessages();
            session.PublishStatus(FoxgloveStatusLevel.Info, null);
            var withoutId = JObject.Parse(Assert.Single(transport.BroadcastTexts));
            Assert.Equal(0, (int)withoutId["level"]);
            Assert.Equal(string.Empty, (string)withoutId["message"]);
            Assert.Null(withoutId["id"]);

            transport.ClearWireMessages();
            transport.DisconnectWireClient(8);
            session.PublishStatus(FoxgloveStatusLevel.Info, "after disconnect", "wire/disconnect");
            var afterDisconnect = Assert.Single(transport.TextFrames);
            Assert.Equal(7U, afterDisconnect.ClientId);
            Assert.Equal("after disconnect", (string)JObject.Parse(afterDisconnect.Json)["message"]);
        }

        private static void VerifyWireClientReceivesPublication(FoxgloveSession session, WireSessionTransport transport)
        {
            session.RegisterChannel(new AdvertiseChannel { Id = 77, Topic = "/stability", Encoding = "json" });
            transport.ReceiveWireText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":991,\"channelId\":77}]}");
            Assert.True(session.HasChannelDemand(77));
            session.Publish(77, Encoding.UTF8.GetBytes("{\"ok\":true}"));

            var delivery = Assert.Single(transport.BinaryFrames);
            Assert.Equal(1U, delivery.ClientId);
            Assert.Equal(ServerOpcode.MessageData, delivery.Frame[0]);
            Assert.Equal(991U, BinaryEncoding.ReadU32LE(delivery.Frame, 1));
            Assert.Equal("{\"ok\":true}", Encoding.UTF8.GetString(delivery.Frame, 13, delivery.Frame.Length - 13));
        }

        private static DefaultSchemaRegistry BuildWireCoreSchemaRegistry()
        {
            var registry = new DefaultSchemaRegistry();
            FoxgloveSchemaDefinitions.RegisterCoreSchemas(registry);
            return registry;
        }

        private static byte[] EncodeWirePlaybackRequest(string requestId)
        {
            var id = Encoding.UTF8.GetBytes(requestId);
            var bytes = new byte[19 + id.Length];
            bytes[0] = ClientOpcode.PlaybackControlRequest;
            bytes[1] = 1;
            BinaryEncoding.WriteF32LE(bytes, 2, 1f);
            bytes[6] = 1;
            BinaryEncoding.WriteU64LE(bytes, 7, 1_000_000UL);
            BinaryEncoding.WriteU32LE(bytes, 15, (uint)id.Length);
            Buffer.BlockCopy(id, 0, bytes, 19, id.Length);
            return bytes;
        }

        private static string DecodeWirePlaybackReply(byte[] bytes)
        {
            Assert.True(bytes.Length >= 19);
            Assert.Equal(ServerOpcode.PlaybackState, bytes[0]);
            Assert.Equal((uint)(bytes.Length - 19), BinaryEncoding.ReadU32LE(bytes, 15));
            return Encoding.UTF8.GetString(bytes, 19, bytes.Length - 19);
        }

        private sealed class WireSessionLogger : IFoxgloveLogger
        {
            public List<string> Warnings { get; } = new();

            void IFoxgloveLogger.LogWarning(string message) => Warnings.Add(message);
            void IFoxgloveLogger.LogError(string message) { }
        }

        internal static IFoxgloveTransport CaptureSessionBroadcasts(out List<byte[]> frames)
        {
            var transport = new WireSessionTransport();
            frames = transport.BroadcastBinaries;
            return transport;
        }

        internal static IFoxgloveLogger CaptureSessionWarnings(out List<string> warnings)
        {
            var logger = new WireSessionLogger();
            warnings = logger.Warnings;
            return logger;
        }

        internal sealed class WireSessionTransport : IFoxgloveTransport
        {
            private readonly HashSet<uint> _clients = new();
            public List<(uint ClientId, string Json)> TextFrames { get; } = new();
            public List<(uint ClientId, byte[] Frame)> BinaryFrames { get; } = new();
            public List<string> BroadcastTexts { get; } = new();
            public List<byte[]> BroadcastBinaries { get; } = new();
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            bool IFoxgloveTransport.IsRunning => true;
            void IFoxgloveTransport.Start(string host, int port) { }
            void IFoxgloveTransport.Stop() { }
            void IDisposable.Dispose() { }

            void IFoxgloveTransport.SendText(uint clientId, string json) => TextFrames.Add((clientId, json));
            void IFoxgloveTransport.SendBinary(uint clientId, byte[] data) => BinaryFrames.Add((clientId, data));

            void IFoxgloveTransport.BroadcastText(string json)
            {
                BroadcastTexts.Add(json);
                foreach (var client in _clients)
                    TextFrames.Add((client, json));
            }

            void IFoxgloveTransport.BroadcastBinary(byte[] data)
            {
                BroadcastBinaries.Add(data);
                foreach (var client in _clients)
                    BinaryFrames.Add((client, data));
            }

            public void ConnectWireClient(uint clientId)
            {
                _clients.Add(clientId);
                OnClientConnected?.Invoke(clientId);
            }

            public void DisconnectWireClient(uint clientId)
            {
                _clients.Remove(clientId);
                OnClientDisconnected?.Invoke(clientId);
            }

            public void ReceiveWireText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void ReceiveWireBinary(uint clientId, byte[] frame) => OnBinaryReceived?.Invoke(clientId, frame);

            public void ClearWireMessages()
            {
                TextFrames.Clear();
                BinaryFrames.Clear();
                BroadcastTexts.Clear();
                BroadcastBinaries.Clear();
            }
        }

        private sealed class WirePlaybackContext : IRuntimeContext
        {
            bool IRuntimeContext.PlaybackEnabled => true;
            ulong IRuntimeContext.GetPlaybackStartNs() => 0;
            ulong IRuntimeContext.GetPlaybackEndNs() => 10_000_000UL;
            FoxgloveAssetRegistry IRuntimeContext.Assets { get; } = new();
            void IRuntimeContext.ApplyPlaybackCommand(byte cmd, float speed, bool hasSeek, ulong seekNs) { }
            void IRuntimeContext.ReplaySeek(ulong timeNs) { }
            void IRuntimeContext.ReplayPlay() { }
            void IRuntimeContext.ReplayPause() { }
            internal int BackfillRequests { get; private set; }
            void IRuntimeContext.RequestReplaySubscriberBackfill() => BackfillRequests++;

            PlaybackClock.PlaybackStateSnapshot IRuntimeContext.GetPlaybackState(bool didSeek, string requestId)
                => WirePlaybackState(didSeek, requestId);

            PlaybackClock.PlaybackStateSnapshot IRuntimeContext.ApplyPlaybackControl(
                byte cmd, float speed, bool hasSeek, ulong seekNs, string requestId)
                => WirePlaybackState(hasSeek, requestId);

            private static PlaybackClock.PlaybackStateSnapshot WirePlaybackState(bool didSeek, string requestId) => new()
            {
                Status = 1,
                CurrentTimeNs = 1_000_000UL,
                Speed = 1f,
                DidSeek = didSeek,
                RequestId = requestId
            };
        }
    }
}
