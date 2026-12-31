// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Bounded replay queue, coordinate-mode scan, cursor escaping, and reentrant drain tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Sensors.Lidar;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayQueueDrainTests
    {
        /// <summary>BoundedEventQueue clears counters and ReplayCoordinateModeGuard scans past matching channels.</summary>
                [Fact]
                public void BoundedEventQueueClearAndCoordinateModeMismatchScanHold()
                {
                    var queue = new BoundedEventQueue<byte[]>(maxFrames: 1, maxBytes: 3, measureBytes: item => item?.Length ?? 0);
                    Assert.True(queue.TryEnqueue(new byte[3], out _));
                    Assert.False(queue.TryEnqueue(new byte[2], out var overflow));
                    Assert.Equal(1, overflow.DroppedCount);
                    Assert.Equal(2, overflow.DroppedBytes);
                    queue.Clear();
                    Assert.Equal(0, queue.Count);
                    Assert.Equal(0, queue.QueuedBytes);
                    Assert.Equal(0, queue.DroppedCount);
                    Assert.Equal(0, queue.DroppedBytes);

                    var channels = new[]
                    {
                        new McapChannel { Id = 1, Topic = "/ok", MessageEncoding = "json", Metadata = new Dictionary<string, string> { ["coordinate_mode"] = "unity" } },
                        new McapChannel { Id = 2, Topic = "/bad", MessageEncoding = "json", Metadata = new Dictionary<string, string> { ["coordinate_mode"] = "ros" } }
                    };
                    var warning = ReplayCoordinateModeGuard.FindMismatch(channels, "unity", "fixture.mcap");
                    Assert.Contains("ros", warning, StringComparison.Ordinal);
                }

        /// <summary>Recording Disable detaches session demand, ReplayCursorState escapes control chars, and schema sidecar cleanup preserves published dir.</summary>
                [Fact]
                public void RecordingDisableCursorJsonEscapingAndSchemaSidecarCleanupHold()
                {
                    var tempRoot = Path.Combine(Path.GetTempPath(), "u2f-w4b3-ctrl-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tempRoot);
                    try
                    {
                        using var session = new FoxgloveSession("disable-test", new NoopTransport());
                        var parameters = new FoxgloveParameterStore(new NoopLogger());
                        using var controller = new RecordingController(new NoopLogger(), new SystemClock());
                        var channel = new AdvertiseChannel { Id = 1, Topic = "/rec", Encoding = "json", SchemaName = "Rec.Msg", SchemaEncoding = "jsonschema", Schema = "{}" };
                        session.RegisterChannel(channel);
                        controller.Enable(Path.Combine(tempRoot, "rec.mcap"));
                        controller.AttachToSession(parameters, session);
                        Assert.True(session.HasChannelDemand(channel.Id));

                        controller.Disable();
                        Assert.False(controller.IsEnabled);
                        Assert.False(session.HasChannelDemand(channel.Id));

                        var rawMsg = "line1\nline2\t\b\f\r\0";
                        Assert.Equal(rawMsg, (string)JObject.Parse(ReplayCursorState.Unavailable(rawMsg).ToJson())["message"]);

                        var evidenceRoot = Path.Combine(tempRoot, "evidence");
                        WriteEvidence(evidenceRoot, "Terun", "terun.manifest.json", "{}");
                        WriteEvidence(evidenceRoot, "Terun", "terun.manifest.hash", "terun-hash");
                        WriteEvidence(evidenceRoot, "Terun", "terun.manifest.report.json", "{}");
                        WriteEvidence(evidenceRoot, "Terun", "TerunSchemaInfo.g.cs", "// generated");
                        WriteEvidence(evidenceRoot, "Terun", "terun.generation-descriptor.json", "{}");
                        WriteEvidence(evidenceRoot, "Unity2Foxglove", "unity2foxglove.schema-manifest.json", "{}");
                        WriteEvidence(evidenceRoot, "Unity2Foxglove", "unity2foxglove.schema-manifest.hash", "sdk-hash");
                        WriteEvidence(evidenceRoot, "Unity2Foxglove", "unity2foxglove.schema-manifest.report.json", "{}");

                        var result = SchemaEvidenceSidecarWriter.WriteSidecar(Path.Combine(tempRoot, "rec.mcap"), evidenceRoot, SchemaIdentityMode.Strict, requireComplete: true);
                        Assert.True(result.Success);
                        Assert.True(Directory.Exists(result.SidecarDirectory));
                        SchemaEvidenceSidecarWriter.CleanupStagedSidecar(result);
                        Assert.True(string.IsNullOrEmpty(result.TemporaryDirectory));
                        Assert.True(Directory.Exists(result.SidecarDirectory));
                    }
                    finally { try { Directory.Delete(tempRoot, recursive: true); } catch { } }
                }

        /// <summary>ReplayController and ReplayOrchestrator handle reentrant fire, EndInitDeferral snapshots, multi-subscribe, unsubscribe, and detach cleanly.</summary>
                [Fact]
                public void ReplayDelegateCachingReentrantDrainOrchestratorAndInitDeferralHold()
                {
                    using var controller = new ReplayController(new NoopLogger(), null, null);
                    var order = new List<string>();
                    var reentered = false;
                    controller.OnReplayMessageContext += _ =>
                    {
                        order.Add("first");
                        if (!reentered) { reentered = true; controller.FireContextForTests(NewContext("/reenter")); }
                    };
                    controller.OnReplayMessageContext += _ => order.Add("second");
                    controller.FireContextForTests(NewContext("/orig"));
                    Assert.Equal(new[] { "first", "second", "first", "second" }, order);

                    var arbiter = new ReplayPoseOwnershipArbiter();
                    Assert.Equal(ReplayPoseOwnershipDecisionKind.Hold, arbiter.OfferPose(101, 10, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(1, 2, 3)).Kind);
                    var resolved = arbiter.EndInitDeferral();
                    Assert.Single(resolved);
                    Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, resolved[0].Kind);
                    var later = arbiter.OfferPose(101, 10, ReplayChannelBehavior.ScenePrimitivePose, 200, ReplayPoseSample.CreatePosition(4, 5, 6));
                    Assert.True(later.Kind == ReplayPoseOwnershipDecisionKind.Apply && later.OwnerChannelId == 10);
                    Assert.Single(resolved);

                    using var multi = new ReplayController(new NoopLogger(), null, null);
                    var msgs = new List<string>();
                    var ctxs = new List<string>();
                    var batches = new List<string>();
                    Action<string, byte[]> m1 = (_, _) => msgs.Add("m1"); Action<string, byte[]> m2 = (_, _) => msgs.Add("m2");
                    Action<ReplayMessageContext> c1 = _ => ctxs.Add("c1"); Action<ReplayMessageContext> c2 = _ => ctxs.Add("c2");
                    Action<ReplayBatchContext> b1 = _ => batches.Add("b1"); Action<ReplayBatchContext> b2 = _ => batches.Add("b2");
                    multi.OnReplayMessage += m1; multi.OnReplayMessage += m2;
                    multi.OnReplayMessageContext += c1; multi.OnReplayMessageContext += c2;
                    multi.OnReplayBatchCompleted += b1; multi.OnReplayBatchCompleted += b2;
                    multi.FireForTests("/t", new byte[] { 1 });
                    Assert.Equal(new[] { "m1", "m2" }, msgs);
                    msgs.Clear();
                    ctxs.Clear();
                    multi.FireContextForTests(NewContext("/c"));
                    Assert.Equal(new[] { "c1", "c2" }, ctxs);
                    ctxs.Clear();
                    multi.FireBatchCompletedForTests(new ReplayBatchContext(100, 0, 1, "t", 1));
                    Assert.Equal(new[] { "b1", "b2" }, batches);

                    multi.OnReplayMessage -= m1; multi.OnReplayMessageContext -= c1; multi.OnReplayBatchCompleted -= b1;
                    msgs.Clear(); ctxs.Clear(); batches.Clear();
                    multi.FireForTests("/t", new byte[] { 2 });
                    Assert.Equal(new[] { "m2" }, msgs);
                    msgs.Clear();
                    ctxs.Clear();
                    multi.FireContextForTests(NewContext("/c"));
                    Assert.Equal(new[] { "c2" }, ctxs);
                    ctxs.Clear();
                    multi.FireBatchCompletedForTests(new ReplayBatchContext(200, 0, 1, "t", 1));
                    Assert.Equal(new[] { "b2" }, batches);

                    var orch = new ReplayOrchestrator(new NoopLogger());
                    var orchCtx = new List<string>();
                    Action<ReplayMessageContext> oc1 = _ => orchCtx.Add("o1");
                    Action<ReplayMessageContext> oc2 = _ => orchCtx.Add("o2");
                    orch.OnReplayMessageContext += oc1;
                    orch.OnReplayMessageContext += oc2;
                    orch.Attach(multi, null);
                    Assert.Throws<InvalidOperationException>(() => orch.Attach(multi, null));
                    multi.FireContextForTests(NewContext("/o1"));
                    Assert.Equal(new[] { "o1", "o2" }, orchCtx);
                    orch.OnReplayMessageContext -= oc1;
                    orchCtx.Clear();
                    multi.FireContextForTests(NewContext("/o2"));
                    Assert.Equal(new[] { "o2" }, orchCtx);
                    orch.Detach(multi);
                    orchCtx.Clear();
                    multi.FireContextForTests(NewContext("/o3"));
                    Assert.Empty(orchCtx);
                }

        private static ReplayMessageContext NewContext(string topic)
                    => new(10, topic, "json", "Msg", "json", 100, 0, Encoding.UTF8.GetBytes("ok"), 1);

        private static void WriteEvidence(string root, string group, string file, string content)
                {
                    var dir = Path.Combine(root, group);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, file), content);
                }

        private sealed class NoopLogger : IFoxgloveLogger
                {
                    public void LogWarning(string message) { }
                    public void LogError(string message) { }
                }

        private sealed class NoopTransport : IFoxgloveTransport
                {
                    public bool IsRunning { get; private set; }
                    public event Action<uint> OnClientConnected { add { } remove { } }
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived { add { } remove { } }
                    public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
                    public void Start(string host, int port) => IsRunning = true;
                    public void Stop() => IsRunning = false;
                    public void Dispose() => Stop();
                    public void BroadcastText(string json) { }
                    public void BroadcastBinary(byte[] data) { }
                    public void SendText(uint clientId, string json) { }
                    public void SendBinary(uint clientId, byte[] data) { }
                }
    }
}
