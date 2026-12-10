// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: WebSocket negotiation, browser origins, and subscribed delivery on loopback.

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
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    /// <summary>Exercises the client handshake and protocol delivery through real loopback sockets.</summary>
    public sealed class ManagedWebSocketClientContractTests
    {
        /// <summary>The negotiated Foxglove subprotocol delivers server info first.</summary>
        [Fact]
        public async Task AcceptedWebSocketReceivesServerInfo()
        {
            using var backend = new ManagedWsBackend();
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("IntegrationTest", port: 0);

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new ClientWebSocket();
            await ConnectContractClientAsync(client, backend, deadline.Token);
            Assert.Equal(WebSocketState.Open, client.State);
            Assert.Equal(Subprotocol.SdkV1, client.SubProtocol);
            var info = await ReceiveContractJsonAsync(client, deadline.Token);
            Assert.Equal("serverInfo", (string)info["op"]);
            Assert.Equal("IntegrationTest", (string)info["name"]);
        }

        /// <summary>An unsupported subprotocol cannot upgrade to a Foxglove connection.</summary>
        [Fact]
        public async Task UnsupportedWebSocketSubprotocolIsRejected()
        {
            using var backend = new ManagedWsBackend();
            backend.Start("127.0.0.1", 0);

            var status = await ProbeContractUpgradeAsync(backend, "wrong.protocol.v1", origin: null);
            Assert.Equal("HTTP/1.1 400 Bad Request", status);
        }

        /// <summary>Legacy non-browser and allowlisted browser origins upgrade while an unlisted origin is forbidden.</summary>
        [Theory]
        [InlineData(null, null, "HTTP/1.1 101 Switching Protocols")]
        [InlineData("http://localhost:3000", "http://localhost:3000", "HTTP/1.1 101 Switching Protocols")]
        [InlineData(null, "file://", "HTTP/1.1 101 Switching Protocols")]
        [InlineData(null, "https://unlisted.example", "HTTP/1.1 403 Forbidden")]
        public async Task OriginControlsWebSocketUpgrade(string allowedOrigin, string requestOrigin, string expectedStatus)
        {
            using var backend = new ManagedWsBackend();
            if (allowedOrigin != null)
                backend.AddAllowedOrigin(allowedOrigin);
            backend.Start("127.0.0.1", 0);

            Assert.Equal(expectedStatus, await ProbeContractUpgradeAsync(backend, Subprotocol.SdkV1, requestOrigin));
        }

        /// <summary>A configured page URL is normalized to the browser origin.</summary>
        [Fact]
        public async Task PageUrlAllowlistAcceptsItsOrigin()
        {
            const string origin = "https://app.foxglove.dev";
            using var backend = new ManagedWsBackend();
            backend.AddAllowedOrigin(origin + "/view?layoutId=layout&ds=foxglove-websocket");
            backend.Start("127.0.0.1", 0);

            Assert.Equal(origin, Assert.Single(backend.AllowedOrigins));
            Assert.Equal("HTTP/1.1 101 Switching Protocols", await ProbeContractUpgradeAsync(backend, Subprotocol.SdkV1, origin));
        }

        /// <summary>An opaque file origin can upgrade using the configured token and opt-in.</summary>
        [Fact]
        public async Task AuthenticatedOpaqueFileOriginIsAccepted()
        {
            const string token = "origin-test-token";
            using var backend = new ManagedWsBackend(new ManagedWebSocketOptions
            {
                AllowOpaqueOrigin = true,
                SharedToken = token
            });
            backend.Start("127.0.0.1", 0);

            Assert.Equal("HTTP/1.1 101 Switching Protocols",
                await ProbeContractUpgradeAsync(backend, Subprotocol.SdkV1, "null", "/?token=" + token));
        }

        /// <summary>Restarting a runtime creates a fresh session and advertises only the new channel.</summary>
        [Fact]
        public async Task RestartReusesTransportWithFreshAdvertisedState()
        {
            using var backend = new ManagedWsBackend();
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("R1", port: 0);
            runtime.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/t1", Encoding = "json" });
            var oldId = runtime.Session.SessionId;
            runtime.Stop();

            runtime.Start("R2", port: 0);
            runtime.RegisterChannel(new AdvertiseChannel { Id = 2, Topic = "/t2", Encoding = "json" });
            Assert.NotEqual(oldId, runtime.Session.SessionId);
            Assert.Equal(1, runtime.Session.Channels.Count);

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new ClientWebSocket();
            await ConnectContractClientAsync(client, backend, deadline.Token);
            var info = await ReceiveContractJsonAsync(client, deadline.Token);
            Assert.Equal(runtime.Session.SessionId, (string)info["sessionId"]);
            var advertise = await ReceiveContractJsonAsync(client, deadline.Token);
            Assert.Equal("/t2", (string)Assert.Single(Assert.IsType<JArray>(advertise["channels"]))["topic"]);
        }

        /// <summary>Subscribe and unsubscribe control observed delivery and preserve the subscription id.</summary>
        [Fact]
        public async Task UnsubscribedClientDoesNotReceiveAnInterveningPublication()
        {
            using var backend = new ManagedWsBackend();
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("Publish", port: 0);
            runtime.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/t", Encoding = "json" });

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new ClientWebSocket();
            await ConnectContractClientAsync(client, backend, deadline.Token);
            Assert.Equal("serverInfo", (string)(await ReceiveContractJsonAsync(client, deadline.Token))["op"]);
            var advertise = await ReceiveContractJsonAsync(client, deadline.Token);
            Assert.Equal("advertise", (string)advertise["op"]);
            Assert.Equal("/t", (string)advertise["channels"]?[0]?["topic"]);

            const string subscribe = "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":1}]}";
            await SendContractCommandAsync(client, subscribe, deadline.Token);
            await WaitForContractChannelDemandAsync(runtime.Session, true, deadline.Token);
            runtime.Publish(1, Encoding.UTF8.GetBytes("{\"x\":1}"));
            Assert.Equal("{\"x\":1}", await ReadContractPublicationAsync(client, deadline.Token));

            await SendContractCommandAsync(client, "{\"op\":\"unsubscribe\",\"subscriptionIds\":[100]}", deadline.Token);
            await WaitForContractChannelDemandAsync(runtime.Session, false, deadline.Token);
            runtime.Publish(1, Encoding.UTF8.GetBytes("{\"x\":2}"));

            await SendContractCommandAsync(client, subscribe, deadline.Token);
            await WaitForContractChannelDemandAsync(runtime.Session, true, deadline.Token);
            runtime.Publish(1, Encoding.UTF8.GetBytes("{\"x\":3}"));
            Assert.Equal("{\"x\":3}", await ReadContractPublicationAsync(client, deadline.Token));
        }

        /// <summary>Typed advertise sends the schema name and JSON schema to a newly connected client.</summary>
        [Fact]
        public async Task TypedWebSocketAdvertisementIncludesTheSchema()
        {
            using var backend = new ManagedWsBackend();
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("SchemaTest", port: 0);
            var unknown = Assert.Throws<InvalidOperationException>(() => runtime.RegisterSchemaChannel(1, "/t", "nonexistent.Schema"));
            Assert.Contains("nonexistent.Schema", unknown.Message, StringComparison.Ordinal);
            runtime.RegisterSchemaChannel(10, "/tf", "foxglove.FrameTransform");

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new ClientWebSocket();
            await ConnectContractClientAsync(client, backend, deadline.Token);
            Assert.Equal("serverInfo", (string)(await ReceiveContractJsonAsync(client, deadline.Token))["op"]);
            var advertise = await ReceiveContractJsonAsync(client, deadline.Token);
            Assert.Equal("advertise", (string)advertise["op"]);
            var channel = Assert.Single(Assert.IsType<JArray>(advertise["channels"]));
            Assert.Equal(10U, (uint)channel["id"]);
            Assert.Equal("/tf", (string)channel["topic"]);
            Assert.Equal("json", (string)channel["encoding"]);
            Assert.Equal("foxglove.FrameTransform", (string)channel["schemaName"]);
            Assert.Equal("jsonschema", (string)channel["schemaEncoding"]);
            Assert.Equal("foxglove.FrameTransform", (string)JObject.Parse((string)channel["schema"])["title"]);
        }

        /// <summary>A subscribed WebSocket receives the typed scene entity and cube dimensions.</summary>
        [Fact]
        public async Task SubscribedWebSocketReceivesSceneUpdate()
        {
            using var backend = new ManagedWsBackend();
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("SceneTest", port: 0);
            runtime.RegisterSchemaChannel(1, "/scene", "foxglove.SceneUpdate");

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new ClientWebSocket();
            await ConnectContractClientAsync(client, backend, deadline.Token);
            await ReceiveContractJsonAsync(client, deadline.Token);
            await ReceiveContractJsonAsync(client, deadline.Token);
            await SendContractCommandAsync(client,
                "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":1}]}", deadline.Token);
            await WaitForContractChannelDemandAsync(runtime.Session, true, deadline.Token);

            runtime.PublishJson(1, new SceneUpdateMessage
            {
                Entities = new List<SceneEntity>
                {
                    new SceneEntity
                    {
                        Id = "phase3_cube",
                        FrameId = "unity_world",
                        Timestamp = new FoxgloveTime { Sec = 1 },
                        Lifetime = new FoxgloveDuration(),
                        Cubes = new List<CubePrimitive>
                        {
                            new CubePrimitive
                            {
                                Pose = new FoxglovePose { Position = new FoxgloveVector3(), Orientation = new FoxgloveQuaternion { W = 1 } },
                                Size = new FoxgloveVector3 { X = 1, Y = 1, Z = 1 },
                                Color = new FoxgloveColor { G = 1, A = 1 }
                            }
                        }
                    }
                }
            });

            var scene = JObject.Parse(await ReadContractPublicationAsync(client, deadline.Token));
            var entity = Assert.Single(Assert.IsType<JArray>(scene["entities"]));
            Assert.Equal("phase3_cube", (string)entity["id"]);
            Assert.Equal(1.0, (double)entity["cubes"][0]["size"]["x"]);

            runtime.PublishJson(1, new CubePrimitive { Size = new FoxgloveVector3 { X = 1, Y = 2, Z = 3 } });
            var cube = JObject.Parse(await ReadContractPublicationAsync(client, deadline.Token));
            Assert.Equal(1.0, (double)cube["size"]["x"]);
        }

        private static int ReadContractListenerPort(ManagedWsBackend backend)
        {
            var listener = typeof(ManagedWsBackend).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic);
            return ((IPEndPoint)Assert.IsType<TcpListener>(listener?.GetValue(backend)).LocalEndpoint).Port;
        }

        private static Task ConnectContractClientAsync(ClientWebSocket client, ManagedWsBackend backend, CancellationToken token)
        {
            client.Options.AddSubProtocol(Subprotocol.SdkV1);
            return client.ConnectAsync(new Uri($"ws://127.0.0.1:{ReadContractListenerPort(backend)}/"), token);
        }

        private static async Task<string> ProbeContractUpgradeAsync(
            ManagedWsBackend backend, string protocol, string origin, string target = "/")
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var port = ReadContractListenerPort(backend);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, deadline.Token);
            using var stream = client.GetStream();
            var request = $"GET {target} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n"
                + "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\n"
                + $"Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Protocol: {protocol}\r\n";
            if (origin != null)
                request += $"Origin: {origin}\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request + "\r\n"), deadline.Token);
            using var reader = new StreamReader(stream, Encoding.ASCII);
            return await reader.ReadLineAsync(deadline.Token);
        }

        private static Task SendContractCommandAsync(ClientWebSocket client, string command, CancellationToken token)
            => client.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(command)), WebSocketMessageType.Text, true, token);

        private static async Task WaitForContractChannelDemandAsync(FoxgloveSession session, bool expected, CancellationToken token)
        {
            while (session.HasChannelDemand(1) != expected)
                await Task.Delay(10, token);
        }

        private static async Task<JObject> ReceiveContractJsonAsync(ClientWebSocket client, CancellationToken token)
            => JObject.Parse(Encoding.UTF8.GetString(await ReceiveContractFrameAsync(client, WebSocketMessageType.Text, token)));

        private static async Task<string> ReadContractPublicationAsync(ClientWebSocket client, CancellationToken token)
        {
            var frame = await ReceiveContractFrameAsync(client, WebSocketMessageType.Binary, token);
            Assert.True(frame.Length >= 13);
            Assert.Equal(ServerOpcode.MessageData, frame[0]);
            Assert.Equal(100U, BinaryEncoding.ReadU32LE(frame, 1));
            return Encoding.UTF8.GetString(frame, 13, frame.Length - 13);
        }

        private static async Task<byte[]> ReceiveContractFrameAsync(
            ClientWebSocket client, WebSocketMessageType type, CancellationToken token)
        {
            var buffer = new byte[4096];
            using var frame = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                Assert.Equal(type, result.MessageType);
                frame.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            return frame.ToArray();
        }
    }
}
