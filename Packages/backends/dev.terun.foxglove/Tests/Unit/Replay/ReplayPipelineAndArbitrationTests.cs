// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay lifecycle, seek/scrub debounce, backfill, live suppression, data priority,
//          chunk bounds, history caps, message classification, and pose ownership arbitration.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    /// <summary>Covers replay runtime flow, hardening bounds, channel classification, and pose arbitration.</summary>
    [Trait("Domain", "Replay")]
    public sealed class ReplayPipelineAndArbitrationTests
    {
        private static readonly byte[] RequestIdBytes = Encoding.UTF8.GetBytes("paused-seek");

        [Fact]
        public void RuntimeContextRecordingAndReplayEngineBoundariesHold()
        {
            var rt = new FoxgloveRuntime();
            IRuntimeContext ctx = rt;
            Assert.False(ctx.PlaybackEnabled);
            Assert.NotNull(ctx.Assets);

            var recordingPath = Path.GetTempFileName();
            try
            {
                Assert.False(rt.RecordingEnabled);
                rt.EnableRecording(recordingPath, 1024 * 1024, "", "LeftHand");
                Assert.True(rt.RecordingEnabled);
                rt.DisableRecording();
                Assert.False(rt.RecordingEnabled);
            }
            finally
            {
                rt.Dispose();
                if (File.Exists(recordingPath))
                    File.Delete(recordingPath);
            }
            Assert.False(File.Exists(recordingPath));

            var tmp = CreateTempTimedMcap(1_000_000_000UL, 2_000_000_000UL);
            try
            {
                using var engine = new McapReplayEngine();
                Assert.Equal(8, engine.MaxMessagesPerTick);
                engine.Load(tmp);
                Assert.True(engine.IsLoaded);
                Assert.True(engine.CanSeek);
                Assert.Equal(1_000_000_000UL, engine.StartTimeNs);
                Assert.Equal(2_000_000_000UL, engine.EndTimeNs);

                engine.Play();
                var first = engine.Tick(1_500_000_000UL);
                Assert.Single(first);
                Assert.Equal(1_000_000_000UL, first[0].LogTime);
                var second = engine.Tick(engine.EndTimeNs + 1);
                Assert.Single(second);
                Assert.Equal(2_000_000_000UL, second[0].LogTime);

                engine.Seek(500_000_000UL);
                Assert.Equal(500_000_000UL, engine.CurrentTimeNs);
                Assert.Empty(engine.Tick(900_000_000UL));
                engine.Seek(1_000_000_000UL);
                Assert.True(engine.Tick(2_000_000_000UL).Count >= 1);
            }
            finally
            {
                File.Delete(tmp);
            }

            var unsorted = Path.GetTempFileName();
            try
            {
                using (var fs = new FileStream(unsorted, FileMode.Truncate, FileAccess.Write))
                using (var rec = new McapRecorder(fs))
                {
                    rec.AddChannel(1, "/tf", "json", "", "", "");
                    rec.AddChannel(2, "/debug/position2", "json", "", "", "");
                    rec.WriteMessage(1, 100, Encoding.UTF8.GetBytes("{\"topic\":\"tf\"}"));
                    rec.WriteMessage(2, 90, Encoding.UTF8.GetBytes("{\"topic\":\"position\"}"));
                    rec.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(unsorted);
                engine.Play();
                var ordered = engine.Tick(100);
                Assert.Equal(2, ordered.Count);
                Assert.Equal(90UL, ordered[0].LogTime);
                Assert.Equal(100UL, ordered[1].LogTime);
            }
            finally
            {
                File.Delete(unsorted);
            }
        }

        [Fact]
        public void PausedReplaySeekTargetsStateAppliesSceneSnapshotAndDefersToTick()
        {
            var tmp = CreateTempTimedMcap(1_000_000UL, 2_000_000UL, 3_000_000UL);
            var transport = new RecordingReplayTransport();
            var sceneCount = 0;
            string sceneTopic = null;
            using var rt = new FoxgloveRuntime(transport, new ManualClock(), new DefaultSchemaRegistry());
            try
            {
                rt.EnableReplay(tmp);
                rt.OnReplayMessage += (topic, _) =>
                {
                    sceneCount++;
                    sceneTopic = topic;
                };
                rt.Start("paused-seek", "127.0.0.1", 0);

                var replayChannelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
                transport.Connect(7);
                transport.Connect(8);
                transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":" + replayChannelId + "}]}");
                transport.ClearBinaries(7);
                transport.ClearBinaries(8);
                var sentTextsBeforeSeek = transport.SentTexts.Count;
                Assert.Contains(transport.SentTexts, text => text.Contains("\"op\":\"serverInfo\"", StringComparison.Ordinal));
                Assert.Contains(transport.SentTexts, text => text.Contains("\"op\":\"advertise\"", StringComparison.Ordinal));

                transport.Binary(7, BuildPlaybackControlRequest(1, true, 2_500_000UL));
                Assert.Equal(0, transport.ClearDataQueuesCount);
                Assert.Empty(transport.BinariesFor(7));

                rt.Tick();
                Assert.Equal(1, transport.ClearDataQueuesCount);
                Assert.Equal(sentTextsBeforeSeek, transport.SentTexts.Count);
                Assert.Equal(1, CountOpcode(transport.BinariesFor(7), ServerOpcode.PlaybackState));
                Assert.Equal(0, CountOpcode(transport.BinariesFor(8), ServerOpcode.PlaybackState));
                Assert.Equal(0, CountOpcode(transport.BinariesFor(7), ServerOpcode.Time));
                Assert.Equal(0, CountMessageFrames(transport.BinariesFor(7)));
                Assert.Equal(1, sceneCount);
                Assert.Equal("/test", sceneTopic);
                Assert.Equal(1, transport.BinariesFor(7)[0][14]);
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public void PausedScrubDebouncePlayInvalidationAndLateBackfillWorkTogether()
        {
            const ulong second = 1_000_000_000UL;
            var tmp = CreateTempTimedMcap(1 * second, 10 * second, 20 * second, 40 * second);
            var transport = new RecordingReplayTransport();
            var clock = new ManualClock();
            var sceneCount = 0;
            using var rt = new FoxgloveRuntime(transport, clock, new DefaultSchemaRegistry());
            try
            {
                rt.EnableReplay(tmp);
                rt.OnReplayMessage += (_, _) => sceneCount++;
                rt.Start("scrub-debounce", "127.0.0.1", 0);

                var replayChannelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
                transport.Connect(7);
                transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":" + replayChannelId + "}]}");
                transport.ClearBinaries(7);

                transport.Binary(7, BuildPlaybackControlRequest(1, true, 40 * second));
                rt.Tick();
                clock.AdvanceNs(100_000_000UL);
                rt.Tick();
                Assert.Equal(0, CountMessageFrames(transport.BinariesFor(7)));

                transport.Binary(7, BuildPlaybackControlRequest(1, true, 20 * second));
                rt.Tick();
                clock.AdvanceNs(100_000_000UL);
                rt.Tick();
                Assert.Equal(0, CountMessageFrames(transport.BinariesFor(7)));

                clock.AdvanceNs(ReplayController.ScrubHistoryDebounceNs - 100_000_000UL);
                rt.Tick();
                Assert.Equal(new[] { 1 * second, 10 * second, 20 * second }, MessageLogTimes(transport.BinariesFor(7)));
                Assert.True(sceneCount >= 2);

                transport.Binary(7, BuildPlaybackControlRequest(0, false, 0));
                rt.Tick();
                transport.ClearBinaries(7);

                transport.Binary(7, BuildPlaybackControlRequest(1, true, 40 * second));
                rt.Tick();
                clock.AdvanceNs(ReplayController.ScrubHistoryDebounceNs);
                rt.Tick();
                Assert.Equal(new[] { 10 * second, 20 * second, 40 * second }, MessageLogTimes(transport.BinariesFor(7)));

                transport.Connect(8);
                transport.ClearBinaries(8);
                transport.Text(8, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":101,\"channelId\":" + replayChannelId + "}]}");
                Assert.Equal(0, CountMessageFrames(transport.BinariesFor(8)));
                clock.AdvanceNs(ReplayController.ScrubHistoryDebounceNs);
                rt.Tick();
                Assert.Equal(new[] { 10 * second, 20 * second, 40 * second }, MessageLogTimes(transport.BinariesFor(8)));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public void ReplayLifecyclePreservesSingleHandlerBase64SchemaLiveSuppressionAndDataPriority()
        {
            var handlerCount = 0;
            using (var rt = new FoxgloveRuntime(new RecordingReplayTransport(), new ManualClock(), new DefaultSchemaRegistry()))
            {
                rt.OnReplayMessage += (_, _) => handlerCount++;
                rt.Start("no-accum", "127.0.0.1", 0);
                rt.Stop();
                rt.Start("no-accum", "127.0.0.1", 0);
                rt.Stop();
                rt.Start("no-accum", "127.0.0.1", 0);
                rt.FireReplayForTests("/tf", Array.Empty<byte>());
            }
            Assert.Equal(1, handlerCount);

            var schemaBytes = new byte[] { 0x0A, 0x05, (byte)'s', (byte)'c', (byte)'e', (byte)'n', (byte)'e', 0xFF };
            var expectedSchema = Convert.ToBase64String(schemaBytes);
            var tmp = Path.GetTempFileName();
            var transport = new RecordingReplayTransport();
            var received = 0;
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Truncate, FileAccess.Write))
                using (var rec = new McapRecorder(fs))
                {
                    rec.AddChannel(1, "/scene", "protobuf", "foxglove.SceneUpdate", "protobuf", expectedSchema);
                    rec.WriteMessage(1, 1_000_000UL, new byte[] { 0x12, 0x00 });
                    rec.WriteMessage(1, 2_000_000UL, new byte[] { 0x12, 0x01 });
                    rec.Close();
                }

                using var rt = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
                rt.EnableReplay(tmp);
                rt.SetReplayLiveSuppression(true);
                rt.OnReplayMessage += (_, _) => received++;
                rt.Start("replay-proto", "127.0.0.1", 0);

                var advertised = FindChannel(transport.SentTexts, "/scene");
                Assert.NotNull(advertised);
                Assert.Equal("protobuf", (string)advertised["encoding"]);
                Assert.Equal("protobuf", (string)advertised["schemaEncoding"]);
                Assert.Equal(expectedSchema, (string)advertised["schema"]);

                var textCountBefore = transport.SentTexts.Count;
                rt.RegisterChannel(new AdvertiseChannel { Id = 42, Topic = "/live", Encoding = "json", SchemaName = "", Schema = "" });
                Assert.Equal(textCountBefore, transport.SentTexts.Count);

                transport.Connect(7);
                var replayChannelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
                transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":" + replayChannelId + "}]}");
                transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":420,\"channelId\":42}]}");
                transport.ClearBinaries(7);
                rt.Publish(42, Encoding.UTF8.GetBytes("{}"), 123UL);
                Assert.Equal(0, CountMessageFrames(transport.BinariesFor(7)));

                transport.ResetPriorityCounters();
                rt.ReplayPlay();
                for (var i = 0; i < 200 && received < 2; i++)
                {
                    Thread.Sleep(5);
                    rt.Tick();
                }
                Assert.Equal(2, received);
                Assert.True(transport.DataBinaryCount > 0);
                Assert.Equal(0, transport.ControlBinaryCount);
                Assert.True(transport.DataBroadcastBinaryCount > 0);
                Assert.Equal(0, transport.ControlBroadcastBinaryCount);
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public void ReplayHardeningEnforcesChunkBoundsHistoryCapClockRestartAndDisableCleanup()
        {
            using (var ms = new MemoryStream())
            {
                using (var writer = new McapWriter(ms, leaveOpen: true))
                {
                    writer.WriteChunk(0, 0, 64UL * 1024 * 1024 + 1UL, 0, "", 1, new byte[] { 0 });
                }
                ms.Position = 0;
                var reader = new McapReader(ms);
                Assert.Throws<InvalidDataException>(() => reader.ReadChunkRecords(0, 0, out _));
            }

            Assert.Throws<InvalidDataException>(() => McapCompression.Decompress("", new byte[] { 1 }, 2));
            Assert.Throws<InvalidDataException>(() => McapCompression.Decompress("lz4", McapCompression.Compress("lz4", new byte[] { 1, 2, 3 }), 5));
            Assert.Throws<InvalidDataException>(() => McapCompression.Decompress("zstd", McapCompression.Compress("zstd", new byte[] { 1, 2, 3 }), 5));

            var tmp = Path.GetTempFileName();
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Truncate, FileAccess.Write))
                using (var recorder = new McapRecorder(fs))
                {
                    recorder.AddChannel(1, "/cap", "json", "", "", "");
                    for (var i = 1; i <= 6000; i++)
                        recorder.WriteMessage(1, (ulong)i, Encoding.UTF8.GetBytes("{\"i\":" + i + "}"));
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(tmp);
                var result = new List<McapMessage>();
                engine.History(0UL, ulong.MaxValue, result, 100);
                Assert.Equal(100, result.Count);
                Assert.True(result[0].LogTime >= 5901UL);
                Assert.Equal(6000UL, result[result.Count - 1].LogTime);
            }
            finally
            {
                File.Delete(tmp);
            }

            var clock = new PlaybackClock();
            var t0 = new DateTime(2026, 5, 13, 12, 0, 0, DateTimeKind.Utc);
            clock.EnableRange(1000UL, 2000UL);
            clock.Tick(t0);
            clock.Play();
            clock.Tick(t0.AddSeconds(1));
            Assert.Equal(3, clock.ToState(false, "ended").Status);
            clock.Play();
            Assert.Equal(1000UL, clock.NowNs);
            Assert.Equal(0, clock.ToState(false, "restart").Status);

            using (var truncatedEngine = new McapReplayEngine())
            {
                var header = new byte[9];
                header[0] = McapWriter.OpcodeMessage;
                header[1] = 16;
                SetPrivateField(truncatedEngine, "_summary", new McapFileSummary
                {
                    Statistics = new McapStatistics { MessageStartTime = 0, MessageEndTime = 10 },
                    ChunkIndexes = new List<McapChunkIndex> { new McapChunkIndex { MessageStartTime = 0, MessageEndTime = 10 } }
                });
                SetPrivateField(truncatedEngine, "_currentChunkIdx", 0);
                SetPrivateField(truncatedEngine, "_currentUncompressed", header);
                SetPrivateField(truncatedEngine, "_readOffset", 0);
                typeof(McapReplayEngine).GetProperty("IsLoaded").SetValue(truncatedEngine, true);
                typeof(McapReplayEngine).GetProperty("CanSeek").SetValue(truncatedEngine, true);
                typeof(McapReplayEngine).GetProperty("EndTimeNs").SetValue(truncatedEngine, 10UL);
                typeof(McapReplayEngine).GetProperty("CurrentStatus").SetValue(truncatedEngine, McapReplayEngine.Status.Playing);
                Assert.Throws<InvalidDataException>(() => truncatedEngine.Tick(10));
            }

            using (var controller = new ReplayController(new NoopLogger(), null, null))
            {
                SetPrivateField(controller, "_summarySchemas", new Dictionary<ushort, McapSchema> { [1] = new McapSchema { Id = 1 } });
                SetPrivateField(controller, "_channelTopicMap", new Dictionary<ushort, string> { [1] = "/old" });
                controller.Disable();
                Assert.Null(typeof(ReplayController).GetField("_summarySchemas", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller));
                Assert.Null(typeof(ReplayController).GetField("_channelTopicMap", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller));
            }
        }

        [Fact]
        public void ReplayClassificationAndPoseOwnershipArbitrationFollowPriorityRules()
        {
            var context = new ReplayMessageContext(42, "/renamed", "protobuf", "foxglove.FrameTransform", "protobuf", 123, 100, new byte[] { 1, 2, 3 });
            Assert.Equal((42U, "/renamed", 3), (context.ChannelId, context.Topic, context.Payload.Length));

            Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "foxglove.FrameTransform", "protobuf"));
            Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "foxglove.FrameTransforms", "protobuf"));
            Assert.Equal(ReplayChannelBehavior.ScenePrimitivePose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "foxglove.SceneUpdate", "protobuf"));
            Assert.Equal(ReplayChannelBehavior.Unclassified, ReplayChannelBehaviorClassifier.ClassifyChannel("json", "", ""));
            Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyJsonPayload("{\"child_frame_id\":\"Cube\",\"translation\":{\"x\":1},\"rotation\":{\"w\":1}}"));
            Assert.Equal(ReplayChannelBehavior.ScenePrimitivePose, ReplayChannelBehaviorClassifier.ClassifyJsonPayload("{\"entities\":[{\"id\":\"Cube\",\"cubes\":[{\"pose\":{}}]}]}"));
            Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/tf"));
            Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/tf_static"));
            Assert.Equal(ReplayChannelBehavior.ScenePrimitivePose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/scene"));
            Assert.Equal(ReplayChannelBehavior.NonPose, ReplayChannelBehaviorClassifier.ClassifyChannel("cdr", "", "", "/tf"));
            Assert.Equal(ReplayChannelBehavior.Unclassified, ReplayChannelBehaviorClassifier.ClassifyChannel("json", "", "", "/scene"));

            var scenePose = ReplayPoseSample.CreatePosition(1, 2, 3);
            var framePose = ReplayPoseSample.CreatePosition(4, 5, 6);
            var arbiter = new ReplayPoseOwnershipArbiter();

            Assert.Equal(ReplayPoseOwnershipDecisionKind.Hold, arbiter.OfferPose(101, 20, ReplayChannelBehavior.ScenePrimitivePose, 100, scenePose).Kind);
            var locked = arbiter.OfferPose(101, 10, ReplayChannelBehavior.FrameTransformPose, 100, framePose);
            Assert.Equal((ReplayPoseOwnershipDecisionKind.Apply, 10U), (locked.Kind, locked.OwnerChannelId));
            Assert.Empty(arbiter.EndInitDeferral());

            var skippedFirst = arbiter.OfferPose(101, 20, ReplayChannelBehavior.ScenePrimitivePose, 101, scenePose);
            Assert.True(skippedFirst.Kind == ReplayPoseOwnershipDecisionKind.Skip && skippedFirst.ShouldReportContention);
            var skippedSecond = arbiter.OfferPose(101, 20, ReplayChannelBehavior.ScenePrimitivePose, 102, scenePose);
            Assert.True(skippedSecond.Kind == ReplayPoseOwnershipDecisionKind.Skip && !skippedSecond.ShouldReportContention);

            var sceneOnly = new ReplayPoseOwnershipArbiter();
            sceneOnly.OfferPose(202, 30, ReplayChannelBehavior.ScenePrimitivePose, 100, scenePose);
            Assert.Equal(30U, Assert.Single(sceneOnly.EndInitDeferral()).OwnerChannelId);
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, sceneOnly.OfferPose(202, 30, ReplayChannelBehavior.ScenePrimitivePose, 101, framePose).Kind);

            var competing = new ReplayPoseOwnershipArbiter();
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, competing.OfferPose(303, 50, ReplayChannelBehavior.FrameTransformPose, 100, scenePose).Kind);
            Assert.Equal(50U, competing.OfferPose(303, 51, ReplayChannelBehavior.FrameTransformPose, 100, framePose).OwnerChannelId);
            competing.Reset();
            Assert.Equal(51U, competing.OfferPose(303, 51, ReplayChannelBehavior.FrameTransformPose, 100, framePose).OwnerChannelId);
        }

        private static string CreateTempTimedMcap(params ulong[] logTimesNs)
        {
            var tmp = Path.GetTempFileName();
            using (var fs = new FileStream(tmp, FileMode.Truncate, FileAccess.Write))
            using (var rec = new McapRecorder(fs))
            {
                rec.AddChannel(1, "/test", "json", "", "", "");
                foreach (var logTimeNs in logTimesNs)
                    rec.WriteMessage(1, logTimeNs, Encoding.UTF8.GetBytes("{\"v\":" + logTimeNs + "}"));
                rec.Close();
            }
            return tmp;
        }

        private static byte[] BuildPlaybackControlRequest(byte command, bool hasSeek, ulong seekNs)
        {
            var frame = new byte[19 + RequestIdBytes.Length];
            frame[0] = ClientOpcode.PlaybackControlRequest;
            frame[1] = command;
            BinaryEncoding.WriteF32LE(frame, 2, 1f);
            frame[6] = hasSeek ? (byte)1 : (byte)0;
            BinaryEncoding.WriteU64LE(frame, 7, seekNs);
            BinaryEncoding.WriteU32LE(frame, 15, (uint)RequestIdBytes.Length);
            Buffer.BlockCopy(RequestIdBytes, 0, frame, 19, RequestIdBytes.Length);
            return frame;
        }

        private static int CountOpcode(IReadOnlyList<byte[]> frames, byte opcode)
        {
            var count = 0;
            foreach (var frame in frames)
                if (frame.Length > 0 && frame[0] == opcode)
                    count++;
            return count;
        }

        private static int CountMessageFrames(IReadOnlyList<byte[]> frames)
        {
            var count = 0;
            foreach (var frame in frames)
                if (BinaryEncoding.TryDecodeServerMessageData(frame, out _, out _, out _))
                    count++;
            return count;
        }

        private static List<ulong> MessageLogTimes(IReadOnlyList<byte[]> frames)
        {
            var list = new List<ulong>();
            foreach (var frame in frames)
                if (BinaryEncoding.TryDecodeServerMessageData(frame, out _, out var logTime, out _))
                    list.Add(logTime);
            return list;
        }

        private static JObject FindChannel(IEnumerable<string> texts, string topic)
        {
            foreach (var text in texts)
            {
                var obj = JObject.Parse(text);
                if ((string)obj["op"] != "advertise")
                    continue;
                foreach (JObject ch in (JArray)obj["channels"])
                    if ((string)ch["topic"] == topic)
                        return ch;
            }
            return null;
        }

        private static void SetPrivateField(object target, string name, object value)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private sealed class NoopLogger : IFoxgloveLogger
        {
            public void LogWarning(string message) { }
            public void LogError(string message) { }
        }

        private sealed class ManualClock : IFoxgloveClock
        {
            private ulong _nowNs;
            public ulong NowNs => _nowNs;
            public void AdvanceNs(ulong deltaNs) => _nowNs += deltaNs;
        }

        private sealed class RecordingReplayTransport : IFoxgloveTransport, IPrioritizedFoxgloveTransport, IReplayResettableFoxgloveTransport
        {
            private readonly object _gate = new object();
            private readonly Dictionary<uint, List<byte[]>> _binaries = new Dictionary<uint, List<byte[]>>();
            public List<string> SentTexts { get; } = new List<string>();
            public int ClearDataQueuesCount { get; private set; }
            public int DataBinaryCount { get; private set; }
            public int ControlBinaryCount { get; private set; }
            public int DataBroadcastBinaryCount { get; private set; }
            public int ControlBroadcastBinaryCount { get; private set; }
            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Dispose() { }
            public void BroadcastText(string json) { lock (_gate) SentTexts.Add(json); }
            public void SendText(uint clientId, string json) { lock (_gate) SentTexts.Add(json); }
            public void BroadcastBinary(byte[] data) { lock (_gate) ControlBroadcastBinaryCount++; }
            public void BroadcastDataBinary(byte[] data) { lock (_gate) DataBroadcastBinaryCount++; }
            public void SendBinary(uint clientId, byte[] data) { lock (_gate) { ControlBinaryCount++; AddBinary(clientId, data); } }
            public void SendDataBinary(uint clientId, byte[] data) { lock (_gate) { DataBinaryCount++; AddBinary(clientId, data); } }
            public void ClearDataQueues() { lock (_gate) ClearDataQueuesCount++; }
            public void ClearBinaries(uint clientId) { lock (_gate) { if (_binaries.TryGetValue(clientId, out var list)) list.Clear(); } }
            public IReadOnlyList<byte[]> BinariesFor(uint clientId) { lock (_gate) return _binaries.TryGetValue(clientId, out var list) ? list.ToArray() : Array.Empty<byte[]>(); }
            public void ResetPriorityCounters() { lock (_gate) { DataBinaryCount = ControlBinaryCount = DataBroadcastBinaryCount = ControlBroadcastBinaryCount = 0; } }
            public void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
            public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Binary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);

            private void AddBinary(uint clientId, byte[] data)
            {
                if (!_binaries.TryGetValue(clientId, out var list))
                    _binaries[clientId] = list = new List<byte[]>();
                list.Add(data);
            }
        }
    }
}
