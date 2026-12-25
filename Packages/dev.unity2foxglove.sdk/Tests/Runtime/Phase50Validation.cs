// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 50 regression coverage for critical stability/security fixes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Util;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates Phase 50 P0/P1 stability and security fixes.
    /// </summary>
    public static partial class Phase50Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 50: Critical Stability and Security Fixes ===");
            _passed = 0;

            VerifyPlaybackClockNowNsIsPureRead();
            VerifyPlaybackClockExplicitTickAdvancesAndClamps();
            VerifyPlaybackClockToStateIsPure();
            VerifyManagedWebSocketOrderedShutdownSource();
            VerifyManagedWebSocketHandshakeBounds();
            VerifyClearSessionRemovesClientChannelsAndGraph();
            VerifyDisposeDetachesClientMessageSubscribers();
            VerifySourceEmitterEscapesGeneratedStringLiterals();
            VerifyFoxgloveLogHubDomainReloadResetSource();
            VerifyMcapReplayRejectsOversizedInnerRecordLength();
            VerifySceneCubeColorSetterSource();

            Console.WriteLine($"Phase 50: {_passed} checks passed.");
        }

        private static void VerifyPlaybackClockNowNsIsPureRead()
        {
            var clock = new PlaybackClock();
            clock.EnableRange(0, 10_000_000_000UL);
            clock.Play();
            SetPrivateField(clock, "_lastTickWallTime", DateTime.UtcNow - TimeSpan.FromSeconds(1));

            var before = GetPrivateField<ulong>(clock, "_currentTimeNs");
            var read = clock.NowNs;
            var after = GetPrivateField<ulong>(clock, "_currentTimeNs");

            Check(read == before && after == before, "50A-1: NowNs is a pure read and does not advance playback");
        }

        private static void VerifyPlaybackClockExplicitTickAdvancesAndClamps()
        {
            var tick = typeof(PlaybackClock).GetMethod(
                "Tick",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null,
                new[] { typeof(DateTime) },
                null);
            Check(tick != null, "50A-2: PlaybackClock exposes deterministic Tick(DateTime) for tests");

            var clock = new PlaybackClock();
            clock.EnableRange(1_000UL, 1_000_001_000UL);
            var t0 = new DateTime(2026, 5, 11, 12, 0, 0, DateTimeKind.Utc);
            tick.Invoke(clock, new object[] { t0 });
            clock.Apply(0, 2f, false, 0);
            tick.Invoke(clock, new object[] { t0.AddMilliseconds(1) });
            Check(clock.NowNs == 2_001_000UL, "50A-3: Tick(DateTime) advances by elapsed wall time and speed");

            tick.Invoke(clock, new object[] { t0.AddSeconds(5) });
            var state = clock.ToState(false, "end");
            Check(clock.NowNs == 1_000_001_000UL && state.Status == 3,
                "50A-4: Tick(DateTime) clamps to end time and marks playback ended");
        }

        private static void VerifyPlaybackClockToStateIsPure()
        {
            var clock = new PlaybackClock();
            clock.EnableRange(0, 10_000_000_000UL);
            clock.Play();
            SetPrivateField(clock, "_lastTickWallTime", DateTime.UtcNow - TimeSpan.FromSeconds(1));
            var before = GetPrivateField<ulong>(clock, "_currentTimeNs");
            var state = clock.ToState(false, "pure");
            var after = GetPrivateField<ulong>(clock, "_currentTimeNs");

            Check(state.CurrentTimeNs == before && after == before, "50A-5: ToState() does not mutate playback time");
        }

        private static void VerifyManagedWebSocketOrderedShutdownSource()
        {
            var backendSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/ManagedWsBackend.cs");
            Check(!backendSource.Contains("using (tcpClient)"),
                "50B-1: HandleClient does not dispose TcpClient before the send loop owns shutdown");
        }

        private static void VerifyManagedWebSocketHandshakeBounds()
        {
            Check(HandshakeRejected(BuildHandshake(requestTargetLength: 9_000), GetFreeTcpPort()),
                "50F-1: overlong request line is rejected");
            Check(HandshakeRejected(BuildHandshake(extraHeader: "X-Long: " + new string('a', 9_000)), GetFreeTcpPort()),
                "50F-2: overlong header line is rejected");
            Check(HandshakeRejected(BuildHandshake(extraHeaderCount: 101), GetFreeTcpPort()),
                "50F-3: more than 100 headers is rejected");
            Check(HandshakeAccepted(BuildHandshake(), GetFreeTcpPort()),
                "50F-4: normal Foxglove handshake still succeeds");
        }

        private static void VerifyClearSessionRemovesClientChannelsAndGraph()
        {
            var transport = new Phase50FakeTransport();
            var session = new FoxgloveSession("phase50", transport, new FixedClock(123), new DefaultSchemaRegistry());

            transport.RaiseText(7, JsonConvert.SerializeObject(new Advertise
            {
                Channels = new List<AdvertiseChannel>
                {
                    new AdvertiseChannel { Id = 42, Topic = "/client/topic", Encoding = "json" }
                }
            }));
            session.ClearSession();

            var delivered = false;
            session.OnClientMessage += (_, _, _, _) => delivered = true;
            transport.RaiseBinary(7, BuildClientMessageData(42, new byte[] { 1 }));
            Check(!delivered, "50E-1: ClearSession removes client-published channel state");

            transport.RaiseText(7, "{\"op\":\"subscribeConnectionGraph\"}");
            var graphJson = transport.SentText.LastOrDefault();
            Check(graphJson != null && !graphJson.Contains("/client/topic"),
                "50E-2: ClearSession removes stale connection graph state");
        }

        private static void VerifyDisposeDetachesClientMessageSubscribers()
        {
            var transport = new Phase50FakeTransport();
            var session = new FoxgloveSession("phase50", transport, new FixedClock(0), new DefaultSchemaRegistry());
            session.OnClientMessage += (_, _, _, _) => { };
            session.Dispose();
            var field = typeof(FoxgloveSession).GetField(
                "OnClientMessage",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check(field.GetValue(session) == null, "50E-3: Dispose detaches OnClientMessage subscribers");
        }

        private static void VerifySourceEmitterEscapesGeneratedStringLiterals()
        {
            var emitted = FoxgloveSourceEmitter.EmitClass("", "EscapedSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("Value", "string", "/debug/quote\"topic", 10f, "schema\"name"),
                new FoxgloveSourceEmitter.TopicMember("Other", "string", "/debug/back\\slash", 10f, "")
            });

            Check(emitted.Contains("/debug/quote\\\"topic") && emitted.Contains("schema\\\"name"),
                "50G-1: generated C# escapes quotes in topic and schema strings");
            Check(emitted.Contains("/debug/back\\\\slash"),
                "50G-2: generated C# escapes backslashes in topic strings");
        }

        private static void VerifyFoxgloveLogHubDomainReloadResetSource()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var reset = PhaseValidationSourceHelpers.SourceMethod(source, "ResetStaticState");
            Check(!string.IsNullOrEmpty(reset)
                  && Regex.IsMatch(reset, @"_instance\s*=\s*null"),
                "50H-2: FoxgloveLogHub reset clears the static singleton instance");
        }

        private static void VerifyMcapReplayRejectsOversizedInnerRecordLength()
        {
            var engine = new McapReplayEngine();
            SetPrivateField(engine, "_summary", new McapFileSummary
            {
                Statistics = new McapStatistics { MessageStartTime = 0, MessageEndTime = 10 },
                ChunkIndexes = new List<McapChunkIndex>
                {
                    new McapChunkIndex { MessageStartTime = 0, MessageEndTime = 10 }
                }
            });
            SetPrivateField(engine, "_currentChunkIdx", 0);
            SetPrivateField(engine, "_currentUncompressed", BuildChunkRecordHeader(McapWriter.OpcodeMessage, (ulong)int.MaxValue + 1UL));
            SetPrivateField(engine, "_readOffset", 0);
            SetPrivateProperty(engine, "IsLoaded", true);
            SetPrivateProperty(engine, "CanSeek", true);
            SetPrivateProperty(engine, "EndTimeNs", 10UL);
            SetPrivateProperty(engine, "CurrentStatus", McapReplayEngine.Status.Playing);

            Check(Throws<InvalidDataException>(() => engine.Tick(10)),
                "50J-1: oversized chunk inner message length throws InvalidDataException");

            SetPrivateField(engine, "_currentUncompressed", BuildChunkRecordHeader(McapWriter.OpcodeSchema, (ulong)int.MaxValue + 1UL));
            SetPrivateField(engine, "_readOffset", 0);

            Check(Throws<InvalidDataException>(() => engine.Tick(10)),
                "50J-2: oversized non-message chunk inner length throws InvalidDataException");
        }

        private static void VerifySceneCubeColorSetterSource()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            var property = PhaseValidationSourceHelpers.SourceProperty(source, "SceneCubeColor");
            Check(!string.IsNullOrEmpty(property)
                  && Regex.IsMatch(property, @"if\s*\(_color\s*==\s*value\)\s*\{\s*return;\s*\}"),
                "50K-1: SceneCubeColor returns immediately when color is unchanged");
            Check(Regex.IsMatch(property, @"_color\s*=\s*value;[\s\S]*?ApplyColorToRenderer\(value\);[\s\S]*?OnSceneCubeColorChanged\?\.Invoke\(value\);"),
                "50K-2: SceneCubeColor updates color, renderer, and event when changed");
        }

        private static string BuildHandshake(int requestTargetLength = 1, string extraHeader = null, int extraHeaderCount = 0)
        {
            var target = "/" + new string('x', Math.Max(0, requestTargetLength - 1));
            var sb = new StringBuilder();
            sb.Append("GET ").Append(target).Append(" HTTP/1.1\r\n");
            sb.Append("Host: 127.0.0.1\r\n");
            sb.Append("Connection: Upgrade\r\n");
            sb.Append("Upgrade: websocket\r\n");
            sb.Append("Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n");
            sb.Append("Sec-WebSocket-Version: 13\r\n");
            sb.Append("Sec-WebSocket-Protocol: foxglove.sdk.v1\r\n");
            if (extraHeader != null)
                sb.Append(extraHeader).Append("\r\n");
            for (var i = 0; i < extraHeaderCount; i++)
                sb.Append("X-Test-").Append(i).Append(": value\r\n");
            sb.Append("\r\n");
            return sb.ToString();
        }

        private static bool HandshakeRejected(string request, int port)
        {
            var response = SendRawHandshake(request, port);
            return !response.Contains("101 Switching Protocols");
        }

        private static bool HandshakeAccepted(string request, int port)
        {
            var response = SendRawHandshake(request, port);
            return response.Contains("101 Switching Protocols")
                   && response.Contains("Sec-WebSocket-Protocol: foxglove.sdk.v1");
        }

        private static string SendRawHandshake(string request, int port)
        {
            using var backend = new ManagedWsBackend();
            backend.Start("127.0.0.1", port);

            using var client = new TcpClient();
            client.ReceiveTimeout = 2000;
            client.SendTimeout = 2000;
            ConnectWithRetry(client, "127.0.0.1", port, 2000);
            var stream = client.GetStream();
            var bytes = Encoding.ASCII.GetBytes(request);
            stream.Write(bytes, 0, bytes.Length);

            var buffer = new byte[4096];
            try
            {
                var read = stream.Read(buffer, 0, buffer.Length);
                return Encoding.ASCII.GetString(buffer, 0, read);
            }
            catch (IOException)
            {
                return "";
            }
            catch (SocketException)
            {
                return "";
            }
        }
    }
}
