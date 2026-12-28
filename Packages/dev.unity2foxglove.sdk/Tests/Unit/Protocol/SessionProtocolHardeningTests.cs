// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Session protocol hardening for pending-call bounds, fetchAsset errors,
//          connection-graph cleanup broadcasts, malformed client advertise, and channel demand.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    /// <summary>Covers session pending-call limits, asset error replies, graph cleanup broadcasts, and demand tracking.</summary>
    [Trait("Domain", "Protocol")]
    public sealed class SessionProtocolHardeningTests
    {
        [Fact]
        public void ServicePendingCallsAreBoundedPerClient()
        {
            var transport = new RecordingTransport();
            var services = new FoxgloveServiceRegistry();
            var serviceId = services.Register(new ServiceDescriptor { Name = "/bounded/service", Type = "bounded" });
            using var session = new FoxgloveSession(
                "bounded-services",
                transport,
                new FixedClock(1),
                new DefaultSchemaRegistry(),
                null,
                new FoxgloveParameterStore(),
                services);

            transport.Connect(1);
            for (uint i = 1; i <= FoxgloveServiceRegistry.MaxPendingCallsPerClient + 1; i++)
                transport.Binary(1, BuildServiceCallFrame(serviceId, i, "{}"));

            var failures = transport.TextsFor(1)
                .Select(TryParseJson)
                .Where(j => j?["op"]?.ToString() == "serviceCallFailure")
                .ToList();

            Assert.Single(failures);
            Assert.Contains("pending", failures[0]["message"].ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(FoxgloveServiceRegistry.MaxPendingCallsPerClient, services.GetPendingCalls().Count);
        }

        [Fact]
        public void FetchAssetMissingUriReturnsCorrelatedErrorWithoutThrowing()
        {
            var root = Path.Combine(Path.GetTempPath(), "terun-fetch-asset-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var transport = new RecordingTransport();
                using var session = new FoxgloveSession("asset-error", transport);
                var runtime = new StubRuntimeContext();
                runtime.Assets.RegisterRoot("asset://test/", root);
                session.SetRuntimeContext(runtime);

                transport.Connect(1);
                transport.Text(1, "{\"op\":\"fetchAsset\",\"requestId\":7}");

                var frame = transport.BinariesFor(1).LastOrDefault();
                Assert.NotNull(frame);
                Assert.True(frame.Length >= 10);
                Assert.Equal(ServerOpcode.FetchAssetResponse, frame[0]);
                Assert.Equal(7u, BinaryEncoding.ReadU32LE(frame, 1));
                Assert.Equal(1, frame[5]);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void UnregisterDisconnectAndServiceRegistrationBroadcastGraphUpdates()
        {
            var transport = new RecordingTransport();
            using var session = new FoxgloveSession("graph-cleanup", transport);

            transport.Connect(99);
            transport.Text(99, "{\"op\":\"subscribeConnectionGraph\"}");
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/graph/topic", Encoding = "json" });

            transport.Connect(1);
            transport.Text(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":10,\"channelId\":1}]}");
            transport.Text(1, "{\"op\":\"advertise\",\"channels\":[{\"id\":9,\"topic\":\"/graph/client\",\"encoding\":\"json\"}]}");
            transport.ClearTexts(99);

            session.UnregisterChannel(1);
            var afterUnregister = LastGraphUpdate(transport, 99);
            Assert.NotNull(afterUnregister);
            Assert.False(HasTopicEdge(afterUnregister, "subscribedTopics", "/graph/topic"));

            session.RegisterChannel(new AdvertiseChannel { Id = 2, Topic = "/graph/live", Encoding = "json" });
            transport.Text(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":77,\"channelId\":2}]}");
            transport.ClearTexts(99);

            transport.Disconnect(1);
            var afterDisconnect = LastGraphUpdate(transport, 99);
            Assert.NotNull(afterDisconnect);
            Assert.False(HasTopicEdge(afterDisconnect, "subscribedTopics", "/graph/live"));
            Assert.False(HasTopicEdge(afterDisconnect, "publishedTopics", "/graph/client"));

            var runtimeTransport = new RecordingTransport();
            using var runtime = new FoxgloveRuntime(runtimeTransport, new FixedClock(1), new DefaultSchemaRegistry());
            runtime.Start("graph-service", "127.0.0.1", 0);
            runtimeTransport.Connect(99);
            runtimeTransport.Text(99, "{\"op\":\"subscribeConnectionGraph\"}");
            runtimeTransport.ClearTexts(99);

            runtime.RegisterService(new ServiceDescriptor { Name = "/graph/dynamic", Type = "graph.Dynamic" });
            var afterService = LastGraphUpdate(runtimeTransport, 99);
            Assert.NotNull(afterService);
            Assert.True(HasTopicEdge(afterService, "advertisedServices", "/graph/dynamic"));
        }

        [Fact]
        public void MalformedClientAdvertiseDoesNotRegisterChannel()
        {
            var transport = new RecordingTransport();
            using var session = new FoxgloveSession("malformed-advertise", transport);
            transport.Connect(1);

            transport.Text(1, "{\"op\":\"advertise\",\"channels\":[{\"id\":5,\"encoding\":\"json\"}]}");

            var received = false;
            session.OnClientMessage += (_, _, _, _) => received = true;
            var payload = Encoding.UTF8.GetBytes("bad");
            var frame = new byte[5 + payload.Length];
            frame[0] = ClientOpcode.MessageData;
            BinaryEncoding.WriteU32LE(frame, 1, 5);
            Buffer.BlockCopy(payload, 0, frame, 5, payload.Length);
            transport.Binary(1, frame);

            Assert.False(received);
        }

        [Fact]
        public void SessionChannelDemandTracksSubscribersAndRecorderLifecycle()
        {
            var transport = new RecordingTransport();
            using var session = new FoxgloveSession("demand-tracking", transport, schemaRegistry: new DefaultSchemaRegistry());

            Assert.False(session.HasChannelDemand(77));

            session.RegisterChannel(new AdvertiseChannel
            {
                Id = 73,
                Topic = "/demand",
                Encoding = "json",
                SchemaName = string.Empty,
                Schema = string.Empty
            });
            Assert.False(session.HasChannelDemand(73));

            transport.Text(1, JsonConvert.SerializeObject(new SubscribeMessage
            {
                Subscriptions = new List<Subscription> { new Subscription { Id = 9, ChannelId = 73 } }
            }));
            Assert.True(session.HasChannelDemand(73));

            transport.Text(1, JsonConvert.SerializeObject(new UnsubscribeMessage
            {
                SubscriptionIds = new List<uint> { 9 }
            }));
            Assert.False(session.HasChannelDemand(73));

            using var mcap = new MemoryStream();
            using var recorder = new McapRecorder(mcap);
            session.SetRecorder(recorder);
            Assert.True(session.HasChannelDemand(73));

            session.SetRecorder(null);
            Assert.False(session.HasChannelDemand(73));
        }

        private static byte[] BuildServiceCallFrame(uint serviceId, uint callId, string jsonPayload)
        {
            var encoding = Encoding.UTF8.GetBytes("json");
            var payload = Encoding.UTF8.GetBytes(jsonPayload);
            var frame = new byte[13 + encoding.Length + payload.Length];
            frame[0] = ClientOpcode.ServiceCallRequest;
            BinaryEncoding.WriteU32LE(frame, 1, serviceId);
            BinaryEncoding.WriteU32LE(frame, 5, callId);
            BinaryEncoding.WriteU32LE(frame, 9, (uint)encoding.Length);
            Buffer.BlockCopy(encoding, 0, frame, 13, encoding.Length);
            Buffer.BlockCopy(payload, 0, frame, 13 + encoding.Length, payload.Length);
            return frame;
        }

        private static JObject LastGraphUpdate(RecordingTransport transport, uint clientId)
            => transport.TextsFor(clientId)
                .Select(TryParseJson)
                .LastOrDefault(j => j?["op"]?.ToString() == "connectionGraphUpdate");

        private static bool HasTopicEdge(JObject graph, string arrayField, string name)
            => graph[arrayField] is JArray items
               && items.OfType<JObject>().Any(item => item["name"]?.ToString() == name);

        private static JObject TryParseJson(string text)
        {
            try { return JObject.Parse(text); }
            catch { return null; }
        }

        private sealed class FixedClock : IFoxgloveClock
        {
            public FixedClock(ulong nowNs) => NowNs = nowNs;
            public ulong NowNs { get; }
        }

        private sealed class StubRuntimeContext : IRuntimeContext
        {
            public bool PlaybackEnabled => false;
            public FoxgloveAssetRegistry Assets { get; } = new FoxgloveAssetRegistry();
            public ulong GetPlaybackStartNs() => 0;
            public ulong GetPlaybackEndNs() => 0;
            public void ApplyPlaybackCommand(byte cmd, float speed, bool hasSeek, ulong seekNs) { }
            public PlaybackClock.PlaybackStateSnapshot GetPlaybackState(bool didSeek, string requestId) => default;
            public PlaybackClock.PlaybackStateSnapshot ApplyPlaybackControl(byte cmd, float speed, bool hasSeek, ulong seekNs, string requestId) => default;
            public void ReplaySeek(ulong timeNs) { }
            public void ReplayPlay() { }
            public void ReplayPause() { }
            public void RequestReplaySubscriberBackfill() { }
        }

        private sealed class RecordingTransport : IFoxgloveTransport
        {
            private readonly HashSet<uint> _clients = new HashSet<uint>();
            private readonly Dictionary<uint, List<string>> _texts = new Dictionary<uint, List<string>>();
            private readonly Dictionary<uint, List<byte[]>> _binaries = new Dictionary<uint, List<byte[]>>();

            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Dispose() { }

            public void BroadcastText(string json)
            {
                foreach (var clientId in _clients)
                    SendText(clientId, json);
            }

            public void BroadcastBinary(byte[] data)
            {
                foreach (var clientId in _clients)
                    SendBinary(clientId, data);
            }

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

            public IReadOnlyList<string> TextsFor(uint clientId)
                => _texts.TryGetValue(clientId, out var list) ? list : Array.Empty<string>();

            public IReadOnlyList<byte[]> BinariesFor(uint clientId)
                => _binaries.TryGetValue(clientId, out var list) ? list : Array.Empty<byte[]>();

            public void ClearTexts(uint clientId)
            {
                if (_texts.TryGetValue(clientId, out var list))
                    list.Clear();
            }

            public void Connect(uint clientId)
            {
                _clients.Add(clientId);
                OnClientConnected?.Invoke(clientId);
            }

            public void Disconnect(uint clientId)
            {
                _clients.Remove(clientId);
                OnClientDisconnected?.Invoke(clientId);
            }

            public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Binary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);
        }
    }
}
