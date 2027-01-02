// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Verifies all four single-output modes and all-four-enabled mode with official mcap/rerun readback.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Terun.Recorder.Tests
{
    public sealed class RecorderOutputCombinationsTests
    {
        private const long BaseTimeNs = 1_700_000_000_000_000_000L;

        [Fact]
        public async Task SingleOutputFoxgloveWsPublishesHostMetrics()
        {
            var options = new RecorderOptions
            {
                EnableFoxgloveWs = true,
                FoxgloveHost = "127.0.0.1",
                FoxglovePort = 0,
                EnableHostMetrics = true,
                HostMetricsInterval = TimeSpan.FromMilliseconds(100),
            };

            using var host = new RecorderHost(options);
            host.Start();
            var port = Assert.IsType<int>(host.FoxgloveBoundPort);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var ws = new ClientWebSocket();
            ws.Options.AddSubProtocol(Subprotocol.SdkV1);
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);

            var channels = new Dictionary<uint, string>();
            while (!channels.ContainsValue("/host/disk_used_ratio"))
            {
                var text = await ReceiveTextAsync(ws, cts.Token);
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("op", out var op) && op.GetString() == "advertise")
                {
                    foreach (var ch in doc.RootElement.GetProperty("channels").EnumerateArray())
                        channels[ch.GetProperty("id").GetUInt32()] = ch.GetProperty("topic").GetString();
                }
            }

            var targetTopic = channels.ContainsValue("/host/cpu_percent") ? "/host/cpu_percent" : "/host/disk_used_ratio";
            var metricChannel = channels.First(kv => kv.Value == targetTopic).Key;
            await SendTextAsync(ws, $"{{\"op\":\"subscribe\",\"subscriptions\":[{{\"id\":1,\"channelId\":{metricChannel}}}]}}", cts.Token);
            await SendTextAsync(ws, "{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"sync\"}", cts.Token);

            var gotMetric = false;
            while (!gotMetric)
            {
                var frame = await ReceiveAnyAsync(ws, cts.Token);
                if (frame.Type == WebSocketMessageType.Binary
                    && BinaryEncoding.TryDecodeServerMessageData(frame.Bytes, out var subId, out var logTimeNs, out _))
                {
                    Assert.Equal(1u, subId);
                    Assert.True(logTimeNs > 0);
                    gotMetric = true;
                }
            }

            if (ws.State == WebSocketState.Open)
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
            host.Stop();

            var stats = host.GetStatsSnapshot().ToDictionary(s => s.Name);
            Assert.True(stats["foxglove-ws"].Enabled && stats["foxglove-ws"].Written > 0);
            Assert.False(stats["mcap"].Enabled);
            Assert.False(stats["rerun-live"].Enabled);
            Assert.False(stats["rerun-rrd"].Enabled);
        }

        [OfficialMcapFact]
        public async Task SingleOutputMcapRecordsHostMetricsWithSharedTimestampPerTick()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-mcap-only-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableHostMetrics = true,
                    HostMetricsInterval = TimeSpan.FromMilliseconds(50),
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "mcaponly" },
                };

                using var host = new RecorderHost(options);
                host.Start();
                await WaitUntilAsync(() => host.GetStatsSnapshot().Single(s => s.Name == "mcap").Written >= 12, TimeSpan.FromSeconds(5));
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.Single(host.CompletedMcapFiles);
                var dump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                using var doc = JsonDocument.Parse(dump);
                var rows = doc.RootElement.EnumerateArray().ToArray();
                var topics = rows.Select(e => e.GetProperty("topic").GetString()).ToHashSet(StringComparer.Ordinal);
                Assert.True(topics.Contains("/host/cpu_percent") || topics.Contains("/process/cpu_percent"));
                Assert.True(topics.Contains("/host/memory_used_bytes") || topics.Contains("/process/memory_working_set_bytes"));
                Assert.Contains("/host/disk_used_ratio", topics);
                Assert.Contains("/host/heartbeat", topics);

                // Every host-metrics tick emits 6 metrics with one shared timestamp.
                var firstTickTs = rows[0].GetProperty("logTimeNs").GetString();
                Assert.Equal(6, rows.Count(r => r.GetProperty("logTimeNs").GetString() == firstTickTs));
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [OfficialRerunFact]
        public async Task SingleOutputRerunRrdRecordsHostMetricsAndPassesVerify()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-rrd-only-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableRerunRrd = true,
                    EnableHostMetrics = true,
                    HostMetricsInterval = TimeSpan.FromMilliseconds(50),
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "rrdonly" },
                };

                using var host = new RecorderHost(options);
                host.Start();
                await WaitUntilAsync(() => host.GetStatsSnapshot().Single(s => s.Name == "rerun-rrd").Written >= 12, TimeSpan.FromSeconds(5));
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.Single(host.CompletedRrdFiles);
                await OfficialTools.VerifyRrdAsync(host.CompletedRrdFiles[0]);

                var dump = await OfficialTools.DumpRrdJsonAsync(host.CompletedRrdFiles);
                using var doc = JsonDocument.Parse(dump);
                var entities = doc.RootElement.EnumerateArray().Select(e => e.GetProperty("entity").GetString()).ToHashSet(StringComparer.Ordinal);
                Assert.True(entities.Contains("/host/cpu_percent") || entities.Contains("/process/cpu_percent"));
                Assert.True(entities.Contains("/host/memory_used_bytes") || entities.Contains("/process/memory_working_set_bytes"));
                Assert.Contains("/host/heartbeat", entities);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [OfficialRerunFact]
        public async Task SingleOutputRerunLiveStreamsAllV1TypesWithExactValuesAndTimestamps()
        {
            const string appId = "terun_rec_live_only";
            using var server = await OfficialTools.StartRerunGrpcServerAsync();
            var options = new RecorderOptions
            {
                EnableRerunLive = true,
                EnableHostMetrics = false,
                RerunApplicationId = appId,
                RerunGrpcEndpoint = server.Url,
                RerunWriteViewCoordinates = false,
            };

            using (var host = new RecorderHost(options))
            {
                host.Start();
                await OfficialTools.WaitForLiveConnectedAsync(host, TimeSpan.FromSeconds(10));
                host.Emit(RecorderSample.CreateScalar("/live/temp", 21.5, BaseTimeNs));
                host.Emit(RecorderSample.CreateBoolean("/live/flag", true, BaseTimeNs + 1_000_000L));
                host.Emit(RecorderSample.CreateText("/live/log", "live-ok", "WARN", BaseTimeNs + 2_000_000L));
                host.Emit(RecorderSample.CreatePose("/live/pose", 1f, 2f, -3f, 0.1f, -0.2f, 0.3f, 0.927f, BaseTimeNs + 3_000_000L));
                host.Stop();

                var stats = host.GetStatsSnapshot().ToDictionary(s => s.Name);
                Assert.Equal(4, stats["rerun-live"].Written);
                Assert.Equal(0, stats["rerun-live"].Dropped);
                Assert.Equal(0, stats["rerun-live"].Errors);
            }

            var rows = await OfficialTools.ReadLiveRerunRowsAsync(server.Port, appId, expectedRows: 4);
            Assert.Equal(4, rows.Count);
            Assert.Contains(rows, r => r.Entity == "/live/temp" && r.SourceTimeNs == BaseTimeNs && r.Scalar == 21.5);
            Assert.Contains(rows, r => r.Entity == "/live/flag" && r.SourceTimeNs == BaseTimeNs + 1_000_000L && r.Scalar == 1.0);
            Assert.Contains(rows, r => r.Entity == "/live/log" && r.SourceTimeNs == BaseTimeNs + 2_000_000L && r.Text == "live-ok" && r.Level == "WARN");

            var poseRow = Assert.Single(rows, r => r.Entity == "/live/pose");
            Assert.Equal(BaseTimeNs + 3_000_000L, poseRow.SourceTimeNs);
            Assert.NotNull(poseRow.Translation);
            Assert.Equal(1f, poseRow.Translation[0], precision: 5);
            Assert.Equal(2f, poseRow.Translation[1], precision: 5);
            Assert.Equal(-3f, poseRow.Translation[2], precision: 5);
            Assert.NotNull(poseRow.Quaternion);
            Assert.Equal(0.1f, poseRow.Quaternion[0], precision: 5);
            Assert.Equal(-0.2f, poseRow.Quaternion[1], precision: 5);
            Assert.Equal(0.3f, poseRow.Quaternion[2], precision: 5);
            Assert.Equal(0.927f, poseRow.Quaternion[3], precision: 5);
        }

        [OfficialDualFact]
        public async Task AllFourOutputsShareTimestampsTranslateClientInboundAndWarnOnce()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-all-four-");
            var warnings = new ConcurrentQueue<string>();
            const string appId = "terun_rec_all_four";
            const long fixedClock = BaseTimeNs + 50_000_000L;

            try
            {
                using var server = await OfficialTools.StartRerunGrpcServerAsync();
                var options = new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    EnableMcap = true,
                    EnableRerunLive = true,
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    FoxgloveHost = "127.0.0.1",
                    FoxglovePort = 0,
                    RerunApplicationId = appId,
                    RerunGrpcEndpoint = server.Url,
                    RerunWriteViewCoordinates = false,
                    ClockNs = () => fixedClock,
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "allfour" },
                };

                ulong wsTimestamp = 0;
                double wsValue = 0;
                using (var host = new RecorderHost(options, logWarning: warnings.Enqueue))
                {
                    host.Start();
                    await OfficialTools.WaitForLiveConnectedAsync(host, TimeSpan.FromSeconds(10));
                    var port = Assert.IsType<int>(host.FoxgloveBoundPort);

                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    using var ws = new ClientWebSocket();
                    ws.Options.AddSubProtocol(Subprotocol.SdkV1);
                    await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);

                    host.Emit(RecorderSample.CreateScalar("/dual/shared", 9.75, BaseTimeNs));

                    var channels = new Dictionary<uint, string>();
                    while (!channels.ContainsValue("/dual/shared"))
                    {
                        var text = await ReceiveTextAsync(ws, cts.Token);
                        using var doc = JsonDocument.Parse(text);
                        if (doc.RootElement.TryGetProperty("op", out var op) && op.GetString() == "advertise")
                        {
                            foreach (var ch in doc.RootElement.GetProperty("channels").EnumerateArray())
                                channels[ch.GetProperty("id").GetUInt32()] = ch.GetProperty("topic").GetString();
                        }
                    }

                    var sharedCh = channels.First(kv => kv.Value == "/dual/shared").Key;
                    await SendTextAsync(ws, $"{{\"op\":\"subscribe\",\"subscriptions\":[{{\"id\":7,\"channelId\":{sharedCh}}}]}}", cts.Token);
                    await SyncParametersAsync(ws, "sync-dual", cts.Token);

                    // Emit second sample after subscription so WS, MCAP, RRD, and Rerun Live all receive exact same timestamp.
                    host.Emit(RecorderSample.CreateScalar("/dual/shared", 12.25, BaseTimeNs + 5_000_000L));
                    while (wsTimestamp == 0)
                    {
                        var msg = await ReceiveAnyAsync(ws, cts.Token);
                        if (msg.Type == WebSocketMessageType.Binary
                            && BinaryEncoding.TryDecodeServerMessageData(msg.Bytes, out var subId, out var ts, out var payload)
                            && subId == 7u)
                        {
                            wsTimestamp = ts;
                            using var pDoc = JsonDocument.Parse(payload);
                            wsValue = pDoc.RootElement.GetProperty("value").GetDouble();
                        }
                    }

                    // Send unsupported messages BEFORE the final supported pose so ReadLiveRerunRowsAsync would observe any leak.
                    await SendTextAsync(
                        ws,
                        "{\"op\":\"advertise\",\"channels\":[" +
                        "{\"id\":10,\"topic\":\"/in/scalar\",\"encoding\":\"json\",\"schemaName\":\"custom.Scalar\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}," +
                        "{\"id\":11,\"topic\":\"/in/text\",\"encoding\":\"json\",\"schemaName\":\"custom.Text\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}," +
                        "{\"id\":12,\"topic\":\"/in/pose\",\"encoding\":\"json\",\"schemaName\":\"custom.Pose\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}," +
                        "{\"id\":13,\"topic\":\"/in/unsupported\",\"encoding\":\"json\",\"schemaName\":\"custom.Nested\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}" +
                        "]}",
                        cts.Token);

                    await SendClientBinaryAsync(ws, 10u, "{\"value\":55.5}", cts.Token);
                    await SendClientBinaryAsync(ws, 11u, "{\"text\":\"from-client\",\"level\":\"WARN\"}", cts.Token);
                    await SendClientBinaryAsync(ws, 13u, "{\"nested\":{\"a\":1}}", cts.Token);
                    await SendClientBinaryAsync(ws, 13u, "{\"nested\":{\"a\":2}}", cts.Token);
                    await SendClientBinaryAsync(ws, 12u, "{\"translation\":{\"x\":1,\"y\":2,\"z\":-3},\"rotation\":{\"x\":0.1,\"y\":-0.2,\"z\":0.3,\"w\":0.927}}", cts.Token);

                    // Deterministic sequential-socket barrier guarantees all 5 binary frames were processed before Stop().
                    await SyncParametersAsync(ws, "sync-inbound-done", cts.Token);

                    if (ws.State == WebSocketState.Open)
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
                    host.Stop();

                    Assert.Equal((ulong)(BaseTimeNs + 5_000_000L), wsTimestamp);
                    Assert.Equal(12.25, wsValue);
                    Assert.False(host.HasFatalFault);

                    var stats = host.GetStatsSnapshot().ToDictionary(s => s.Name);
                    Assert.Equal(2, stats["foxglove-ws"].Queued);
                    Assert.Equal(2, stats["foxglove-ws"].Written);
                    Assert.Equal(7, stats["mcap"].Written);
                    Assert.Equal(5, stats["rerun-rrd"].Written);
                    Assert.Equal(5, stats["rerun-live"].Written);
                    Assert.Equal(0, stats["rerun-live"].Dropped);
                    Assert.Single(warnings, w => w.Contains("/in/unsupported", StringComparison.Ordinal));

                    // Verify MCAP contains all 7 messages, client timestamps, and preserved client schemas.
                    var mcapDump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                    using (var mcapDoc = JsonDocument.Parse(mcapDump))
                    {
                        var rows = mcapDoc.RootElement.EnumerateArray().ToArray();
                        Assert.Equal(7, rows.Length);
                        Assert.Contains(rows, r => r.GetProperty("topic").GetString() == "/dual/shared"
                                                   && r.GetProperty("logTimeNs").GetString() == (BaseTimeNs + 5_000_000L).ToString());
                        Assert.Contains(rows, r => r.GetProperty("topic").GetString() == "/in/scalar"
                                                   && r.GetProperty("schemaName").GetString() == "custom.Scalar"
                                                   && r.GetProperty("logTimeNs").GetString() == fixedClock.ToString());
                        Assert.Contains(rows, r => r.GetProperty("topic").GetString() == "/in/pose"
                                                   && r.GetProperty("schemaName").GetString() == "custom.Pose"
                                                   && r.GetProperty("logTimeNs").GetString() == fixedClock.ToString());
                        Assert.Equal(2, rows.Count(r => r.GetProperty("topic").GetString() == "/in/unsupported"
                                                        && r.GetProperty("schemaName").GetString() == "custom.Nested"
                                                        && r.GetProperty("logTimeNs").GetString() == fixedClock.ToString()));
                    }

                    // Verify RRD contains 5 translated rows with exact fixedClock timestamps and excludes /in/unsupported.
                    await OfficialTools.VerifyRrdAsync(host.CompletedRrdFiles[0]);
                    var rrdDump = await OfficialTools.DumpRrdJsonAsync(host.CompletedRrdFiles);
                    using (var rrdDoc = JsonDocument.Parse(rrdDump))
                    {
                        var rows = rrdDoc.RootElement.EnumerateArray().ToArray();
                        Assert.Equal(5, rows.Length);
                        Assert.DoesNotContain(rows, r => r.GetProperty("entity").GetString() == "/in/unsupported");
                        Assert.Contains(rows, r => r.GetProperty("entity").GetString() == "/dual/shared"
                                                   && r.GetProperty("sourceTimeNs").GetString() == (BaseTimeNs + 5_000_000L).ToString());
                        Assert.Contains(rows, r => r.GetProperty("entity").GetString() == "/in/scalar"
                                                   && r.GetProperty("sourceTimeNs").GetString() == fixedClock.ToString()
                                                   && r.GetProperty("components").GetProperty("Scalars:scalars")[0].GetDouble() == 55.5);
                        Assert.Contains(rows, r => r.GetProperty("entity").GetString() == "/in/text"
                                                   && r.GetProperty("sourceTimeNs").GetString() == fixedClock.ToString()
                                                   && r.GetProperty("components").GetProperty("TextLog:text")[0].GetString() == "from-client"
                                                   && r.GetProperty("components").GetProperty("TextLog:level")[0].GetString() == "WARN");
                        Assert.Contains(rows, r => r.GetProperty("entity").GetString() == "/in/pose"
                                                   && r.GetProperty("sourceTimeNs").GetString() == fixedClock.ToString());
                    }
                }

                var liveRows = await OfficialTools.ReadLiveRerunRowsAsync(server.Port, appId, expectedRows: 5);
                Assert.Equal(5, liveRows.Count);
                Assert.DoesNotContain(liveRows, r => r.Entity == "/in/unsupported");
                Assert.Contains(liveRows, r => r.Entity == "/dual/shared" && r.SourceTimeNs == BaseTimeNs + 5_000_000L && r.Scalar == 12.25);
                Assert.Contains(liveRows, r => r.Entity == "/in/scalar" && r.SourceTimeNs == fixedClock && r.Scalar == 55.5);
                Assert.Contains(liveRows, r => r.Entity == "/in/text" && r.SourceTimeNs == fixedClock && r.Text == "from-client" && r.Level == "WARN");
                var livePose = Assert.Single(liveRows, r => r.Entity == "/in/pose");
                Assert.Equal(fixedClock, livePose.SourceTimeNs);
                Assert.Equal(-3f, livePose.Translation[2], precision: 5);
                Assert.Equal(0.3f, livePose.Quaternion[2], precision: 5);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        private static async Task SyncParametersAsync(ClientWebSocket ws, string id, CancellationToken ct)
        {
            await SendTextAsync(ws, $"{{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"{id}\"}}", ct);
            while (true)
            {
                var msg = await ReceiveAnyAsync(ws, ct);
                if (msg.Type == WebSocketMessageType.Text
                    && msg.Text.Contains("\"parameterValues\"", StringComparison.Ordinal)
                    && msg.Text.Contains($"\"{id}\"", StringComparison.Ordinal))
                {
                    return;
                }
            }
        }

        private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (predicate())
                    return;
                await Task.Delay(25);
            }
            Assert.True(predicate(), "Timed out waiting for condition.");
        }

        internal static async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, ct);
        }

        internal static async Task SendClientBinaryAsync(ClientWebSocket ws, uint channelId, string json, CancellationToken ct)
        {
            var payload = Encoding.UTF8.GetBytes(json);
            var frame = new byte[5 + payload.Length];
            frame[0] = ClientOpcode.MessageData;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1, 4), channelId);
            Buffer.BlockCopy(payload, 0, frame, 5, payload.Length);
            await ws.SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Binary, endOfMessage: true, ct);
        }

        internal static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            while (true)
            {
                var frame = await ReceiveAnyAsync(ws, ct);
                if (frame.Type == WebSocketMessageType.Text)
                    return frame.Text;
            }
        }

        internal static async Task<(WebSocketMessageType Type, string Text, byte[] Bytes)> ReceiveAnyAsync(ClientWebSocket ws, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            while (true)
            {
                var res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                if (res.MessageType == WebSocketMessageType.Close)
                    throw new IOException("WebSocket closed unexpectedly.");
                ms.Write(buf, 0, res.Count);
                if (res.EndOfMessage)
                {
                    var bytes = ms.ToArray();
                    return res.MessageType == WebSocketMessageType.Text
                        ? (res.MessageType, Encoding.UTF8.GetString(bytes), bytes)
                        : (res.MessageType, null, bytes);
                }
            }
        }
    }
}
