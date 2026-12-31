using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class SessionRegistryBehaviorTests
    {
        [Fact]
        public void ChannelRegistryRejectsConflictingActiveDescriptor()
        {
            var registry = new ChannelRegistry();
            registry.Register(new AdvertiseChannel { Id = 7, Topic = "/a", Encoding = "json" });
            Assert.Throws<InvalidOperationException>(() => registry.Register(
                new AdvertiseChannel { Id = 7, Topic = "/b", Encoding = "json" }));
            Assert.Equal("/a", registry.Get(7).Topic);
        }

        [Fact]
        public void SubscriptionRegistryRejectsActiveIdRebindAndDuplicateChannel()
        {
            var registry = new SubscriptionRegistry();
            Assert.True(registry.TryAddSubscription(1, 10, 20, out _));
            Assert.False(registry.TryAddSubscription(1, 10, 21, out var rebindError));
            Assert.Contains("active subscription", rebindError, StringComparison.OrdinalIgnoreCase);
            Assert.False(registry.TryAddSubscription(1, 11, 20, out var duplicateError));
            Assert.Contains("already subscribed", duplicateError, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SubscriptionsHaveBoundedBudgets()
        {
            const uint perClient = SubscriptionRegistry.MaxSubscriptionsPerClient;
            const uint clients = SubscriptionRegistry.MaxTotalSubscriptions / SubscriptionRegistry.MaxSubscriptionsPerClient;
            var registry = new SubscriptionRegistry();
            for (uint client = 1; client <= clients; client++)
                for (uint id = 0; id < perClient; id++)
                    Assert.True(registry.TryAddSubscription(client, id, id, out _));

            Assert.False(registry.TryAddSubscription(1, perClient, perClient, out var clientError));
            Assert.Contains("client 1", clientError, StringComparison.Ordinal);
            Assert.False(registry.TryAddSubscription(clients + 1, 0, 0, out var totalError));
            Assert.Contains("total", totalError, StringComparison.Ordinal);
            Assert.False(registry.TryAddSubscriptions(
                clients + 1, new[] { (0u, 0u), (1u, 1u) }, out var changes, out var batchError));
            Assert.Equal(totalError, batchError);
            Assert.Empty(changes);
            Assert.Equal((int)clients, registry.ClientCount);

            registry.RemoveClient(1);
            Assert.True(registry.TryAddSubscription(clients + 1, 0, 0, out _));
        }

        [Fact]
        public void ParameterSubscriptionsHaveBoundedBudgets()
        {
            var registry = new ParameterSubscriptionRegistry();
            var names = Enumerable.Range(0, 1024).Select(i => "p" + i).ToArray();
            for (uint client = 1; client <= 8; client++)
                Assert.True(registry.TrySubscribe(client, names, out _));
            Assert.False(registry.TrySubscribe(1, new[] { "overflow" }, out _));
            Assert.False(registry.IsSubscribed(1, "overflow"));
            Assert.False(registry.TrySubscribe(9, new[] { "p0" }, out _));
            Assert.False(registry.TrySubscribe(9, null, out _));
            registry.RemoveClient(8);
            Assert.True(registry.TrySubscribe(9, names, out _));
            Assert.True(registry.IsSubscribed(9, "p1023"));
        }

        [Fact]
        public void LateRuntimeMirrorAloneDrivesDemandAndReceivesLiveFrames()
        {
            using var runtime = new FoxgloveRuntime(new ProbeTransport(), new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("late-mirror");
            var session = runtime.Session;
            session.RegisterChannel(new AdvertiseChannel { Id = 7, Topic = "/mirror", Encoding = "json" });
            var sink = new ProbeSink();
            Assert.False(runtime.HasChannelDemand(7));
            runtime.SetMirrorSink(sink);
            Assert.Contains(7U, sink.Registered);
            Assert.True(runtime.HasChannelDemand(7));
            var payload = new byte[] { 1, 2 };
            session.Publish(7, payload, 123);
            Assert.Equal(1, sink.PublishCount);
            Assert.Equal(7U, sink.LastChannel);
            Assert.Equal(123UL, sink.LastTime);
            Assert.Equal(payload, sink.LastPayload);

            runtime.SetMirrorSink(null);
            Assert.DoesNotContain(7U, sink.Registered);
            Assert.False(runtime.HasChannelDemand(7));
            session.Publish(7, payload, 124);
            Assert.Equal(1, sink.PublishCount);
        }

        [Fact]
        public void SessionSinksAreOutsideLifecycleLock()
        {
            using var transport = new ProbeTransport();
            using var session = new FoxgloveSession("review", transport);
            session.RegisterChannel(new AdvertiseChannel { Id = 7, Topic = "/a", Encoding = "json" });
            transport.Connect(1);
            transport.Text(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":10,\"channelId\":7}]}");
            var gate = GetField(session, "_channelLifecycleLock");
            var sink = new ProbeSink();
            session.SetMirrorSink(sink);
            bool mirrorUnlocked = false, transportUnlocked = false;
            sink.OnPublish = () => mirrorUnlocked = LockAvailableOnAnotherThread(gate);
            transport.Binary = (_, _) => transportUnlocked = LockAvailableOnAnotherThread(gate);
            session.Publish(7, new byte[] { 1 }, 100);
            Assert.True(mirrorUnlocked);
            Assert.True(transportUnlocked);
            Assert.Equal(1, sink.PublishCount);
            Assert.Equal(1, transport.BinaryCount);
        }

        [Fact]
        public void ReplayBackfillRequestDoesNotHoldChannelLifecycleLock()
        {
            using var transport = new ProbeTransport();
            using var session = new FoxgloveSession("replay-lock-order", transport);
            session.RegisterChannel(new AdvertiseChannel { Id = 7, Topic = "/replay-lock-order", Encoding = "json" });
            var runtime = new BlockingBackfillContext();
            session.SetRuntimeContext(runtime);
            transport.Connect(1);

            var subscribe = Task.Run(() => transport.Text(
                1,
                "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":10,\"channelId\":7}]}"));
            Assert.True(runtime.Entered.Wait(TimeSpan.FromSeconds(5)));

            var publish = Task.Run(() => session.Publish(7, new byte[] { 1 }, 10));
            Assert.True(publish.Wait(TimeSpan.FromSeconds(2)), "Replay backfill callback still holds channel lifecycle lock.");

            runtime.Release.Set();
            Assert.True(subscribe.Wait(TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void ClientDisconnectRequestsReplayCleanupAfterChannelLifecycleLock()
        {
            using var transport = new ProbeTransport();
            using var session = new FoxgloveSession("replay-disconnect-cleanup", transport);
            var runtime = new DisconnectAwareRuntimeContext
            {
                IsLifecycleLockAvailable = () => LockAvailableOnAnotherThread(
                    GetField(session, "_channelLifecycleLock"))
            };
            session.SetRuntimeContext(runtime);

            transport.Connect(7);
            transport.Disconnect(7);

            Assert.Equal((uint)7, runtime.DisconnectedClientId);
            Assert.True(runtime.IsLifecycleLockAvailableDuringCallback);
        }

        [Theory]
        [InlineData("json", true)]
        [InlineData("unsupported", false)]
        public void ClientPublishValidatesEncodingAndIsolatesRecorderFailure(string encoding, bool accepted)
        {
            using var transport = new ProbeTransport();
            var graph = new SessionGraphHandler(transport, null, null);
            using var stream = new FailingWriteStream();
            using var recorder = new McapRecorder(stream, chunkSizeBytes: 1);
            var calls = 0;
            var handler = new SessionClientPublishHandler(() => recorder, new SystemClock(), null, graph,
                (client, channel, topic, actualEncoding, payload) => calls++);
            handler.Advertise(1, JsonConvert.SerializeObject(new Advertise
            {
                Channels = new List<AdvertiseChannel>
                {
                    new AdvertiseChannel { Id = 7, Topic = "/input", Encoding = encoding }
                }
            }));
            stream.Fail = true;
            try
            {
                handler.RouteBinary(1, 7, new byte[] { 1, 2, 3 });
                Assert.Equal(accepted ? 1 : 0, calls);
                Assert.Equal(accepted, stream.FailedWrites > 0);
            }
            finally { stream.Fail = false; }
        }

        [Fact]
        public void GraphBroadcastSnapshotsRecipientsAndContinuesAfterSendFailure()
        {
            using var transport = new ProbeTransport();
            var graph = new SessionGraphHandler(transport, null, null);
            graph.Subscribe(1);
            graph.Subscribe(2);
            var sent = new List<uint>();
            var unlocked = true;
            transport.TextSend = (id, _) =>
            {
                unlocked &= LockAvailableOnAnotherThread(GetField(graph, "_subscriberScratchLock"));
                sent.Add(id);
                if (sent.Count == 1)
                {
                    graph.Unsubscribe(1);
                    graph.Unsubscribe(2);
                    throw new IOException("injected send failure");
                }
            };
            Assert.Throws<IOException>(() => graph.BroadcastUpdate());
            Assert.True(unlocked);
            Assert.Equal(new uint[] { 1, 2 }, sent.OrderBy(id => id));
            sent.Clear();
            graph.BroadcastUpdate();
            Assert.Empty(sent);
        }

        [Fact]
        public void ConnectionAdvertisesAndSeedsOneSnapshotDespiteReentrantRegistryChanges()
        {
            using var transport = new ProbeTransport();
            using var session = new FoxgloveSession("snapshot", transport);
            session.Channels.Register(new AdvertiseChannel { Id = 7, Topic = "/before", Encoding = "json" });
            session.Services.Register(new ServiceDescriptor { Name = "/first" });
            var frames = new List<JObject>();
            transport.TextSend = (_, json) =>
            {
                var frame = JObject.Parse(json);
                frames.Add(frame);
                if ((string)frame["op"] == "serverInfo")
                {
                    session.Channels.Register(new AdvertiseChannel { Id = 8, Topic = "/after", Encoding = "json" });
                    session.Services.Register(new ServiceDescriptor { Name = "/second" });
                }
            };

            transport.Connect(1);
            transport.Text(1, "{\"op\":\"subscribeConnectionGraph\"}");

            Assert.Equal(new[] { "serverInfo", "advertiseServices", "advertise", "connectionGraphUpdate" },
                frames.Select(frame => (string)frame["op"]));
            Assert.Equal("/first", (string)Assert.Single(frames[1]["services"])["name"]);
            Assert.Equal("/before", (string)Assert.Single(frames[2]["channels"])["topic"]);
            Assert.Equal("/first", (string)Assert.Single(frames[3]["advertisedServices"])["name"]);
            Assert.Equal("/before", (string)Assert.Single(frames[3]["publishedTopics"])["name"]);
        }

        [Fact]
        public void ConnectionGraphSnapshotsSortTopologyAndIdentifiers()
        {
            var graph = new ConnectionGraphRegistry();
            foreach (var name in new[] { "/z", "/a" })
                foreach (var id in new[] { "z", "a" })
                {
                    graph.AddPublishedTopic(name, id);
                    graph.AddSubscribedTopic(name, id);
                    graph.AddAdvertisedService(name, id);
                }
            var snapshot = graph.GetSnapshot();
            Assert.Equal(new[] { "/a", "/z" }, snapshot.PublishedTopics.Select(t => t.Name));
            Assert.Equal(new[] { "/a", "/z" }, snapshot.SubscribedTopics.Select(t => t.Name));
            Assert.Equal(new[] { "/a", "/z" }, snapshot.AdvertisedServices.Select(t => t.Name));
            Assert.All(snapshot.PublishedTopics, t => Assert.Equal(new[] { "a", "z" }, t.PublisherIds));
            Assert.All(snapshot.SubscribedTopics, t => Assert.Equal(new[] { "a", "z" }, t.SubscriberIds));
            Assert.All(snapshot.AdvertisedServices, t => Assert.Equal(new[] { "a", "z" }, t.ProviderIds));
        }

        [Fact]
        public void ParameterObserversAreIsolatedFromEachOther()
        {
            var store = new FoxgloveParameterStore();
            var values = new List<int>();
            store.OnParameterChanged += (_, _, _) => throw new IOException("injected observer failure");
            store.OnParameterChanged += (_, value, _) => values.Add((int)value);
            store.Register("value", new JValue(1), "number", true);
            Assert.True(store.TrySetFromClient("value", new JValue(2)));
            Assert.Equal(new[] { 1, 2 }, values);
        }

        [Fact]
        public void ServiceRegistryGuardsIdExhaustionAndJsonEncoding()
        {
            var registry = new FoxgloveServiceRegistry();
            typeof(FoxgloveServiceRegistry).GetField("_nextServiceId", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(registry, uint.MaxValue);
            Assert.Equal(uint.MaxValue, registry.Register(new ServiceDescriptor { Name = "/last" }));
            Assert.Throws<InvalidOperationException>(() => registry.Register(new ServiceDescriptor { Name = "/overflow" }));
            Assert.Single(registry.GetAll());
            foreach (var requestSide in new[] { true, false })
            {
                var invalid = new ServiceDescriptor { Name = "/encoding" };
                var schema = new ServiceSchemaDescriptor { Encoding = "protobuf" };
                if (requestSide) invalid.Request = schema; else invalid.Response = schema;
                Assert.Throws<ArgumentException>(() => new FoxgloveServiceRegistry().Register(invalid));
            }
            var valid = new FoxgloveServiceRegistry();
            Assert.Equal(1u, valid.Register(new ServiceDescriptor { Name = "/json",
                Request = new ServiceSchemaDescriptor { Encoding = "json" },
                Response = new ServiceSchemaDescriptor { Encoding = "json" } }));
        }

        [Fact]
        public void ServiceRegistryStoresAndReturnsDescriptorCopies()
        {
            var registry = new FoxgloveServiceRegistry();
            var descriptor = new ServiceDescriptor { Name = "/service", Type = "example.Service" };

            var first = registry.Register(descriptor);
            Assert.Throws<InvalidOperationException>(() => registry.Register(descriptor));
            descriptor.Name = "/other";
            var second = registry.Register(descriptor);
            registry.GetById(first).Name = "/changed-by-reader";

            Assert.NotEqual(first, second);
            Assert.Equal(0u, descriptor.Id);
            Assert.Equal((first, "/service"), (registry.GetById(first).Id, registry.GetById(first).Name));
            Assert.Equal((second, "/other"), (registry.GetById(second).Id, registry.GetById(second).Name));
        }

        private static object GetField(object value, string name)
            => value.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(value);

        private static bool LockAvailableOnAnotherThread(object gate)
        {
            var available = false;
            var thread = new Thread(() =>
            {
                if (!Monitor.TryEnter(gate, 500)) return;
                try { available = true; }
                finally { Monitor.Exit(gate); }
            });
            thread.Start();
            Assert.True(thread.Join(3000));
            return available;
        }

        private sealed class FailingWriteStream : MemoryStream
        {
            public bool Fail;
            public int FailedWrites;
            public override void Write(byte[] buffer, int offset, int count)
            {
                if (Fail) { FailedWrites++; throw new IOException("injected recorder failure"); }
                base.Write(buffer, offset, count);
            }
        }

        private sealed class ProbeSink : IFoxgloveMirrorSink
        {
            public Action OnPublish;
            public int PublishCount;
            public readonly HashSet<uint> Registered = new();
            public uint LastChannel;
            public ulong LastTime;
            public byte[] LastPayload;
            public bool HasChannelDemand(AdvertiseChannel channel) => Registered.Contains(channel.Id);
            public void RegisterChannel(AdvertiseChannel channel) => Registered.Add(channel.Id);
            public void UnregisterChannel(uint channelId) => Registered.Remove(channelId);
            public void Publish(AdvertiseChannel channel, ulong time, byte[] payload)
            {
                PublishCount++;
                LastChannel = channel.Id;
                LastTime = time;
                LastPayload = payload;
                OnPublish?.Invoke();
            }
        }

        private sealed class ProbeTransport : IFoxgloveTransport
        {
            public Action<uint, string> TextSend;
            public Action<uint, byte[]> Binary;
            public int BinaryCount;
            public bool IsRunning => true;
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Connect(uint id) => OnClientConnected?.Invoke(id);
            public void Disconnect(uint id) => OnClientDisconnected?.Invoke(id);
            public void Text(uint id, string text) => OnTextReceived?.Invoke(id, text);
            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() { }
            public void BroadcastText(string text) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint id, string text) => TextSend?.Invoke(id, text);
            public void SendBinary(uint id, byte[] data) { BinaryCount++; Binary?.Invoke(id, data); }
        }

        private sealed class BlockingBackfillContext : IRuntimeContext
        {
            internal readonly ManualResetEventSlim Entered = new();
            internal readonly ManualResetEventSlim Release = new();
            public bool PlaybackEnabled => true;
            public FoxgloveAssetRegistry Assets { get; } = new();
            public ulong GetPlaybackStartNs() => 0;
            public ulong GetPlaybackEndNs() => ulong.MaxValue;
            public void ApplyPlaybackCommand(byte cmd, float speed, bool hasSeek, ulong seekNs) { }
            public PlaybackClock.PlaybackStateSnapshot GetPlaybackState(bool didSeek, string requestId) => default;
            public PlaybackClock.PlaybackStateSnapshot ApplyPlaybackControl(byte cmd, float speed, bool hasSeek, ulong seekNs, string requestId) => default;
            public void ReplaySeek(ulong timeNs) { }
            public void ReplayPlay() { }
            public void ReplayPause() { }
            public void RequestReplaySubscriberBackfill()
            {
                Entered.Set();
                Release.Wait(TimeSpan.FromSeconds(5));
            }
        }

        private sealed class DisconnectAwareRuntimeContext : IRuntimeContext, IClientReplayDisconnectContext
        {
            internal Func<bool> IsLifecycleLockAvailable { get; set; }
            internal uint DisconnectedClientId { get; private set; }
            internal bool IsLifecycleLockAvailableDuringCallback { get; private set; }
            public bool PlaybackEnabled => true;
            public FoxgloveAssetRegistry Assets { get; } = new();
            public ulong GetPlaybackStartNs() => 0;
            public ulong GetPlaybackEndNs() => ulong.MaxValue;
            public void ApplyPlaybackCommand(byte cmd, float speed, bool hasSeek, ulong seekNs) { }
            public PlaybackClock.PlaybackStateSnapshot GetPlaybackState(bool didSeek, string requestId) => default;
            public PlaybackClock.PlaybackStateSnapshot ApplyPlaybackControl(byte cmd, float speed, bool hasSeek, ulong seekNs, string requestId) => default;
            public void ReplaySeek(ulong timeNs) { }
            public void ReplayPlay() { }
            public void ReplayPause() { }
            public void RequestReplaySubscriberBackfill() { }

            public void CancelReplayForClient(uint clientId)
            {
                DisconnectedClientId = clientId;
                IsLifecycleLockAvailableDuringCallback = IsLifecycleLockAvailable?.Invoke() == true;
            }
        }
    }
}
