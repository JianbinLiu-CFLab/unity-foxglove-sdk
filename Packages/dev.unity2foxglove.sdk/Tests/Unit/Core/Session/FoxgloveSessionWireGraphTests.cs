// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core/Session
// Purpose: Connection graph updates and isolation of client-published channels.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core.Session
{
    public sealed partial class FoxgloveSessionWireTests
    {
        /// <summary>Graph subscribers observe channel topology until they unsubscribe.</summary>
        [Fact]
        public void ConnectionGraphSubscriptionControlsUpdates()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("graph", transport);
            transport.ConnectWireClient(1);
            var capabilities = JObject.Parse(Assert.Single(transport.TextFrames).Json)["capabilities"].Values<string>();
            Assert.Contains("connectionGraph", capabilities);
            Assert.Contains("clientPublish", capabilities);

            transport.ReceiveWireText(1, "{\"op\":\"subscribeConnectionGraph\"}");
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/t1", Encoding = "json" });
            var update = WireGraphUpdatesFor(transport, 1).Last();
            var topic = Assert.Single(Assert.IsType<JArray>(update["publishedTopics"]));
            Assert.Equal("/t1", (string)topic["name"]);
            Assert.NotEmpty(Assert.IsType<JArray>(topic["publisherIds"]));

            transport.ClearWireMessages();
            transport.ReceiveWireText(1, "{\"op\":\"unsubscribeConnectionGraph\"}");
            session.RegisterChannel(new AdvertiseChannel { Id = 2, Topic = "/t2", Encoding = "json" });
            Assert.Empty(WireGraphUpdatesFor(transport, 1));
        }

        /// <summary>Identical channel ids advertised by different clients route separately.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        public void ClientPublishRoutesByClientAndChannelAndStopsAfterDisconnect(uint channelId)
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("graph", transport);
            transport.ConnectWireClient(1);
            transport.ConnectWireClient(2);
            AdvertiseWireGraphClient(transport, 1, channelId, "/c/t1");
            AdvertiseWireGraphClient(transport, 2, channelId, "/c/t2");
            var observed = new List<(uint ClientId, uint ChannelId, string Topic, string Payload)>();
            session.OnClientMessage += (client, channel, topic, bytes) =>
                observed.Add((client, channel, topic, Encoding.UTF8.GetString(bytes)));

            var frame = new byte[9];
            frame[0] = ClientOpcode.MessageData;
            BinaryEncoding.WriteU32LE(frame, 1, channelId);
            Encoding.UTF8.GetBytes("data", frame.AsSpan(5));
            transport.ReceiveWireBinary(1, frame);
            transport.ReceiveWireBinary(2, frame);
            Assert.Equal(new[] { (1U, channelId, "/c/t1", "data"), (2U, channelId, "/c/t2", "data") }, observed);

            observed.Clear();
            transport.DisconnectWireClient(1);
            transport.ReceiveWireBinary(1, frame);
            transport.ReceiveWireBinary(2, frame);
            Assert.Equal((2U, channelId, "/c/t2", "data"), Assert.Single(observed));
        }

        /// <summary>Client publishers and subscribers disappear from the graph when that client disconnects.</summary>
        [Fact]
        public void DisconnectClearsTheClientsPublishedAndSubscribedTopics()
        {
            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("graph", transport);
            transport.ConnectWireClient(1);
            transport.ReceiveWireText(1, "{\"op\":\"subscribeConnectionGraph\"}");
            transport.ConnectWireClient(2);
            transport.ReceiveWireText(2, "{\"op\":\"subscribeConnectionGraph\"}");
            session.RegisterChannel(new AdvertiseChannel { Id = 10, Topic = "/server/t1", Encoding = "json" });
            transport.ReceiveWireText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":10}]}");
            transport.ClearWireMessages();
            AdvertiseWireGraphClient(transport, 1, 5, "/client/t1");

            var before = WireGraphUpdatesFor(transport, 2).Last();
            Assert.Contains(Assert.IsType<JArray>(before["subscribedTopics"]), topic => (string)topic["name"] == "/server/t1");
            Assert.Contains(Assert.IsType<JArray>(before["publishedTopics"]), topic => (string)topic["name"] == "/client/t1");

            transport.DisconnectWireClient(1);
            transport.ConnectWireClient(3);
            transport.ReceiveWireText(3, "{\"op\":\"subscribeConnectionGraph\"}");
            var after = WireGraphUpdatesFor(transport, 3).Last();
            Assert.Empty(Assert.IsType<JArray>(after["subscribedTopics"]));
            var serverTopic = Assert.Single(Assert.IsType<JArray>(after["publishedTopics"]));
            Assert.Equal("/server/t1", (string)serverTopic["name"]);
        }

        private static IEnumerable<JObject> WireGraphUpdatesFor(WireSessionTransport transport, uint clientId)
            => transport.TextFrames.Where(frame => frame.ClientId == clientId)
                .Select(frame => JObject.Parse(frame.Json))
                .Where(message => (string)message["op"] == "connectionGraphUpdate");

        private static void AdvertiseWireGraphClient(WireSessionTransport transport, uint clientId, uint channelId, string topic)
            => transport.ReceiveWireText(clientId, $"{{\"op\":\"advertise\",\"channels\":[{{\"id\":{channelId},\"topic\":\"{topic}\",\"encoding\":\"json\"}}]}}");
    }
}
