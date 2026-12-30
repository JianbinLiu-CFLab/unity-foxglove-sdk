// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Foxglove client advertise, message routing, multi-client isolation, and disconnect cleanup tests.

using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Protocol")]
    public sealed class ClientPublishProtocolTests
    {
        /// <summary>
                /// A client advertise message must register a client channel and
                /// subsequent client MessageData binary frames must dispatch
                /// through <c>OnClientMessage</c> with the correct topic.
                /// </summary>
                [Fact]
                public void ClientAdvertiseRegistersChannel()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    fake.SimulateConnect(1);

                    var advJson = JsonConvert.SerializeObject(new Advertise
                    {
                        Channels = new List<AdvertiseChannel>
                        {
                            new() { Id = 10, Topic = "/client/t1", Encoding = "json" }
                        }
                    });
                    fake.SimulateText(1, advJson);

                    // Send client MessageData
                    var payload = Encoding.UTF8.GetBytes("hello");
                    var frame = new byte[1 + 4 + payload.Length];
                    frame[0] = ClientOpcode.MessageData;
                    BinaryEncoding.WriteU32LE(frame, 1, 10);
                    Buffer.BlockCopy(payload, 0, frame, 5, payload.Length);

                    var received = false;
                    session.OnClientMessage += (clientId, chId, topic, pl) =>
                    {
                        received = clientId == 1 && chId == 10 && topic == "/client/t1";
                    };
                    fake.SimulateBinary(1, frame);
                    Assert.True(received, "Client MessageData received via OnClientMessage");
                }

        /// <summary>
                /// A client binary MessageData frame must be decoded and
                /// dispatched with the correct channel id, topic, and payload.
                /// </summary>
                [Fact]
                public void ClientMessageData()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    fake.SimulateConnect(1);

                    // Advertise client channel
                    fake.SimulateText(1, "{\"op\":\"advertise\",\"channels\":[{\"id\":5,\"topic\":\"/c/t\",\"encoding\":\"json\"}]}");

                    var payload = Encoding.UTF8.GetBytes("data");
                    var frame = new byte[1 + 4 + payload.Length];
                    frame[0] = ClientOpcode.MessageData;
                    BinaryEncoding.WriteU32LE(frame, 1, 5);
                    Buffer.BlockCopy(payload, 0, frame, 5, payload.Length);

                    var gotMessage = false;
                    session.OnClientMessage += (cid, ch, topic, pl) =>
                        gotMessage = cid == 1 && ch == 5 && Encoding.UTF8.GetString(pl) == "data";
                    fake.SimulateBinary(1, frame);
                    Assert.True(gotMessage, "Client binary MessageData dispatched");
                }

        /// <summary>
                /// Two clients advertising the same channel id but different
                /// topics must each route correctly to their own topic without
                /// cross-contamination.
                /// </summary>
                [Fact]
                public void TwoClientsDifferentChannelIds()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    fake.SimulateConnect(1);
                    fake.SimulateConnect(2);

                    // Both advertise channelId=1 — must not collide
                    fake.SimulateText(1, "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/c/t1\",\"encoding\":\"json\"}]}");
                    fake.SimulateText(2, "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/c/t2\",\"encoding\":\"json\"}]}");

                    var received = new List<string>();
                    session.OnClientMessage += (cid, ch, topic, pl) => received.Add($"{cid}:{topic}");

                    var payload = Encoding.UTF8.GetBytes("x");
                    var frame1 = new byte[1 + 4 + 1]; frame1[0] = ClientOpcode.MessageData;
                    BinaryEncoding.WriteU32LE(frame1, 1, 1); frame1[5] = 120;
                    fake.SimulateBinary(1, frame1);

                    fake.SimulateBinary(2, frame1);

                    Assert.True(received.Contains("1:/c/t1"), "Client 1 channel 1 routes to /c/t1");
                    Assert.True(received.Contains("2:/c/t2"), "Client 2 channel 1 routes to /c/t2");
                }

        /// <summary>
                /// When a client disconnects, its advertised client channels must
                /// be cleaned up so that subsequent binary frames no longer
                /// dispatch.
                /// </summary>
                [Fact]
                public void ClientDisconnectCleansUp()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    fake.SimulateConnect(1);
                    fake.SimulateText(1, "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/c/t\",\"encoding\":\"json\"}]}");
                    fake.SimulateDisconnect(1);

                    // Client channel should be cleaned
                    var gotMsg = false;
                    session.OnClientMessage += (cid, ch, topic, pl) => gotMsg = true;
                    var frame = new byte[1 + 4 + 1]; frame[0] = ClientOpcode.MessageData;
                    BinaryEncoding.WriteU32LE(frame, 1, 1); frame[5] = 1;
                    fake.SimulateBinary(1, frame);
                    Assert.True(!gotMsg, "Client disconnect cleans channel registry");
                }

        /// <summary>
                /// When a client advertises a topic, graph subscribers on other
                /// clients must receive a connectionGraphUpdate.
                /// </summary>
                [Fact]
                public void ConnectionGraphLinkedToClientPublish()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    fake.SimulateConnect(2);
                    fake.SimulateText(2, "{\"op\":\"subscribeConnectionGraph\"}");

                    // Client 1 advertises → graph should be updated for subscriber client 2
                    fake.SimulateConnect(1);
                    fake.SimulateText(1, "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/c/t\",\"encoding\":\"json\"}]}");

                    var updates = fake.SentTexts[2].Where(t => t.Contains("connectionGraphUpdate")).ToList();
                    Assert.True(updates.Count > 0, "Client advertise triggers graph update");
                }

        /// <summary>
                /// Fake transport for Phase 8 recording per-client SendText,
                /// SendBinary, BroadcastText, plus simulators for connect,
                /// disconnect, text, and binary events.
                /// </summary>
                private sealed class FakeTransport : IFoxgloveTransport
                {
                    public bool IsRunning => true;
                    public event Action<uint> OnClientConnected;
                    public event Action<uint> OnClientDisconnected;
                    public event Action<uint, string> OnTextReceived;
                    public event Action<uint, byte[]> OnBinaryReceived;
                    public Dictionary<uint, List<string>> SentTexts = new();
                    public List<string> BroadcastTexts = new();

                    public void Start(string host, int port) { }
                    public void Stop() { }
                    public void Dispose() { }
                    public void SendText(uint clientId, string json)
                    {
                        if (!SentTexts.ContainsKey(clientId)) SentTexts[clientId] = new();
                        SentTexts[clientId].Add(json);
                    }
                    public void SendBinary(uint clientId, byte[] data)
                    {
                        if (!SentBinaries.ContainsKey(clientId)) SentBinaries[clientId] = new();
                        SentBinaries[clientId].Add(data);
                    }
                    public void BroadcastText(string json) => BroadcastTexts.Add(json);
                    public void BroadcastBinary(byte[] data) { }
                    public Dictionary<uint, List<byte[]>> SentBinaries = new();
                    public void SimulateConnect(uint id) => OnClientConnected?.Invoke(id);
                    public void SimulateDisconnect(uint id) => OnClientDisconnected?.Invoke(id);
                    public void SimulateText(uint id, string json) => OnTextReceived?.Invoke(id, json);
                    public void SimulateBinary(uint id, byte[] data) => OnBinaryReceived?.Invoke(id, data);
                }
    }
}
