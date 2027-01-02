// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Verifies all four single-output modes and all-four-enabled mode with official mcap/rerun readback.

using System;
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
            while (!channels.ContainsValue("/host/cpu_percent"))
            {
                var text = await ReceiveTextAsync(ws, cts.Token);
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("op", out var op) && op.GetString() == "advertise")
                {
                    foreach (var ch in doc.RootElement.GetProperty("channels").EnumerateArray())
                        channels[ch.GetProperty("id").GetUInt32()] = ch.GetProperty("topic").GetString();
                }
            }

            var cpuChannel = channels.First(kv => kv.Value == "/host/cpu_percent").Key;
            await SendTextAsync(ws, $"{{\"op\":\"subscribe\",\"subscriptions\":[{{\"id\":1,\"channelId\":{cpuChannel}}}]}}", cts.Token);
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
        public async Task SingleOutputMcapRecordsHostMetricsWithoutWebSocket()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-mcap-only-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableHostMetrics = true,
                    HostMetricsInterval = TimeSpan.FromMilliseconds(100),
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "mcaponly" },
                };

                using var host = new RecorderHost(options);
                host.Start();
                await Task.Delay(250);
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.Single(host.CompletedMcapFiles);
                var dump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                using var doc = JsonDocument.Parse(dump);
                var topics = doc.RootElement.EnumerateArray().Select(e => e.GetProperty("topic").GetString()).ToHashSet(StringComparer.Ordinal);
                Assert.Contains("/host/cpu_percent", topics);
                Assert.Contains("/host/memory_used_bytes", topics);
                Assert.Contains("/host/disk_used_ratio", topics);
                Assert.Contains("/host/heartbeat", topics);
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
                    HostMetricsInterval = TimeSpan.FromMilliseconds(100),
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "rrdonly" },
                };

                using var host = new RecorderHost(options);
                host.Start();
                await Task.Delay(250);
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.Single(host.CompletedRrdFiles);
                await OfficialTools.VerifyRrdAsync(host.CompletedRrdFiles[0]);

                var dump = await OfficialTools.DumpRrdJsonAsync(host.CompletedRrdFiles);
                using var doc = JsonDocument.Parse(dump);
                var entities = doc.RootElement.EnumerateArray().Select(e => e.GetProperty("entity").GetString()).ToHashSet(StringComparer.Ordinal);
                Assert.Contains("/host/cpu_percent", entities);
                Assert.Contains("/host/memory_used_bytes", entities);
                Assert.Contains("/host/heartbeat", entities);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [OfficialRerunFact]
        public async Task SingleOutputRerunLiveStreamsThroughOfficialGrpcServer()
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
                await Task.Delay(500);
                host.Emit(RecorderSample.CreateScalar("/live/temp", 21.5, BaseTimeNs));
                host.Emit(RecorderSample.CreateBoolean("/live/flag", true, BaseTimeNs + 1_000_000L));
                host.Emit(RecorderSample.CreateText("/live/log", "live-ok", "INFO", BaseTimeNs + 2_000_000L));
                host.Emit(RecorderSample.CreatePose("/live/pose", 1f, 2f, -3f, 0f, 0f, 0f, 1f, BaseTimeNs + 3_000_000L));
                await Task.Delay(500);
                host.Stop();

                var stats = host.GetStatsSnapshot().ToDictionary(s => s.Name);
                Assert.Equal(4, stats["rerun-live"].Written);
                Assert.Equal(0, stats["rerun-live"].Errors);
            }

            var rows = await OfficialTools.ReadLiveRerunRowsAsync(server.Port, appId, expectedRows: 4);
            Assert.Equal(4, rows.Count);
            Assert.Contains(rows, r => r.Entity == "/live/temp" && r.SourceTimeNs == BaseTimeNs && r.Scalar == 21.5);
            Assert.Contains(rows, r => r.Entity == "/live/flag" && r.SourceTimeNs == BaseTimeNs + 1_000_000L && r.Scalar == 1.0);
            Assert.Contains(rows, r => r.Entity == "/live/log" && r.SourceTimeNs == BaseTimeNs + 2_000_000L);
            Assert.Contains(rows, r => r.Entity == "/live/pose" && r.SourceTimeNs == BaseTimeNs + 3_000_000L);
        }

        [OfficialDualFact]
        public async Task AllFourOutputsShareTimestampsTranslateClientInboundAndWarnOnce()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-all-four-");
            var warnings = new List<string>();
            const string appId = "terun_rec_all_four";
            var fixedClock = BaseTimeNs + 50_000_000L;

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
                using (var host = new RecorderHost(options, logWarning: warnings.Add))
                {
                    host.Start();
                    var port = Assert.IsType<int>(host.FoxgloveBoundPort);

                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    using var ws = new ClientWebSocket();
                    ws.Options.AddSubProtocol(Subprotocol.SdkV1);
                    await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);

                    // Wait for live Rerun connection warm-up and emit shared-timestamp sample.
                    await Task.Delay(500);
                    host.Emit(RecorderSample.CreateScalar("/dual/shared", 9.75, BaseTimeNs));

                    // Wait for advertise of /dual/shared and subscribe.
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
                    await SendTextAsync(ws, "{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"sync-dual\"}", cts.Token);
                    while (true)
                    {
                        var msg = await ReceiveAnyAsync(ws, cts.Token);
                        if (msg.Type == WebSocketMessageType.Text && msg.Text.Contains("\"parameterValues\"", StringComparison.Ordinal))
                            break;
                    }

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

                    // Client publishes supported (scalar, text, pose) and unsupported (complex nested object sent twice).
                    await SendTextAsync(
                        ws,
                        "{\"op\":\"advertise\",\"channels\":[" +
                        "{\"id\":10,\"topic\":\"/in/scalar\",\"encoding\":\"json\",\"schemaName\":\"s\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}," +
                        "{\"id\":11,\"topic\":\"/in/text\",\"encoding\":\"json\",\"schemaName\":\"t\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}," +
                        "{\"id\":12,\"topic\":\"/in/pose\",\"encoding\":\"json\",\"schemaName\":\"p\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}," +
                        "{\"id\":13,\"topic\":\"/in/unsupported\",\"encoding\":\"json\",\"schemaName\":\"u\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}" +
                        "]}",
                        cts.Token);

                    await SendClientBinaryAsync(ws, 10u, "{\"value\":55.5}", cts.Token);
                    await SendClientBinaryAsync(ws, 11u, "{\"text\":\"from-client\",\"level\":\"INFO\"}", cts.Token);
                    await SendClientBinaryAsync(ws, 12u, "{\"translation\":{\"x\":1,\"y\":2,\"z\":3},\"rotation\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1}}", cts.Token);
                    await SendClientBinaryAsync(ws, 13u, "{\"nested\":{\"a\":1}}", cts.Token);
                    await SendClientBinaryAsync(ws, 13u, "{\"nested\":{\"a\":2}}", cts.Token);

                    await Task.Delay(700);
                    if (ws.State == WebSocketState.Open)
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
                    host.Stop();

                    Assert.Equal((ulong)(BaseTimeNs + 5_000_000L), wsTimestamp);
                    Assert.Equal(12.25, wsValue);
                    Assert.False(host.HasFatalFault);

                    var stats = host.GetStatsSnapshot().ToDictionary(s => s.Name);
                    Assert.Equal(2, stats["foxglove-ws"].Written);
                    Assert.Equal(7, stats["mcap"].Written);
                    Assert.Equal(5, stats["rerun-rrd"].Written);
                    Assert.Equal(5, stats["rerun-live"].Written);
                    Assert.Single(warnings, w => w.Contains("/in/unsupported", StringComparison.Ordinal));

                    // Verify MCAP contains all 7 messages including both /in/unsupported payloads.
                    var mcapDump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                    using (var mcapDoc = JsonDocument.Parse(mcapDump))
                    {
                        var rows = mcapDoc.RootElement.EnumerateArray().ToArray();
                        Assert.Equal(7, rows.Length);
                        Assert.Contains(rows, r => r.GetProperty("topic").GetString() == "/dual/shared"
                                                   && r.GetProperty("logTimeNs").GetString() == (BaseTimeNs + 5_000_000L).ToString());
                        Assert.Equal(2, rows.Count(r => r.GetProperty("topic").GetString() == "/in/unsupported"));
                    }

                    // Verify RRD contains 5 translated rows and excludes /in/unsupported.
                    await OfficialTools.VerifyRrdAsync(host.CompletedRrdFiles[0]);
                    var rrdDump = await OfficialTools.DumpRrdJsonAsync(host.CompletedRrdFiles);
                    using (var rrdDoc = JsonDocument.Parse(rrdDump))
                    {
                        var rows = rrdDoc.RootElement.EnumerateArray().ToArray();
                        Assert.Equal(5, rows.Length);
                        Assert.DoesNotContain(rows, r => r.GetProperty("entity").GetString() == "/in/unsupported");
                        Assert.Contains(rows, r => r.GetProperty("entity").GetString() == "/dual/shared"
                                                   && r.GetProperty("sourceTimeNs").GetString() == (BaseTimeNs + 5_000_000L).ToString());
                    }
                }

                var liveRows = await OfficialTools.ReadLiveRerunRowsAsync(server.Port, appId, expectedRows: 5);
                Assert.Equal(5, liveRows.Count);
                Assert.DoesNotContain(liveRows, r => r.Entity == "/in/unsupported");
                Assert.Contains(liveRows, r => r.Entity == "/dual/shared" && r.SourceTimeNs == BaseTimeNs + 5_000_000L && r.Scalar == 12.25);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        private static async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, ct);
        }

        private static async Task SendClientBinaryAsync(ClientWebSocket ws, uint channelId, string json, CancellationToken ct)
        {
            var payload = Encoding.UTF8.GetBytes(json);
            var frame = new byte[5 + payload.Length];
            frame[0] = ClientOpcode.MessageData;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1, 4), channelId);
            Buffer.BlockCopy(payload, 0, frame, 5, payload.Length);
            await ws.SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Binary, endOfMessage: true, ct);
        }

        private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            while (true)
            {
                var frame = await ReceiveAnyAsync(ws, ct);
                if (frame.Type == WebSocketMessageType.Text)
                    return frame.Text;
            }
        }

        private static async Task<(WebSocketMessageType Type, string Text, byte[] Bytes)> ReceiveAnyAsync(ClientWebSocket ws, CancellationToken ct)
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
