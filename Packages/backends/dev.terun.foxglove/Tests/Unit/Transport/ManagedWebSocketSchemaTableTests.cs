// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: foxglove.sdk.v1.1 negotiation and schema-table advertisements on loopback sockets.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    /// <summary>Exercises schema deduplication through the managed WebSocket server.</summary>
    [Trait("Domain", "Transport")]
    public sealed class ManagedWebSocketSchemaTableTests
    {
        private const string V11 = "foxglove.sdk.v1.1";
        private const int TransformCount = 20;
        private const int CameraCount = 3;

        [Theory]
        [InlineData(V11, V11)]
        [InlineData(V11, "foxglove.websocket.v1", "foxglove.sdk.v1", V11)]
        [InlineData(V11, V11, "foxglove.sdk.v1")]
        [InlineData("foxglove.websocket.v1", "foxglove.websocket.v1", "foxglove.sdk.v1")]
        [InlineData("foxglove.sdk.v1", "foxglove.sdk.v1.10", "foxglove.sdk.v1")]
        public async Task ServerPrefersTheNewestOfferedSubprotocol(string expected, params string[] offered)
        {
            using var server = new Server();
            using var client = await server.ConnectAsync(offered);

            Assert.Equal(expected, client.Subprotocol);
        }

        [Fact]
        public async Task ManyChannelsSharingSchemasSendEachSchemaOnce()
        {
            using var server = new Server();
            RegisterSensors(server.Runtime);
            using var modern = await server.ConnectAsync(V11);
            using var legacy = await server.ConnectAsync(Subprotocol.SdkV1);

            await modern.ReceiveAsync("serverInfo");
            await legacy.ReceiveAsync("serverInfo");
            var modernText = await modern.ReceiveTextAsync("advertise");
            var legacyText = await legacy.ReceiveTextAsync("advertise");

            var advertise = JObject.Parse(modernText);
            Assert.Equal(2, advertise["schemas"].Count());
            Assert.Equal(new uint[] { 1, 2 }, advertise["schemas"].Select(schema => (uint)schema["id"]));
            Assert.Equal(TransformCount + CameraCount, advertise["channels"].Count());
            Assert.All(advertise["channels"], channel => Assert.Null(channel["schema"]));
            AssertSameChannels(modern.Resolve(advertise), JObject.Parse(legacyText)["channels"]);
            Assert.InRange(modernText.Length, 1, legacyText.Length / 5);
        }

        [Fact]
        public async Task LegacyClientsKeepTheirExactAdvertiseText()
        {
            using var server = new Server();
            using var modern = await server.ConnectAsync(V11);
            using var legacy = await server.ConnectAsync(Subprotocol.SdkV1);
            await modern.ReceiveAsync("serverInfo");
            await legacy.ReceiveAsync("serverInfo");
            var channel = Channel(7, "/tf/late", "a.Schema", "{\"type\":\"object\"}");

            server.Runtime.RegisterChannel(channel);

            var expected = JsonConvert.SerializeObject(
                new Advertise { Channels = new List<AdvertiseChannel> { channel } });
            Assert.Equal(expected, await legacy.ReceiveTextAsync("advertise"));
            AssertSameChannels(
                modern.Resolve(await modern.ReceiveAsync("advertise")),
                JObject.Parse(expected)["channels"]);
        }

        [Fact]
        public async Task LaterChannelsReferenceKnownSchemasAndReconnectStartsOver()
        {
            using var server = new Server();
            server.Runtime.RegisterChannel(Channel(1, "/a", "a.Schema", "{}"));
            using (var first = await server.ConnectAsync(V11))
            {
                await first.ReceiveAsync("serverInfo");
                Assert.Equal(1U, (uint)(await first.ReceiveAsync("advertise"))["schemas"][0]["id"]);

                server.Runtime.RegisterChannel(Channel(2, "/b", "a.Schema", "{}"));
                var known = await first.ReceiveAsync("advertise");
                Assert.Null(known["schemas"]);
                Assert.Equal(1U, (uint)known["channels"][0]["schemaId"]);

                server.Runtime.RegisterChannel(Channel(3, "/c", "a.Schema", "{\"type\":\"object\"}"));
                Assert.Equal(2U, (uint)(await first.ReceiveAsync("advertise"))["schemas"][0]["id"]);
            }

            using var second = await server.ConnectAsync(V11);
            await second.ReceiveAsync("serverInfo");
            var snapshot = await second.ReceiveAsync("advertise");
            Assert.Equal(new uint[] { 1, 2 }, snapshot["schemas"].Select(schema => (uint)schema["id"]));
            Assert.Equal(3, second.Resolve(snapshot).Count);
        }

        [Fact]
        public async Task ChannelsRegisteredWhileAClientConnectsKeepTheirSchemas()
        {
            var backend = new ManagedWsBackend();
            FoxgloveRuntime runtime = null;
            backend.OnClientConnected += _ =>
            {
                runtime.RegisterChannel(Channel(2, "/before", "before.Schema", "{\"title\":\"before\"}"));
                runtime.UnregisterChannel(1);
                runtime.RegisterChannel(Channel(1, "/first", "first.Schema", "{\"title\":\"first\"}"));
            };
            using var server = new Server(backend);
            runtime = server.Runtime;
            runtime.RegisterChannel(Channel(1, "/first", "first.Schema", "{\"title\":\"first\"}"));
            var callbacksDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.OnClientConnected += _ =>
            {
                runtime.RegisterChannel(Channel(3, "/after", "after.Schema", "{\"title\":\"after\"}"));
                callbacksDone.SetResult(true);
            };

            using var client = await server.ConnectAsync(V11);
            await client.ReceiveAsync("serverInfo");
            await callbacksDone.Task.WaitAsync(client.Token);
            var visible = new Dictionary<uint, JObject>();
            // The last message this client receives, so everything before it has arrived.
            runtime.RegisterChannel(Channel(4, "/last", "last.Schema", "{\"title\":\"last\"}"));
            while (!visible.ContainsKey(4))
            {
                var message = JObject.Parse(await client.ReceiveTextAsync(null));
                if ((string)message["op"] == "advertise")
                    foreach (var channel in client.Resolve(message))
                        visible[(uint)channel["id"]] = channel;
                else if ((string)message["op"] == "unadvertise")
                    foreach (var id in message["channelIds"])
                        visible.Remove((uint)id);
            }

            Assert.Equal(new uint[] { 1, 2, 3, 4 }, visible.Keys.OrderBy(id => id));
            Assert.Equal(
                new[] { "first.Schema", "before.Schema", "after.Schema", "last.Schema" },
                visible.OrderBy(pair => pair.Key).Select(pair => (string)pair.Value["schemaName"]));
        }

        [Fact]
        public async Task BothSubprotocolsReceiveSubscribedMessages()
        {
            using var server = new Server();
            server.Runtime.RegisterChannel(Channel(1, "/a", "a.Schema", "{}"));
            foreach (var protocol in new[] { V11, Subprotocol.SdkV1 })
            {
                using var client = await server.ConnectAsync(protocol);
                await client.ReceiveAsync("serverInfo");
                await client.ReceiveAsync("advertise");
                await client.SendAsync("{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":5,\"channelId\":1}]}");
                while (!server.Runtime.Session.HasChannelDemand(1))
                    await Task.Delay(10, client.Token);

                server.Runtime.Publish(1, new byte[] { 1, 2, 3 });
                Assert.Equal(new byte[] { 1, 2, 3 }, (await client.ReceiveBinaryAsync()).Skip(13));
                await client.CloseAsync();
                while (server.Runtime.Session.HasChannelDemand(1))
                    await Task.Delay(10, client.Token);
            }
        }

        private static void RegisterSensors(FoxgloveRuntime runtime)
        {
            for (uint i = 0; i < TransformCount; i++)
                runtime.RegisterSchemaChannel(100 + i, "/robot_" + i + "/tf", "foxglove.FrameTransform", "protobuf");
            for (uint i = 0; i < CameraCount; i++)
                runtime.RegisterSchemaChannel(200 + i, "/camera_" + i, "foxglove.CompressedImage", "protobuf");
        }

        private static AdvertiseChannel Channel(uint id, string topic, string schemaName, string schema) => new()
        {
            Id = id, Topic = topic, Encoding = "json",
            SchemaName = schemaName, SchemaEncoding = "jsonschema", Schema = schema
        };

        private static void AssertSameChannels(IEnumerable<JObject> resolved, JToken legacyChannels)
            => Assert.Equal(
                legacyChannels.Select(channel => channel.ToString()),
                resolved.Select(channel => channel.ToString()));

        private sealed class Server : IDisposable
        {
            private readonly ManagedWsBackend _backend;

            internal Server(ManagedWsBackend backend = null)
            {
                _backend = backend ?? new ManagedWsBackend();
                Runtime = new FoxgloveRuntime(_backend, new SystemClock(), ProtobufSchemas());
                Runtime.Start("SchemaTableTest", port: 0);
            }

            internal FoxgloveRuntime Runtime { get; }

            internal async Task<Client> ConnectAsync(params string[] offered)
            {
                var client = new Client(offered);
                await client.ConnectAsync((int)_backend.BoundPort);
                return client;
            }

            public void Dispose()
            {
                Runtime.Dispose();
                _backend.Dispose();
            }

            private static ISchemaRegistry ProtobufSchemas()
            {
                var registry = new DefaultSchemaRegistry();
                foreach (var name in new[] { "foxglove.FrameTransform", "foxglove.CompressedImage" })
                    registry.Register(new SchemaEntry
                    {
                        Name = name,
                        Encoding = "protobuf",
                        Content = Convert.ToBase64String(Encoding.UTF8.GetBytes(name.PadRight(9000, '.')))
                    });
                return registry;
            }
        }

        private sealed class Client : IDisposable
        {
            private readonly ClientWebSocket _socket = new();
            private readonly CancellationTokenSource _deadline = new(TimeSpan.FromSeconds(20));
            private readonly Dictionary<uint, JToken> _schemas = new();

            internal Client(IEnumerable<string> offered)
            {
                foreach (var protocol in offered)
                    _socket.Options.AddSubProtocol(protocol);
            }

            internal string Subprotocol => _socket.SubProtocol;
            internal CancellationToken Token => _deadline.Token;

            internal Task ConnectAsync(int port)
                => _socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), Token);

            internal Task SendAsync(string json)
                => _socket.SendAsync(
                    new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, Token);

            internal Task CloseAsync()
                => _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", Token);

            /// <summary>Applies the client rules: a schema must be defined before a channel refers to it.</summary>
            internal List<JObject> Resolve(JObject advertise)
            {
                foreach (var schema in advertise["schemas"] ?? new JArray())
                    _schemas.Add((uint)schema["id"], schema);
                return advertise["channels"].Select(channel =>
                {
                    var schema = _schemas[(uint)channel["schemaId"]];
                    return new JObject
                    {
                        ["id"] = channel["id"],
                        ["topic"] = channel["topic"],
                        ["encoding"] = channel["encoding"],
                        ["schemaName"] = schema["name"],
                        ["schemaEncoding"] = schema["encoding"],
                        ["schema"] = schema["data"]
                    };
                }).ToList();
            }

            internal async Task<JObject> ReceiveAsync(string op) => JObject.Parse(await ReceiveTextAsync(op));

            internal async Task<string> ReceiveTextAsync(string op)
            {
                while (true)
                {
                    var (type, payload) = await ReceiveFrameAsync();
                    if (type != WebSocketMessageType.Text)
                        continue;
                    var text = Encoding.UTF8.GetString(payload);
                    if (op == null || (string)JObject.Parse(text)["op"] == op)
                        return text;
                }
            }

            internal async Task<byte[]> ReceiveBinaryAsync()
            {
                while (true)
                {
                    var (type, payload) = await ReceiveFrameAsync();
                    if (type == WebSocketMessageType.Binary && payload[0] == ServerOpcode.MessageData)
                        return payload;
                }
            }

            private async Task<(WebSocketMessageType, byte[])> ReceiveFrameAsync()
            {
                var buffer = new byte[8192];
                using var frame = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), Token);
                    frame.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);
                return (result.MessageType, frame.ToArray());
            }

            public void Dispose()
            {
                _socket.Dispose();
                _deadline.Dispose();
            }
        }
    }
}
