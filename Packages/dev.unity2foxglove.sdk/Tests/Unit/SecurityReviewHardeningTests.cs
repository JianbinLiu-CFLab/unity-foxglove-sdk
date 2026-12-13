// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Behavioral regression tests for security review hardening (#2, #3, #4, #6, #7, #8, #9, #10).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Foxglove;
using Google.Protobuf;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Tests;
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

        [Fact]
        public void McapIndexedReader_BoundedRead_EnforcesRetainedPayloadBytesAcrossSortModes()
        {
            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms, new ConsoleLogger(), chunkSizeBytes: 512, leaveOpen: true))
            {
                recorder.AddChannel(1, "/p", "json", "p.Msg", "jsonschema", "{}");
                var payload = new byte[1024];
                for (uint i = 1; i <= 6; i++)
                    recorder.WriteMessage(1, i * 1000UL, payload);
                recorder.Close();
            }

            ms.Position = 0;
            using var reader = new McapIndexedReader(ms, leaveOpen: true);

            // Total file payload is 6144 B, but retaining 2 messages (2048 B) must succeed under a 2500 B budget.
            var desc = reader.ReadMessages(new McapReadOptions
            {
                Order = McapReadOrder.LogTimeDescending,
                MaxMessages = 2,
                MaxPayloadBytes = 2500
            });
            Assert.Equal(new[] { 6000UL, 5000UL }, desc.Select(m => m.LogTime).ToArray());

            var asc = reader.ReadMessages(new McapReadOptions
            {
                Order = McapReadOrder.LogTimeAscending,
                MaxMessages = 2,
                MaxPayloadBytes = 2500
            });
            Assert.Equal(new[] { 5000UL, 6000UL }, asc.Select(m => m.LogTime).ToArray());

            var fileOrder = reader.ReadMessages(new McapReadOptions
            {
                Order = McapReadOrder.FileOrder,
                MaxMessages = 2,
                MaxPayloadBytes = 2500
            });
            Assert.Equal(new[] { 1000UL, 2000UL }, fileOrder.Select(m => m.LogTime).ToArray());

            // Retaining 2 messages (2048 B) must fail under a 1500 B budget in all three sort orders.
            foreach (var order in new[] { McapReadOrder.FileOrder, McapReadOrder.LogTimeAscending, McapReadOrder.LogTimeDescending })
            {
                Assert.Throws<InvalidOperationException>(() => reader.ReadMessages(new McapReadOptions
                {
                    Order = order,
                    MaxMessages = 2,
                    MaxPayloadBytes = 1500
                }));
            }
        }

        [Fact]
        public void McapReplayEngine_History_EnforcesMaxHistoryPayloadBytesAcrossPathsAndClearsResult()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-hist-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(path))
                using (var recorder = new McapRecorder(fs, new ConsoleLogger(), chunkSizeBytes: 512))
                {
                    recorder.AddChannel(1, "/h", "json", "h.Msg", "jsonschema", "{}");
                    var payload = new byte[1024];
                    for (uint i = 1; i <= 5; i++)
                        recorder.WriteMessage(1, i * 1000UL, payload);
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                engine.MaxHistoryPayloadBytes = 2048;

                var result = new List<McapMessage>();
                Assert.Throws<InvalidOperationException>(() => engine.History(1000UL, 5000UL, result));
                Assert.Empty(result);

                Assert.Throws<InvalidOperationException>(() => engine.History(1000UL, 5000UL, result, maxMessages: 3));
                Assert.Empty(result);

                engine.History(1000UL, 5000UL, result, maxMessages: 2);
                Assert.Equal(new[] { 4000UL, 5000UL }, result.Select(m => m.LogTime).ToArray());
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ProtobufPayloadGuard_AcceptsRealisticSensorPayloadsAndNestedMcapMessages()
        {
            // Realistic JPEG-framed CompressedImage (SOI/APP0/JFIF/.../EOI).
            var imageBytes = new byte[256 * 1024];
            imageBytes[0] = 0xFF; imageBytes[1] = 0xD8; imageBytes[2] = 0xFF; imageBytes[3] = 0xE0;
            imageBytes[4] = 0x00; imageBytes[5] = 0x10;
            Encoding.ASCII.GetBytes("JFIF\0").CopyTo(imageBytes, 6);
            for (var i = 16; i < imageBytes.Length - 2; i++)
                imageBytes[i] = (byte)((i * 31 + 17) & 0xFF);
            imageBytes[imageBytes.Length - 2] = 0xFF; imageBytes[imageBytes.Length - 1] = 0xD9;

            var compressedImage = new CompressedImage
            {
                FrameId = "camera_rgb",
                Format = "jpeg",
                Data = ByteString.CopyFrom(imageBytes)
            };
            var rawImage = compressedImage.ToByteArray();
            ProtobufPayloadGuard.ValidatePayload(rawImage);
            var parsedImage = Assert.IsType<CompressedImage>(
                ReplayProtobufParser.Parse("Foxglove.CompressedImage", rawImage));
            Assert.Equal(imageBytes.Length, parsedImage.Data.Length);

            // Opaque binary bytes starting with valid protobuf tags followed by non-protobuf bytes
            // must not false-positive even under a tight element budget.
            var deceptiveBlob = new byte[1002];
            for (var i = 0; i < 1000; i += 2)
            {
                deceptiveBlob[i] = 0x08;
                deceptiveBlob[i + 1] = 0x01;
            }
            deceptiveBlob[1000] = 0xFF;
            deceptiveBlob[1001] = 0xFF;
            var deceptiveImage = new CompressedImage
            {
                FrameId = "camera_blob",
                Format = "jpeg",
                Data = ByteString.CopyFrom(deceptiveBlob)
            }.ToByteArray();
            ProtobufPayloadGuard.ValidatePayload(deceptiveImage, maxBytes: 4096, maxElements: 100);

            // Real IEEE-754 float32 XYZI PointCloud (8,192 points * 16 bytes = 128 KiB).
            var cloudBytes = new byte[8192 * 16];
            for (var pt = 0; pt < 8192; pt++)
            {
                var off = pt * 16;
                BitConverter.GetBytes(pt * 0.01f).CopyTo(cloudBytes, off);
                BitConverter.GetBytes((pt % 64) * 0.05f).CopyTo(cloudBytes, off + 4);
                BitConverter.GetBytes(1.5f).CopyTo(cloudBytes, off + 8);
                BitConverter.GetBytes(0.75f).CopyTo(cloudBytes, off + 12);
            }
            var pointCloud = new PointCloud
            {
                FrameId = "lidar_top",
                PointStride = 16,
                Pose = new Pose
                {
                    Position = new Vector3 { X = 1, Y = 2, Z = 3 },
                    Orientation = new Quaternion { W = 1 }
                },
                Data = ByteString.CopyFrom(cloudBytes)
            };
            pointCloud.Fields.Add(new PackedElementField { Name = "x", Offset = 0, Type = PackedElementField.Types.NumericType.Float32 });
            pointCloud.Fields.Add(new PackedElementField { Name = "y", Offset = 4, Type = PackedElementField.Types.NumericType.Float32 });
            pointCloud.Fields.Add(new PackedElementField { Name = "z", Offset = 8, Type = PackedElementField.Types.NumericType.Float32 });
            pointCloud.Fields.Add(new PackedElementField { Name = "intensity", Offset = 12, Type = PackedElementField.Types.NumericType.Float32 });

            var rawCloud = pointCloud.ToByteArray();
            ProtobufPayloadGuard.ValidatePayload(rawCloud);
            var parsedCloud = Assert.IsType<PointCloud>(
                ReplayProtobufParser.Parse("Foxglove.PointCloud", rawCloud));
            Assert.Equal(cloudBytes.Length, parsedCloud.Data.Length);
            Assert.Equal(4, parsedCloud.Fields.Count);

            // Complex nested SceneUpdate round-tripped through a real MCAP file.
            var scene = new SceneUpdate();
            var entity = new SceneEntity { Id = "robot-1", FrameId = "map" };
            entity.Metadata.Add(new Foxglove.KeyValuePair { Key = "source", Value = "replay" });
            entity.Cubes.Add(new CubePrimitive
            {
                Pose = new Pose
                {
                    Position = new Vector3 { X = 1, Y = 2, Z = 3 },
                    Orientation = new Quaternion { W = 1 }
                },
                Size = new Vector3 { X = 0.5, Y = 0.5, Z = 0.5 },
                Color = new Color { R = 0.2, G = 0.6, B = 0.9, A = 1.0 }
            });
            scene.Entities.Add(entity);

            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms, new ConsoleLogger(), leaveOpen: true))
            {
                recorder.AddChannel(1, "/scene", "protobuf", "foxglove.SceneUpdate", "protobuf", string.Empty);
                recorder.WriteMessage(1, 1000UL, scene.ToByteArray());
                recorder.Close();
            }
            ms.Position = 0;
            using var reader = new McapIndexedReader(ms, leaveOpen: true);
            var msg = Assert.Single(reader.ReadMessages());
            var parsedScene = Assert.IsType<SceneUpdate>(
                ReplayProtobufParser.Parse("Foxglove.SceneUpdate", msg.Data));
            Assert.Equal("robot-1", Assert.Single(parsedScene.Entities).Id);
        }

        [Fact]
        public void ProtobufPayloadGuard_AcceptsAllBundledSchemas()
        {
            var samples = FoxgloveProtoSampleFactory.CreateAll();
            Assert.NotEmpty(samples);

            foreach (var sample in samples)
            {
                var raw = sample.Message.ToByteArray();
                ProtobufPayloadGuard.ValidatePayload(raw);
                var parsed = Assert.IsAssignableFrom<IMessage>(
                    ReplayProtobufParser.Parse(sample.CatalogEntry.ClrType.FullName, raw));
                Assert.Equal(sample.Message, parsed);
            }
        }

        [Theory]
        [InlineData(4096)]
        [InlineData(8193)]
        public void ReplayHardCapPreservesEarlierRecordsBehindTheBurst(int burst)
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var writer = new McapRecorder(stream, new ConsoleLogger(), chunkSizeBytes: 1024 * 1024))
                {
                    writer.AddChannel(1, "/burst", "json", "b.Msg", "jsonschema", "{}");
                    for (var i = 1; i <= burst; i++)
                        writer.WriteMessage(1, 20UL, BitConverter.GetBytes(i));
                    writer.WriteMessage(1, 10UL, BitConverter.GetBytes(0));
                    writer.Close();
                }

                using var engine = new McapReplayEngine { MaxMessagesPerTick = 100 };
                engine.Load(path);
                foreach (var start in new[] { 0UL, 10UL, 20UL })
                {
                    engine.Seek(start);
                    engine.Play();
                    var ids = new List<int>();
                    for (var step = 0; step < 20 && engine.CurrentStatus != McapReplayEngine.Status.Ended; step++)
                    {
                        var batch = engine.Tick(20UL);
                        Assert.InRange(batch.Count, 0, 4096);
                        ids.AddRange(batch.Select(message => BitConverter.ToInt32(message.Data, 0)));
                    }
                    Assert.Equal(McapReplayEngine.Status.Ended, engine.CurrentStatus);
                    Assert.Equal(Enumerable.Range(0, burst + 1).Skip(start == 20UL ? 1 : 0), ids);
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void ReplayHardCapPreservesOverflowingEarlierBurstsAndCrossChunkOverlap()
        {
            // 1. Multiple large unordered bursts ([t=20 x5000, t=10 x5000, t=5 x1]) in one chunk.
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-multi-unordered-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var writer = new McapRecorder(stream, new ConsoleLogger(), chunkSizeBytes: 1024 * 1024))
                {
                    writer.AddChannel(1, "/burst", "json", "b.Msg", "jsonschema", "{}");
                    for (var i = 0; i < 5000; i++)
                        writer.WriteMessage(1, 20UL, BitConverter.GetBytes(20000 + i));
                    for (var i = 0; i < 5000; i++)
                        writer.WriteMessage(1, 10UL, BitConverter.GetBytes(10000 + i));
                    writer.WriteMessage(1, 5UL, BitConverter.GetBytes(5000));
                    writer.Close();
                }

                using var engine = new McapReplayEngine { MaxMessagesPerTick = 100 };
                engine.Load(path);
                engine.Play();
                var times = new List<ulong>(10001);
                var ids = new HashSet<int>();
                for (var step = 0; step < 30 && engine.CurrentStatus != McapReplayEngine.Status.Ended; step++)
                {
                    var batch = engine.Tick(30UL);
                    Assert.InRange(batch.Count, 0, 4096);
                    foreach (var m in batch)
                    {
                        if (times.Count > 0)
                            Assert.True(m.LogTime >= times[times.Count - 1], "Monotonic log time violated.");
                        times.Add(m.LogTime);
                        Assert.True(ids.Add(BitConverter.ToInt32(m.Data, 0)), "Duplicate message emitted.");
                    }
                }
                Assert.Equal(McapReplayEngine.Status.Ended, engine.CurrentStatus);
                Assert.Equal(10001, ids.Count);
                Assert.Equal(5UL, times[0]);
                Assert.Equal(10UL, times[1]);
                Assert.Equal(10UL, times[5000]);
                Assert.Equal(20UL, times[5001]);
                Assert.Equal(20UL, times[10000]);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }

            // 2. Overlapping chunks: Chunk 0 has [t=10, t=20 x4096], Chunk 1 has [t=15, t=25].
            var overlapPath = Path.Combine(Path.GetTempPath(), "u2f-sec-overlap-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = File.Create(overlapPath))
                using (var writer = new McapRecorder(stream, new ConsoleLogger(), chunkSizeBytes: 140 * 1024))
                {
                    writer.AddChannel(1, "/overlap", "json", "o.Msg", "jsonschema", "{}");
                    writer.WriteMessage(1, 10UL, BitConverter.GetBytes(0));
                    for (var i = 1; i <= 4096; i++)
                        writer.WriteMessage(1, 20UL, BitConverter.GetBytes(i));
                    writer.WriteMessage(1, 15UL, BitConverter.GetBytes(9000));
                    writer.WriteMessage(1, 25UL, BitConverter.GetBytes(9001));
                    writer.Close();
                }

                using var engine = new McapReplayEngine { MaxMessagesPerTick = 100 };
                engine.Load(overlapPath);
                engine.Play();
                var emitted = new List<McapMessage>(4099);
                for (var step = 0; step < 20 && engine.CurrentStatus != McapReplayEngine.Status.Ended; step++)
                {
                    var batch = engine.Tick(30UL);
                    Assert.InRange(batch.Count, 0, 4096);
                    emitted.AddRange(batch);
                }
                Assert.Equal(McapReplayEngine.Status.Ended, engine.CurrentStatus);
                Assert.Equal(4099, emitted.Count);
                Assert.Equal(10UL, emitted[0].LogTime);
                Assert.Equal(15UL, emitted[1].LogTime);
                Assert.Equal(9000, BitConverter.ToInt32(emitted[1].Data, 0));
                Assert.Equal(20UL, emitted[2].LogTime);
                Assert.Equal(25UL, emitted[4098].LogTime);
            }
            finally
            {
                if (File.Exists(overlapPath))
                    File.Delete(overlapPath);
            }
        }

        [Fact]
        public void RemoteMcapHttpOptions_BuildAllowedOriginsPolicyKey_DetectsOriginPolicyChanges()
        {
            var hostedOnly = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, null);
            var none = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(false, null);
            var withCustom = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, new[] { "https://a.example", "https://b.example" });
            var reordered = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, new[] { " https://B.example ", "https://a.example" });
            var removed = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, new[] { "https://a.example" });

            Assert.NotEqual(hostedOnly, none);
            Assert.NotEqual(hostedOnly, withCustom);
            Assert.Equal(withCustom, reordered, StringComparer.OrdinalIgnoreCase);
            Assert.NotEqual(withCustom, removed);
        }

        [Fact]
        public void McapReplayEngine_MultiTickEqualTimestampHardCap_PreservesAllMessagesOrderAndSeek()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-replay-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(path))
                using (var recorder = new McapRecorder(fs, new ConsoleLogger(), chunkSizeBytes: 64 * 1024))
                {
                    recorder.AddChannel(1, "/burst", "json", "b.Msg", "jsonschema", "{}");
                    recorder.WriteMessage(1, 1_000_000UL, BitConverter.GetBytes(0));
                    for (var i = 1; i <= 5000; i++)
                        recorder.WriteMessage(1, 2_000_000UL, BitConverter.GetBytes(i));
                    recorder.WriteMessage(1, 3_000_000UL, BitConverter.GetBytes(5001));
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                engine.MaxMessagesPerTick = 100;
                var hardCap = McapReplayTickThrottler.HardMessageCap(100);
                engine.Play();

                var emittedIds = new List<int>(5002);
                var maxBatch = 0;
                ulong lastTime = 0;
                for (var step = 0; step < 20 && emittedIds.Count < 5002; step++)
                {
                    var batch = engine.Tick(5_000_000UL);
                    Assert.True(batch.Count <= hardCap, $"Tick emitted {batch.Count} > HardMessageCap {hardCap}.");
                    maxBatch = Math.Max(maxBatch, batch.Count);
                    foreach (var msg in batch)
                    {
                        Assert.True(msg.LogTime >= lastTime);
                        lastTime = msg.LogTime;
                        emittedIds.Add(BitConverter.ToInt32(msg.Data, 0));
                    }
                }

                Assert.Equal(hardCap, maxBatch);
                Assert.Equal(5002, emittedIds.Count);
                Assert.Equal(Enumerable.Range(0, 5002).ToArray(), emittedIds.ToArray());

                // Verify Pause/Seek/Play resumes cleanly from the equal-timestamp group.
                engine.Pause();
                engine.Seek(2_000_000UL);
                Assert.Empty(engine.Tick(5_000_000UL));
                engine.Play();
                var afterSeek = new List<int>();
                for (var step = 0; step < 20 && afterSeek.Count < 5001; step++)
                {
                    foreach (var msg in engine.Tick(5_000_000UL))
                        afterSeek.Add(BitConverter.ToInt32(msg.Data, 0));
                }
                Assert.Equal(Enumerable.Range(1, 5001).ToArray(), afterSeek.ToArray());
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public async Task RemoteMcapHttpServer_CorsAndTokenPrecedenceMatrix()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-cors-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(path))
                using (var recorder = new McapRecorder(fs, new ConsoleLogger()))
                {
                    recorder.AddChannel(1, "/x", "json", "x.Msg", "jsonschema", "{}");
                    recorder.WriteMessage(1, 1000UL, Encoding.UTF8.GetBytes("{}"));
                    recorder.Close();
                }

                // 1. Tokenless + allowlist + RequireTrustedOriginWhenTokenless=true.
                var port1 = GetFreeLoopbackPort();
                using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    Port = port1,
                    McapPath = path,
                    SourceId = "sec-cors",
                    RequiredBearerToken = string.Empty,
                    AllowedBrowserOrigins = new[] { "https://app.foxglove.dev" },
                    RequireTrustedOriginWhenTokenless = true
                }))
                using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                {
                    using var allowedReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                    allowedReq.Headers.Add("Origin", "https://app.foxglove.dev");
                    using var allowedResp = await client.SendAsync(allowedReq);
                    Assert.Equal(HttpStatusCode.OK, allowedResp.StatusCode);
                    Assert.Equal("https://app.foxglove.dev", allowedResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

                    using var preflightReq = new HttpRequestMessage(HttpMethod.Options, "/v1/files/sec-cors.mcap");
                    preflightReq.Headers.Add("Origin", "https://app.foxglove.dev");
                    using var preflightResp = await client.SendAsync(preflightReq);
                    Assert.Equal(HttpStatusCode.NoContent, preflightResp.StatusCode);
                    Assert.Equal("https://app.foxglove.dev", preflightResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

                    using var deniedReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                    deniedReq.Headers.Add("Origin", "https://evil.example");
                    using var deniedResp = await client.SendAsync(deniedReq);
                    Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);
                    Assert.False(deniedResp.Headers.Contains("Access-Control-Allow-Origin"));
                }

                // 2. Bearer token takes precedence for auth; CORS headers still honor AllowedBrowserOrigins.
                var port2 = GetFreeLoopbackPort();
                using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    Port = port2,
                    McapPath = path,
                    SourceId = "sec-cors",
                    RequiredBearerToken = "secret-token",
                    AllowedBrowserOrigins = new[] { "https://app.foxglove.dev" },
                    RequireTrustedOriginWhenTokenless = true
                }))
                using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                {
                    using var noTokenResp = await client.GetAsync("/v1/files/sec-cors.mcap");
                    Assert.Equal(HttpStatusCode.Unauthorized, noTokenResp.StatusCode);

                    using var okReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                    okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
                    okReq.Headers.Add("Origin", "https://app.foxglove.dev");
                    using var okResp = await client.SendAsync(okReq);
                    Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
                    Assert.Equal("https://app.foxglove.dev", okResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

                    using var otherOriginReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                    otherOriginReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
                    otherOriginReq.Headers.Add("Origin", "https://other.example");
                    using var otherOriginResp = await client.SendAsync(otherOriginReq);
                    Assert.Equal(HttpStatusCode.Forbidden, otherOriginResp.StatusCode);
                    Assert.False(otherOriginResp.Headers.Contains("Access-Control-Allow-Origin"));
                }

                // 3. Explicit empty AllowedBrowserOrigins denies all browser origins even when RequireTrustedOriginWhenTokenless=false.
                var port3 = GetFreeLoopbackPort();
                using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    Port = port3,
                    McapPath = path,
                    SourceId = "sec-cors",
                    RequiredBearerToken = string.Empty,
                    AllowedBrowserOrigins = Array.Empty<string>(),
                    RequireTrustedOriginWhenTokenless = false
                }))
                using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                    req.Headers.Add("Origin", "https://app.foxglove.dev");
                    using var resp = await client.SendAsync(req);
                    Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                    Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));

                    using var localResp = await client.GetAsync("/v1/files/sec-cors.mcap");
                    Assert.Equal(HttpStatusCode.OK, localResp.StatusCode);
                }

                // 4. Null AllowedBrowserOrigins with RequireTrustedOriginWhenTokenless=false preserves legacy loopback wildcard CORS.
                var port4 = GetFreeLoopbackPort();
                using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    Port = port4,
                    McapPath = path,
                    SourceId = "sec-cors",
                    RequiredBearerToken = string.Empty,
                    AllowedBrowserOrigins = null,
                    RequireTrustedOriginWhenTokenless = false
                }))
                using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                    req.Headers.Add("Origin", "https://any.example");
                    using var resp = await client.SendAsync(req);
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    Assert.Equal("*", resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
                }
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
