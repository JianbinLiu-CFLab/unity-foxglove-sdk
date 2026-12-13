// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Behavioral regression tests for security review hardening (#2, #3, #4, #6, #7, #8, #9, #10).

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit
{
    public sealed class SecurityReviewHardeningTests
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

        [Fact]
        public void McapRecordDecoder_IndexedAddSchemaAndChannel_HandlesLargeInventoryAndDetectsConflicts()
        {
            var schemas = new List<McapSchema>();
            var schemasById = new Dictionary<ushort, McapSchema>();
            var channels = new List<McapChannel>();
            var channelsById = new Dictionary<ushort, McapChannel>();

            for (ushort id = 1; id <= 10000; id++)
            {
                McapRecordDecoder.AddSchema(schemas, schemasById, new McapSchema
                {
                    Id = id,
                    Name = "s" + id,
                    Encoding = "jsonschema",
                    Data = Array.Empty<byte>()
                });
                McapRecordDecoder.AddChannel(channels, channelsById, new McapChannel
                {
                    Id = id,
                    SchemaId = id,
                    Topic = "/topic/" + id,
                    MessageEncoding = "json"
                });
            }

            Assert.Equal(10000, schemas.Count);
            Assert.Equal(10000, channels.Count);

            Assert.Throws<InvalidDataException>(() => McapRecordDecoder.AddSchema(schemas, schemasById, new McapSchema
            {
                Id = 1,
                Name = "conflicting",
                Encoding = "jsonschema",
                Data = Array.Empty<byte>()
            }));
            Assert.Throws<InvalidDataException>(() => McapRecordDecoder.AddChannel(channels, channelsById, new McapChannel
            {
                Id = 1,
                SchemaId = 1,
                Topic = "/conflicting",
                MessageEncoding = "json"
            }));
        }

        [Fact]
        public void McapStreamingReader_EnforcesSummaryIndexRecordLimit()
        {
            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms, new ConsoleLogger(), chunkSizeBytes: 64, leaveOpen: true))
            {
                recorder.AddChannel(1, "/s", "json", "s.Msg", "jsonschema", "{}");
                var payload = new byte[48];
                for (uint i = 1; i <= 5; i++)
                    recorder.WriteMessage(1, i * 1000UL, payload);
                recorder.Close();
            }

            ms.Position = 0;
            var limits = new McapSequentialReadLimits
            {
                MaxSummaryIndexRecords = 1
            };
            using var reader = new McapStreamingReader(ms, leaveOpen: true, sequentialReadLimits: limits);
            Assert.Throws<InvalidOperationException>(() => reader.Read());
        }

        [Fact]
        public void McapReplayEngine_Snapshot_BuffersAtMostOneChunkConcurrently()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-snap-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(path))
                using (var recorder = new McapRecorder(fs, new ConsoleLogger(), chunkSizeBytes: 64))
                {
                    recorder.AddChannel(1, "/a", "json", "a.Msg", "jsonschema", "{}");
                    recorder.AddChannel(2, "/b", "json", "b.Msg", "jsonschema", "{}");
                    recorder.AddChannel(3, "/c", "json", "c.Msg", "jsonschema", "{}");
                    var payload = new byte[48];
                    recorder.WriteMessage(1, 1000UL, payload);
                    recorder.WriteMessage(2, 2000UL, payload);
                    recorder.WriteMessage(3, 3000UL, payload);
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                var snapshot = new List<McapMessage>();
                engine.Snapshot(3000UL, snapshot);
                Assert.Equal(3, snapshot.Count);
                Assert.True(engine.LastSnapshotMetrics.PeakBufferedChunkCount <= 1);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ProtobufPayloadGuard_RejectsOversizedPayloadAndRepeatedElementBomb()
        {
            var oversized = new byte[1024];
            Assert.Throws<InvalidDataException>(() =>
                ProtobufPayloadGuard.ValidatePayload(oversized, maxBytes: 512, maxElements: 100));

            // 500 empty length-delimited repeated elements (tag 0x0A, length 0x00) in 1000 bytes.
            var bomb = new byte[1000];
            for (var i = 0; i < bomb.Length; i += 2)
            {
                bomb[i] = 0x0A;
                bomb[i + 1] = 0x00;
            }

            Assert.Throws<InvalidDataException>(() =>
                ProtobufPayloadGuard.ValidatePayload(bomb, maxBytes: 4096, maxElements: 100));
        }

        [Fact]
        public void McapIndexedReader_ReadMessages_EnforcesMaxPayloadBytes()
        {
            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms, new ConsoleLogger(), chunkSizeBytes: 512, leaveOpen: true))
            {
                recorder.AddChannel(1, "/p", "json", "p.Msg", "jsonschema", "{}");
                var payload = new byte[1024];
                for (uint i = 1; i <= 4; i++)
                    recorder.WriteMessage(1, i * 1000UL, payload);
                recorder.Close();
            }

            ms.Position = 0;
            using var reader = new McapIndexedReader(ms, leaveOpen: true);
            var options = new McapReadOptions { MaxPayloadBytes = 2048 };
            Assert.Throws<InvalidOperationException>(() => reader.ReadMessages(options));
        }

        [Fact]
        public void McapReplayTickThrottler_EnforcesHardCapOnEqualTimestampGroup()
        {
            var messages = new List<McapMessage>(5000);
            for (var i = 0; i < 5000; i++)
            {
                messages.Add(new McapMessage
                {
                    ChannelId = 1,
                    Sequence = (uint)i,
                    LogTime = 1000UL,
                    PublishTime = 1000UL,
                    Data = Array.Empty<byte>()
                });
            }

            var taken = McapReplayTickThrottler.CountPrefixPreservingLogTimeGroup(messages, maxMessagesPerTick: 100);
            Assert.Equal(McapReplayTickThrottler.HardMessageCap(100), taken);
            Assert.True(taken < messages.Count);
        }

        [Fact]
        public async Task RemoteMcapHttpServer_TokenlessDirectFile_RejectsUntrustedBrowserOrigin()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-http-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(path))
                using (var recorder = new McapRecorder(fs, new ConsoleLogger()))
                {
                    recorder.AddChannel(1, "/x", "json", "x.Msg", "jsonschema", "{}");
                    recorder.WriteMessage(1, 1000UL, Encoding.UTF8.GetBytes("{}"));
                    recorder.Close();
                }

                var port = GetFreeLoopbackPort();
                using var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    Port = port,
                    McapPath = path,
                    SourceId = "sec-test",
                    RequiredBearerToken = string.Empty,
                    RequireTrustedOriginWhenTokenless = true
                });

                using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
                {
                    BaseAddress = new Uri(server.BaseUrl),
                    Timeout = TimeSpan.FromSeconds(10)
                };

                using var evilReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-test.mcap");
                evilReq.Headers.Add("Origin", "https://evil.example");
                using var evilResp = await client.SendAsync(evilReq);
                Assert.Equal(HttpStatusCode.Forbidden, evilResp.StatusCode);
                Assert.False(evilResp.Headers.Contains("Access-Control-Allow-Origin"));

                using var localResp = await client.GetAsync("/v1/files/sec-test.mcap");
                Assert.Equal(HttpStatusCode.OK, localResp.StatusCode);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        private static int GetFreeLoopbackPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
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
