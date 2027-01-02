// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Foxglove.Tests
// Purpose: Public-API end-to-end verification of the Unity-independent Terun.Foxglove library.

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Foxglove;
using Foxglove.Schemas;
using Google.Protobuf;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Terun.Foxglove.Tests
{
    /// <summary>End-to-end WebSocket send, client-publish receive, MCAP recording, and readback tests.</summary>
    public sealed class FoxgloveLibraryEndToEndTests
    {
        private const ulong BaseTimeNs = 1_700_000_000_000_000_000UL;

        /// <summary>Verifies the compiled library references no Unity assemblies and auto-registers official Protobuf schemas.</summary>
        [Fact]
        public async Task LibraryAssemblyHasNoUnityReferencesAndAutoRegistersProtobufSchemas()
        {
            var referenced = typeof(FoxgloveRuntime).Assembly.GetReferencedAssemblies();
            Assert.DoesNotContain(
                referenced,
                name => name.Name != null
                    && (name.Name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase)
                        || name.Name.StartsWith("UnityEditor", StringComparison.OrdinalIgnoreCase)));

            using var backend = new ManagedWsBackend();
            var registry = new DefaultSchemaRegistry();
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), registry);
            Assert.True(registry.TryGetSchema("foxglove.Log", "protobuf", out var logSchema));
            Assert.Equal("protobuf", logSchema.Encoding);
            Assert.NotNull(logSchema.RawContent);
            Assert.NotEmpty(logSchema.RawContent);

            runtime.Start("TerunDotNetServer", "127.0.0.1", port: 0);
            var port = Assert.IsType<int>(backend.BoundPort);
            Assert.True(port > 0);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new ClientWebSocket();
            client.Options.AddSubProtocol(Subprotocol.SdkV1);
            await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);

            var serverInfo = await ReceiveJsonUntilOpAsync(client, "serverInfo", cts.Token);
            var encodings = Assert.IsType<JArray>(serverInfo["supportedEncodings"]).Values<string>().ToArray();
            Assert.Contains("json", encodings);
            Assert.Contains("protobuf", encodings);

            if (client.State == WebSocketState.Open)
                await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
            runtime.Stop();
            Assert.Null(backend.BoundPort);
        }

        /// <summary>Exercises live WebSocket publish (JSON + Protobuf), client-publish receive, MCAP recording, and managed readback.</summary>
        [Fact]
        public async Task LiveWebSocketSendReceiveRecordAndManagedMcapReadback()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "terun-foxglove-e2e-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var mcapPath = Path.Combine(tempDir, "session.mcap");

            try
            {
                await RunLiveAndRecordedSessionAsync(mcapPath);

                Assert.True(File.Exists(mcapPath));
                using var reader = McapIndexedReader.OpenRead(mcapPath);
                var channelsById = reader.Channels.ToDictionary(c => c.Id);
                var schemasById = reader.Schemas.ToDictionary(s => s.Id);
                var messages = reader.ReadMessages();

                Assert.Equal(10, messages.Count);

                var jsonMessages = messages.Where(m => channelsById[m.ChannelId].Topic == "/telemetry/counter").ToList();
                var protoMessages = messages.Where(m => channelsById[m.ChannelId].Topic == "/logs/app").ToList();
                var clientMessages = messages.Where(m => channelsById[m.ChannelId].Topic == "/client/cmd").ToList();

                Assert.Equal(5, jsonMessages.Count);
                for (var i = 0; i < 5; i++)
                {
                    Assert.Equal(BaseTimeNs + (ulong)i * 1_000_000UL, jsonMessages[i].LogTime);
                    var doc = JObject.Parse(Encoding.UTF8.GetString(jsonMessages[i].Data));
                    Assert.Equal(i, (int)doc["seq"]);
                    Assert.Equal(i * 0.5, (double)doc["value"], precision: 12);
                }

                Assert.Equal(3, protoMessages.Count);
                var protoChannel = channelsById[protoMessages[0].ChannelId];
                Assert.Equal("protobuf", protoChannel.MessageEncoding);
                Assert.Equal("foxglove.Log", schemasById[protoChannel.SchemaId].Name);
                for (var i = 0; i < 3; i++)
                {
                    Assert.Equal(BaseTimeNs + 10_000_000UL + (ulong)i * 1_000_000UL, protoMessages[i].LogTime);
                    var parsed = Log.Parser.ParseFrom(protoMessages[i].Data);
                    Assert.Equal($"dotnet-log-{i}", parsed.Message);
                    Assert.Equal(Log.Types.Level.Info, parsed.Level);
                }

                Assert.Equal(2, clientMessages.Count);
                for (var i = 0; i < 2; i++)
                {
                    var doc = JObject.Parse(Encoding.UTF8.GetString(clientMessages[i].Data));
                    Assert.Equal($"cmd-{i}", (string)doc["action"]);
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        /// <summary>Verifies an MCAP recorded by Terun.Foxglove decodes cleanly with official Python mcap==1.3.1.</summary>
        [OfficialMcapFact]
        public async Task RecordedMcapPassesOfficialPythonMcapReader()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "terun-foxglove-pymcap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var mcapPath = Path.Combine(tempDir, "official_check.mcap");

            try
            {
                await RunLiveAndRecordedSessionAsync(mcapPath);

                const string verifierScript =
                    "import io, json, sys\n" +
                    "from mcap.stream_reader import StreamReader\n" +
                    "from mcap.records import Schema, Channel, Message\n" +
                    "raw = open(sys.argv[1], 'rb').read()\n" +
                    "schemas, channels, counts, json_seqs, proto_payloads, client_actions = {}, {}, {}, [], [], []\n" +
                    "for rec in StreamReader(io.BytesIO(raw), validate_crcs=True).records:\n" +
                    "    if isinstance(rec, Schema): schemas[rec.id] = rec.name\n" +
                    "    elif isinstance(rec, Channel): channels[rec.id] = (rec.topic, rec.message_encoding, schemas.get(rec.schema_id))\n" +
                    "    elif isinstance(rec, Message):\n" +
                    "        topic, enc, schema_name = channels[rec.channel_id]\n" +
                    "        counts[topic] = counts.get(topic, 0) + 1\n" +
                    "        if topic == '/telemetry/counter': json_seqs.append(json.loads(rec.data.decode('utf-8'))['seq'])\n" +
                    "        elif topic == '/logs/app': proto_payloads.append((rec.log_time, rec.data))\n" +
                    "        elif topic == '/client/cmd': client_actions.append(json.loads(rec.data.decode('utf-8'))['action'])\n" +
                    "assert counts == {'/telemetry/counter': 5, '/logs/app': 3, '/client/cmd': 2}, counts\n" +
                    "assert json_seqs == [0, 1, 2, 3, 4], json_seqs\n" +
                    "assert [t for t, _ in proto_payloads] == [1700000000010000000, 1700000000011000000, 1700000000012000000], proto_payloads\n" +
                    "for i, (_, blob) in enumerate(proto_payloads):\n" +
                    "    assert f'dotnet-log-{i}'.encode('utf-8') in blob, (i, blob)\n" +
                    "assert client_actions == ['cmd-0', 'cmd-1'], client_actions\n" +
                    "proto_channels = [v for v in channels.values() if v[0] == '/logs/app']\n" +
                    "assert proto_channels and proto_channels[0][1] == 'protobuf' and proto_channels[0][2] == 'foxglove.Log', proto_channels\n" +
                    "print('OFFICIAL_MCAP_READBACK_OK')\n";

                var (pythonExe, _) = OfficialMcapFactAttribute.ResolvePythonWithMcap();
                Assert.False(string.IsNullOrEmpty(pythonExe));

                var psi = new ProcessStartInfo(pythonExe)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("-B");
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(verifierScript);
                psi.ArgumentList.Add(mcapPath);

                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Python.");
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
                try
                {
                    await proc.WaitForExitAsync(timeoutCts.Token);
                    await Task.WhenAll(stdoutTask, stderrTask);
                }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python official mcap verifier timed out after 30 seconds.");
                }

                var stdout = await stdoutTask;
                var stderr = await stderrTask;
                Assert.True(proc.ExitCode == 0, $"Python mcap verifier failed ({proc.ExitCode}): {stderr}\n{stdout}");
                Assert.Contains("OFFICIAL_MCAP_READBACK_OK", stdout, StringComparison.Ordinal);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        private static async Task RunLiveAndRecordedSessionAsync(string mcapPath)
        {
            using var backend = new ManagedWsBackend();
            using var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            runtime.EnableRecording(mcapPath);
            runtime.Start("TerunDotNetE2E", "127.0.0.1", port: 0);
            var port = Assert.IsType<int>(backend.BoundPort);

            var receivedClientMessages = new ConcurrentQueue<(string Topic, byte[] Payload)>();
            var twoClientMessagesArrived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            runtime.Session.OnClientMessage += (_, _, topic, payload) =>
            {
                var copy = new byte[payload.Length];
                Buffer.BlockCopy(payload, 0, copy, 0, payload.Length);
                receivedClientMessages.Enqueue((topic, copy));
                if (receivedClientMessages.Count >= 2)
                    twoClientMessagesArrived.TrySetResult(true);
            };

            runtime.RegisterChannel(new AdvertiseChannel
            {
                Id = 1,
                Topic = "/telemetry/counter",
                Encoding = "json",
                SchemaName = "terun.Counter",
                Schema = "{\"type\":\"object\"}",
                SchemaEncoding = "jsonschema",
            });
            runtime.RegisterSchemaChannel(2, "/logs/app", "foxglove.Log", "protobuf");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var client = new ClientWebSocket();
            client.Options.AddSubProtocol(Subprotocol.SdkV1);
            await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);

            // Wait for serverInfo and advertise containing both channels.
            var advertisedIds = new HashSet<uint>();
            while (advertisedIds.Count < 2)
            {
                var msg = await ReceiveJsonAsync(client, cts.Token);
                if ((string)msg["op"] == "advertise")
                {
                    foreach (var ch in (JArray)msg["channels"])
                        advertisedIds.Add((uint)ch["id"]);
                }
            }

            // Subscribe and send getParameters barrier so server processes subscribe before publish.
            await SendTextAsync(
                client,
                "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":101,\"channelId\":1},{\"id\":102,\"channelId\":2}]}",
                cts.Token);
            await SendTextAsync(
                client,
                "{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"sync-sub\"}",
                cts.Token);
            var paramResp = await ReceiveJsonUntilOpAsync(client, "parameterValues", cts.Token);
            Assert.Equal("sync-sub", (string)paramResp["id"]);

            // Publish 5 JSON messages and 3 Protobuf messages.
            for (var i = 0; i < 5; i++)
            {
                runtime.PublishJson(1, new { seq = i, value = i * 0.5 }, BaseTimeNs + (ulong)i * 1_000_000UL);
            }
            for (var i = 0; i < 3; i++)
            {
                var logMsg = new Log
                {
                    Level = Log.Types.Level.Info,
                    Message = $"dotnet-log-{i}",
                    Name = "terun",
                };
                runtime.Publish(2, logMsg.ToByteArray(), BaseTimeNs + 10_000_000UL + (ulong)i * 1_000_000UL);
            }

            // Verify client receives all 8 binary MessageData frames.
            var liveJsonSeqs = new List<int>();
            var liveProtoTexts = new List<string>();
            for (var received = 0; received < 8; received++)
            {
                var frame = await ReceiveBinaryAsync(client, cts.Token);
                Assert.True(BinaryEncoding.TryDecodeServerMessageData(frame, out var subId, out var logTimeNs, out var payload));
                if (subId == 101)
                {
                    var doc = JObject.Parse(Encoding.UTF8.GetString(payload));
                    var seq = (int)doc["seq"];
                    Assert.Equal(BaseTimeNs + (ulong)seq * 1_000_000UL, logTimeNs);
                    liveJsonSeqs.Add(seq);
                }
                else if (subId == 102)
                {
                    var parsed = Log.Parser.ParseFrom(payload);
                    liveProtoTexts.Add(parsed.Message);
                }
                else
                {
                    throw new InvalidOperationException($"Unexpected subscription id {subId}.");
                }
            }

            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, liveJsonSeqs);
            Assert.Equal(new[] { "dotnet-log-0", "dotnet-log-1", "dotnet-log-2" }, liveProtoTexts);

            // Client-publish 2 messages on /client/cmd and verify server receipt.
            await SendTextAsync(
                client,
                "{\"op\":\"advertise\",\"channels\":[{\"id\":50,\"topic\":\"/client/cmd\",\"encoding\":\"json\",\"schemaName\":\"terun.Cmd\",\"schema\":\"{\\\"type\\\":\\\"object\\\"}\",\"schemaEncoding\":\"jsonschema\"}]}",
                cts.Token);
            for (var i = 0; i < 2; i++)
            {
                var payloadBytes = Encoding.UTF8.GetBytes($"{{\"action\":\"cmd-{i}\"}}");
                var frame = new byte[5 + payloadBytes.Length];
                frame[0] = ClientOpcode.MessageData;
                BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1, 4), 50u);
                Buffer.BlockCopy(payloadBytes, 0, frame, 5, payloadBytes.Length);
                await client.SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Binary, endOfMessage: true, cts.Token);
            }

            var completed = await Task.WhenAny(twoClientMessagesArrived.Task, Task.Delay(TimeSpan.FromSeconds(10), cts.Token));
            Assert.Same(twoClientMessagesArrived.Task, completed);

            var clientItems = receivedClientMessages.ToArray();
            Assert.Equal(2, clientItems.Length);
            Assert.Equal("/client/cmd", clientItems[0].Topic);
            Assert.Equal("cmd-0", (string)JObject.Parse(Encoding.UTF8.GetString(clientItems[0].Payload))["action"]);
            Assert.Equal("/client/cmd", clientItems[1].Topic);
            Assert.Equal("cmd-1", (string)JObject.Parse(Encoding.UTF8.GetString(clientItems[1].Payload))["action"]);

            if (client.State == WebSocketState.Open)
                await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
            runtime.Stop();
        }

        private static async Task SendTextAsync(ClientWebSocket client, string text, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await client.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, ct);
        }

        private static async Task<JObject> ReceiveJsonUntilOpAsync(ClientWebSocket client, string op, CancellationToken ct)
        {
            while (true)
            {
                var doc = await ReceiveJsonAsync(client, ct);
                if (string.Equals((string)doc["op"], op, StringComparison.Ordinal))
                    return doc;
            }
        }

        private static async Task<JObject> ReceiveJsonAsync(ClientWebSocket client, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            while (true)
            {
                var res = await client.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                if (res.MessageType == WebSocketMessageType.Close)
                    throw new IOException("WebSocket closed unexpectedly while waiting for JSON text frame.");
                if (res.MessageType != WebSocketMessageType.Text)
                {
                    if (res.EndOfMessage) ms.SetLength(0);
                    continue;
                }
                ms.Write(buf, 0, res.Count);
                if (res.EndOfMessage)
                    return JObject.Parse(Encoding.UTF8.GetString(ms.ToArray()));
            }
        }

        private static async Task<byte[]> ReceiveBinaryAsync(ClientWebSocket client, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            while (true)
            {
                var res = await client.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                if (res.MessageType == WebSocketMessageType.Close)
                    throw new IOException("WebSocket closed unexpectedly while waiting for binary frame.");
                if (res.MessageType != WebSocketMessageType.Binary)
                {
                    if (res.EndOfMessage) ms.SetLength(0);
                    continue;
                }
                ms.Write(buf, 0, res.Count);
                if (res.EndOfMessage)
                    return ms.ToArray();
            }
        }
    }

    /// <summary>Executes official Python mcap==1.3.1 readback; required on Linux CI, cleanly skipped if absent on Windows hosts.</summary>
    internal sealed class OfficialMcapFactAttribute : FactAttribute
    {
        private static readonly Lazy<(string Exe, string Reason)> Probe = new(ProbePythonWithMcap);

        public OfficialMcapFactAttribute()
        {
            var (exe, reason) = Probe.Value;
            if (string.IsNullOrEmpty(exe))
            {
                var isLinuxCi = RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                    && string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
                if (!isLinuxCi)
                    Skip = reason;
            }
        }

        internal static (string Exe, string Reason) ResolvePythonWithMcap() => Probe.Value;

        private static (string Exe, string Reason) ProbePythonWithMcap()
        {
            var candidates = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };

            foreach (var exe in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo(exe)
                    {
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-B");
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add("import mcap.stream_reader; print('OK')");
                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        _ = proc.StandardOutput.ReadToEndAsync();
                        _ = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(10_000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                        }
                        else if (proc.ExitCode == 0)
                        {
                            return (exe, null);
                        }
                    }
                }
                catch
                {
                    // Try next candidate executable.
                }
            }

            return (null, "Official Python 'mcap' package is not installed in this environment.");
        }
    }
}
