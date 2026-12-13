// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Behavioral regression tests for replay hard-cap lookahead probing and Remote MCAP origin policy refresh.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit
{
    public sealed class SecurityReviewHardCapAndOriginTests
    {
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
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ReplayHardCapPreservesOverflowingEarlierBurstsAndCrossChunkOverlap()
        {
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
        public void ReplayHardCapProbe_ReclaimsDedupKeysEnforcesPayloadBudgetAndAccountsScannedRecords()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-probe-budget-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var writer = new McapRecorder(stream, new ConsoleLogger(), chunkSizeBytes: 1024 * 1024))
                {
                    writer.AddChannel(1, "/budget", "json", "b.Msg", "jsonschema", "{}");
                    for (var i = 0; i < 4096; i++)
                        writer.WriteMessage(1, 20UL, BitConverter.GetBytes(20000 + i));
                    for (var i = 0; i < 20; i++)
                    {
                        var buf = new byte[1024];
                        BitConverter.GetBytes(10000 + i).CopyTo(buf, 0);
                        writer.WriteMessage(1, 10UL, buf);
                    }
                    var earliest = new byte[1024];
                    BitConverter.GetBytes(5000).CopyTo(earliest, 0);
                    writer.WriteMessage(1, 5UL, earliest);
                    writer.Close();
                }

                using var engine = new McapReplayEngine
                {
                    MaxMessagesPerTick = 100,
                    MaxHistoryPayloadBytes = 4096
                };
                engine.Load(path);
                engine.Play();

                var probeField = typeof(McapReplayEngine).GetField("_hardCapProbe", BindingFlags.NonPublic | BindingFlags.Instance);
                var probe = Assert.IsType<McapReplayHardCapProbe>(probeField!.GetValue(engine));
                var totalScanned = 0;
                var times = new List<ulong>(4117);
                var ids = new HashSet<int>();

                for (var step = 0; step < 30 && engine.CurrentStatus != McapReplayEngine.Status.Ended; step++)
                {
                    var batch = engine.Tick(30UL);
                    Assert.InRange(batch.Count, 0, 4096);
                    Assert.InRange(engine.LastTickScannedRecordCount, 0, 8193);
                    Assert.True(probe.CollectedPayloadBytes <= 4096);
                    totalScanned += engine.LastTickScannedRecordCount;
                    foreach (var m in batch)
                    {
                        if (times.Count > 0)
                            Assert.True(m.LogTime >= times[times.Count - 1]);
                        times.Add(m.LogTime);
                        Assert.True(ids.Add(BitConverter.ToInt32(m.Data, 0)));
                    }
                }

                Assert.Equal(McapReplayEngine.Status.Ended, engine.CurrentStatus);
                Assert.Equal(4117, ids.Count);
                Assert.Equal(5UL, times[0]);
                Assert.Equal(10UL, times[1]);
                Assert.Equal(10UL, times[20]);
                Assert.Equal(20UL, times[21]);
                Assert.True(totalScanned > 4117, "Lookahead header scans must be accounted in LastTickScannedRecordCount.");
                Assert.Equal(0, probe.PreEmittedKeyCount);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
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
#if MANAGER_PRODUCTION_BOUNDARY

        [Fact]
        public async Task RemoteMcapManager_RefreshAppliesOriginPolicyChangesToLiveHttpServer()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-mgr-origin-" + Guid.NewGuid().ToString("N") + ".mcap");
            var manager = new Unity.FoxgloveSDK.Components.FoxgloveManager();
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
                manager.SetTimeForTest(10d);
                manager.ConfigureRemoteForTest(path, port);
                manager.ConfigureRemoteOriginsForTest(true, "https://custom.example");
                manager.StartRemoteForTest();
                Assert.True(manager.RemoteRunningForTest);

                using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
                {
                    BaseAddress = new Uri(manager.RemoteOptionsForTest.BaseUrl),
                    Timeout = TimeSpan.FromSeconds(10)
                };
                var route = manager.RemoteOptionsForTest.DirectFileRoute;

                using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                {
                    req.Headers.Add("Origin", "https://app.foxglove.dev");
                    using var resp = await client.SendAsync(req);
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    Assert.Equal("https://app.foxglove.dev", resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
                }
                using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                {
                    req.Headers.Add("Origin", "https://custom.example");
                    using var resp = await client.SendAsync(req);
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                }

                manager.SetTimeForTest(12d);
                manager.ConfigureRemoteOriginsForTest(false);
                manager.RefreshRemoteForTest();
                Assert.True(manager.RemoteRunningForTest);

                using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                {
                    req.Headers.Add("Origin", "https://app.foxglove.dev");
                    using var resp = await client.SendAsync(req);
                    Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                    Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
                }
                using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                {
                    req.Headers.Add("Origin", "https://custom.example");
                    using var resp = await client.SendAsync(req);
                    Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                }
                using (var localResp = await client.GetAsync(route))
                {
                    Assert.Equal(HttpStatusCode.OK, localResp.StatusCode);
                }
            }
            finally
            {
                manager.StopSidecarsForTest();
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
#endif

        private static int GetFreeLoopbackPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        [Fact]
        public void ReplayController_HardCapSplitAcrossTicks_PreservesBatchCompletedAndTfPoseOwnershipConvergence()
        {
            // 1. Normal group (<= 4096): Scene + 200 fillers + TF at T=1_000_000 stay in one tick so TF wins before BatchCompleted.
            var normalPose = RunControllerPoseScenario(fillerCount: 200, out var normalTicks, out var normalDeferredFlushed, out var normalLaterSceneSkipped);
            Assert.Equal(1, normalTicks);
            Assert.Equal(0, normalDeferredFlushed);
            Assert.True(normalLaterSceneSkipped);
            Assert.Equal(5f, normalPose.PositionX);

            // 2. Hard-cap split group (> 4096): Scene lands in Tick 1 and TF lands in Tick 2, then TF takes permanent ownership.
            var splitPose = RunControllerPoseScenario(fillerCount: 4096, out var splitTicks, out var splitDeferredFlushed, out var splitLaterSceneSkipped);
            Assert.True(splitTicks >= 2, $"Expected hard cap to split >4096 equal-timestamp messages across ticks, got {splitTicks}.");
            Assert.Equal(1, splitDeferredFlushed);
            Assert.True(splitLaterSceneSkipped);
            Assert.Equal(5f, splitPose.PositionX);
        }

        private static ReplayPoseSample RunControllerPoseScenario(
            int fillerCount,
            out int ticksAtBurstTimestamp,
            out int deferredSceneFlushes,
            out bool laterSceneSkipped)
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-sec-batch-pose-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(path))
                using (var recorder = new McapRecorder(fs, new ConsoleLogger(), chunkSizeBytes: 512 * 1024))
                {
                    recorder.AddChannel(1, "/scene", "json", "foxglove.SceneUpdate", "jsonschema", "{}");
                    recorder.AddChannel(2, "/filler", "json", "test.Filler", "jsonschema", "{}");
                    recorder.AddChannel(3, "/tf", "json", "foxglove.FrameTransform", "jsonschema", "{}");

                    // At T=1_000_000: Scene first, then fillers, then TF last.
                    recorder.WriteMessage(1, 1_000_000UL, BitConverter.GetBytes(1f));
                    for (var i = 0; i < fillerCount; i++)
                        recorder.WriteMessage(2, 1_000_000UL, new byte[] { 1 });
                    recorder.WriteMessage(3, 1_000_000UL, BitConverter.GetBytes(5f));

                    // At T=2_000_000: subsequent Scene pose that must be skipped once TF owns the transform.
                    recorder.WriteMessage(1, 2_000_000UL, BitConverter.GetBytes(9f));
                    recorder.Close();
                }

                const int transformKey = 42;
                var arbiter = new ReplayPoseOwnershipArbiter();
                var currentPose = default(ReplayPoseSample);
                var flushed = 0;
                var skippedLaterScene = false;
                var batchEvents = 0;

                using var transport = new NullReplayTransport();
                using var session = new FoxgloveSession("replay-hardcap-batch-test", transport);
                using var controller = new ReplayController(new ConsoleLogger(), null, null);
                controller.OnReplayMessageContext += ctx =>
                {
                    if (ctx.Topic == "/scene")
                    {
                        var x = BitConverter.ToSingle(ctx.Payload, 0);
                        var decision = arbiter.OfferPose(
                            transformKey,
                            ctx.ChannelId,
                            ReplayChannelBehavior.ScenePrimitivePose,
                            ctx.LogTimeNs,
                            ReplayPoseSample.CreatePosition(x, 0f, 0f));
                        if (decision.Kind == ReplayPoseOwnershipDecisionKind.Apply)
                            currentPose = decision.Pose;
                        else if (ctx.LogTimeNs == 2_000_000UL && decision.Kind == ReplayPoseOwnershipDecisionKind.Skip)
                            skippedLaterScene = true;
                    }
                    else if (ctx.Topic == "/tf")
                    {
                        var x = BitConverter.ToSingle(ctx.Payload, 0);
                        var decision = arbiter.OfferPose(
                            transformKey,
                            ctx.ChannelId,
                            ReplayChannelBehavior.FrameTransformPose,
                            ctx.LogTimeNs,
                            ReplayPoseSample.CreatePosition(x, 0f, 0f));
                        if (decision.Kind == ReplayPoseOwnershipDecisionKind.Apply)
                            currentPose = decision.Pose;
                    }
                };
                controller.OnReplayBatchCompleted += _ =>
                {
                    batchEvents++;
                    if (!arbiter.IsDeferralActive)
                        return;
                    foreach (var decision in arbiter.EndInitDeferral())
                    {
                        flushed++;
                        currentPose = decision.Pose;
                    }
                };

                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                controller.RegisterChannels(session);
                controller.Play();

                // Pump T=1_000_000 until all burst messages are delivered.
                ticksAtBurstTimestamp = 0;
                for (var step = 0; step < 10; step++)
                {
                    var before = batchEvents;
                    controller.Tick(session, 1_000_000UL);
                    controller.DrainReplayCallbacks();
                    if (batchEvents > before)
                        ticksAtBurstTimestamp++;
                    else
                        break;
                }

                // Pump T=2_000_000 to verify TF retains permanent pose ownership against later Scene poses.
                controller.Tick(session, 2_000_000UL);
                controller.DrainReplayCallbacks();

                deferredSceneFlushes = flushed;
                laterSceneSkipped = skippedLaterScene;
                return currentPose;
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        private sealed class NullReplayTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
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
