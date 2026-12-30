// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Client publish topic length and aggregate schema descriptor budget tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System;
using Foxglove;
using Google.Protobuf;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Protocol")]
    public sealed class ClientPublishBudgetTests
    {
        [Fact]
                public void ClientPublishHandler_RejectsOversizedTopicAndEnforcesAggregateDescriptorBudget()
                {
                    var logger = new ConsoleLogger();
                    var graph = new SessionGraphHandler(new NoOpTransport(), logger, () => null);
                    var routed = 0;
                    var handler = new SessionClientPublishHandler(
                        () => null,
                        new FixedClock(),
                        logger,
                        graph,
                        (_, _, _, _, _) => routed++);

                    var oversizedTopic = "/" + new string('t', SessionClientPublishHandler.MaxClientPublishedTopicBytes + 16);

                    // Oversized topic must be rejected and not route messages.
                    handler.Advertise(1, JsonConvert.SerializeObject(new Advertise
                    {
                        Channels = new List<AdvertiseChannel>
                        {
                            new AdvertiseChannel { Id = 1, Topic = oversizedTopic, Encoding = "json" }
                        }
                    }));
                    handler.RouteBinary(1, 1, new byte[] { 1 });
                    Assert.Equal(0, routed);

                    // Four 1-MiB schemas fit within the 4-MiB per-client budget, but a fifth must be rejected.
                    var oneMiBSchema = new string('a', 1024 * 1024 - 128);
                    for (uint chId = 1; chId <= 4; chId++)
                    {
                        handler.Advertise(1, JsonConvert.SerializeObject(new Advertise
                        {
                            Channels = new List<AdvertiseChannel>
                            {
                                new AdvertiseChannel
                                {
                                    Id = chId,
                                    Topic = "/t" + chId,
                                    Encoding = "json",
                                    Schema = oneMiBSchema
                                }
                            }
                        }));
                    }

                    handler.Advertise(1, JsonConvert.SerializeObject(new Advertise
                    {
                        Channels = new List<AdvertiseChannel>
                        {
                            new AdvertiseChannel
                            {
                                Id = 5,
                                Topic = "/t5",
                                Encoding = "json",
                                Schema = oneMiBSchema
                            }
                        }
                    }));
                    handler.RouteBinary(1, 5, new byte[] { 1 });
                    Assert.Equal(0, routed);

                    // Unadvertising channel 1 reclaims budget so channel 5 can now be admitted.
                    handler.Unadvertise(1, JsonConvert.SerializeObject(new Unadvertise
                    {
                        ChannelIds = new List<uint> { 1 }
                    }));
                    handler.Advertise(1, JsonConvert.SerializeObject(new Advertise
                    {
                        Channels = new List<AdvertiseChannel>
                        {
                            new AdvertiseChannel
                            {
                                Id = 5,
                                Topic = "/t5",
                                Encoding = "json",
                                Schema = oneMiBSchema
                            }
                        }
                    }));
                    handler.RouteBinary(1, 5, new byte[] { 1 });
                    Assert.Equal(1, routed);
                }

        private sealed class FixedClock : IFoxgloveClock
                {
                    public ulong NowNs => 1000UL;
                }

        private sealed class NoOpTransport : IFoxgloveTransport
                {
                    public bool IsRunning => false;
                    public int ClientCount => 0;
                    public event Action<uint> OnClientConnected { add { } remove { } }
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived { add { } remove { } }
                    public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
                    public void Start(string host, int port) { }
                    public void Stop() { }
                    public void SendText(uint clientId, string text) { }
                    public void SendBinary(uint clientId, byte[] data) { }
                    public void SendBinary(uint clientId, byte[] data, int offset, int count) { }
                    public void BroadcastText(string text) { }
                    public void BroadcastBinary(byte[] data) { }
                    public void BroadcastBinary(byte[] data, int offset, int count) { }
                    public void Dispose() { }
                }
    }
}
