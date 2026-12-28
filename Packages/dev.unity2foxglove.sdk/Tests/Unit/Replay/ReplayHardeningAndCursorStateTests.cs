// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Behavioral tests for recording detach failure handling, replay event isolation,
//          trace line budget, pose arbiter snapshot/contention bound, Terun registry concurrency,
//          contract normalization, and replay cursor unavailable/state serialization.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    /// <summary>Covers recording/replay hardening, schema registry concurrency, and replay cursor state.</summary>
    [Trait("Domain", "Replay")]
    public sealed class ReplayHardeningAndCursorStateTests
    {
        /// <summary>RecordingController logs finalization failures and clears enabled state on DetachFromSession.</summary>
        [Fact]
        public void RecordingDetachLogsCloseFailureAndClearsRecorderState()
        {
            var logger = new CaptureLogger();
            var stream = new ThrowingStream();
            using var controller = new RecordingController(logger, new FakeClock(), null, _ => stream);
            using var session = new FoxgloveSession("detach-failure", new NoopTransport());
            var parameters = new FoxgloveParameterStore(logger);

            controller.Enable("ignored-by-factory.mcap", new McapWriterOptions { UseChunking = false }, string.Empty);
            controller.AttachToSession(parameters, session);
            stream.ThrowOnWrite = true;
            stream.ThrowOnFlush = true;

            controller.DetachFromSession();

            Assert.Single(logger.Warnings, m => m.Contains("MCAP recorder", StringComparison.OrdinalIgnoreCase));
            // Calling DetachFromSession again must not retry closing the failed recorder.
            controller.DetachFromSession();
            Assert.Single(logger.Warnings, m => m.Contains("MCAP recorder", StringComparison.OrdinalIgnoreCase));
            controller.Disable();
            Assert.False(controller.IsEnabled);
        }

        /// <summary>Replay listeners are exception-isolated in both FoxgloveRuntime and ReplayController.</summary>
        [Fact]
        public void ReplayEventsIsolateListenerExceptionsAndLogWarnings()
        {
            var tmp = CreateTempMcap();
            var logger = new CaptureLogger();
            var clock = new FakeClock();
            using var runtime = new FoxgloveRuntime(new NoopTransport(), clock, new DefaultSchemaRegistry(), logger);
            var runtimeSecondHits = 0;
            try
            {
                runtime.EnableReplay(tmp);
                runtime.OnReplayMessage += (_, _) => throw new InvalidOperationException("listener boom");
                runtime.OnReplayMessage += (_, _) => runtimeSecondHits++;
                runtime.Start("replay-isolation", "127.0.0.1", 0);
                runtime.ReplayPlay();
                clock.AdvanceNs(5_000_000UL);
                runtime.Tick();

                Assert.Equal(1, runtimeSecondHits);
                Assert.Contains(logger.Warnings, m =>
                    m.Contains("replay", StringComparison.OrdinalIgnoreCase)
                    && m.Contains("listener boom", StringComparison.Ordinal));
            }
            finally
            {
                TryDelete(tmp);
            }

            var controllerLogger = new CaptureLogger();
            using var controller = new ReplayController(controllerLogger, null, null);
            var contextSecondHits = 0;
            controller.OnReplayMessageContext += _ => throw new InvalidOperationException("context boom");
            controller.OnReplayMessageContext += _ => contextSecondHits++;
            controller.FireContextForTests(new ReplayMessageContext(
                channelId: 1,
                topic: "/replay/isolation",
                messageEncoding: "json",
                schemaName: string.Empty,
                schemaEncoding: string.Empty,
                logTimeNs: 10,
                replayStartTimeNs: 0,
                payload: Encoding.UTF8.GetBytes("{}")));

            Assert.Equal(1, contextSecondHits);
            Assert.Contains(controllerLogger.Warnings, m => m.Contains("context boom", StringComparison.Ordinal));
        }

        /// <summary>Replay trace enforces the 512-line budget and pose arbiter returns snapshots with bounded contention tracking.</summary>
        [Fact]
        public void ReplayTraceBudgetAndPoseArbiterSnapshotAndContentionBoundHold()
        {
            var previous = FoxgloveReplayTrace.Enabled;
            try
            {
                FoxgloveReplayTrace.Enabled = true;
                FoxgloveReplayTrace.ResetBudget();
                var emitted = 0;
                string last = null;
                for (var i = 0; i < 600; i++)
                {
                    if (FoxgloveReplayTrace.TryEvent("trace", i.ToString(), out var msg))
                    {
                        emitted++;
                        last = msg;
                    }
                }
                Assert.Equal(512, emitted);
                Assert.Contains("trace limit reached", last, StringComparison.Ordinal);
            }
            finally
            {
                FoxgloveReplayTrace.Enabled = previous;
                FoxgloveReplayTrace.ResetBudget();
            }

            var arbiter = new ReplayPoseOwnershipArbiter();
            arbiter.OfferPose(10, 1, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(1, 2, 3));
            var resolved = arbiter.EndInitDeferral();
            Assert.Single(resolved);
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, resolved[0].Kind);
            arbiter.Reset();
            Assert.Single(resolved);

            arbiter.OfferPose(20, 1, ReplayChannelBehavior.FrameTransformPose, 100, ReplayPoseSample.CreatePosition(0, 0, 0));
            Assert.True(arbiter.OfferPose(20, 2, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(2, 0, 0)).ShouldReportContention);
            Assert.False(arbiter.OfferPose(20, 2, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(2, 0, 0)).ShouldReportContention);
            for (ushort ch = 3; ch <= 4099; ch++)
                arbiter.OfferPose(20, ch, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(ch, 0, 0));
            Assert.True(arbiter.OfferPose(20, 2, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(2, 0, 0)).ShouldReportContention);
        }

        /// <summary>TerunSchemaInfoRegistry stays readable under concurrent registration and TerunSchemaContractInfo clamps invalid policy values.</summary>
        [Fact]
        public void SchemaRegistryConcurrencyAndContractPolicyClampingHold()
        {
            var first = CreateManifest(new string('a', 64));
            var same = CreateManifest(first.GlobalManifestHash);
            var conflict = CreateManifest(new string('b', 64));
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                Parallel.Invoke(
                    () => TerunSchemaInfoRegistry.RegisterGenerated(first),
                    () => TerunSchemaInfoRegistry.RegisterGenerated(same),
                    () => TerunSchemaInfoRegistry.RegisterGenerated(conflict),
                    () => { _ = TerunSchemaInfoRegistry.Current; });

                Assert.True(TerunSchemaInfoRegistry.HasGeneratedSchemaInfo);
                Assert.NotNull(TerunSchemaInfoRegistry.Current);
                Assert.True(TerunSchemaInfoRegistry.HasConflict);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }

            var negativeTolerance = new TerunSchemaContractInfo(
                "Type", "/topic", "schema", "json", "contract", "binding", "policy", "FixedRate", 1f, -0.5f, Array.Empty<TerunSchemaFieldInfo>());
            Assert.Equal(0f, negativeTolerance.Tolerance);

            var nanRate = new TerunSchemaContractInfo(
                "Type", "/topic", "schema", "json", "contract", "binding", "policy", "FixedRate", float.NaN, 0f, Array.Empty<TerunSchemaFieldInfo>());
            Assert.Equal(0f, nanRate.Hz);
        }

        /// <summary>ReplayController rejects replay when recording is active and ReplayCursorState explains unavailable reasons and status flags.</summary>
        [Fact]
        public void ReplayConflictDiagnosticsAndCursorStateSerializationHold()
        {
            var logger = new CaptureLogger();
            using var controller = new ReplayController(logger, new FixedRecordingState(isEnabled: true), clock: null);
            controller.Enable("ignored.mcap", SchemaIdentityMode.Off);

            Assert.False(controller.IsEnabled);
            Assert.Contains("Recording and Replay cannot both be enabled", controller.LastEnableFailureMessage, StringComparison.Ordinal);
            Assert.Contains(logger.Warnings, w => w.Contains(controller.LastEnableFailureMessage, StringComparison.Ordinal));

            var snapshot = new PlaybackClock.PlaybackStateSnapshot { Status = 1, CurrentTimeNs = 12, Speed = 1f, DidSeek = false, RequestId = "cursor" };
            var replayOff = JObject.Parse(ReplayCursorState.FromPlayback(false, true, snapshot, 10, 20).ToJson());
            Assert.False((bool)replayOff["available"]);
            Assert.Contains("Replay is not loaded", (string)replayOff["message"], StringComparison.Ordinal);

            var playbackOff = JObject.Parse(ReplayCursorState.FromPlayback(true, false, snapshot, 10, 20).ToJson());
            Assert.False((bool)playbackOff["available"]);
            Assert.Contains("Playback control is not enabled", (string)playbackOff["message"], StringComparison.Ordinal);

            var invalidRange = JObject.Parse(ReplayCursorState.FromPlayback(true, true, snapshot, 20, 10).ToJson());
            Assert.False((bool)invalidRange["available"]);
            Assert.Contains("range is invalid", (string)invalidRange["message"], StringComparison.Ordinal);

            var available = JObject.Parse(ReplayCursorState.FromPlayback(true, true, snapshot, 10, 20).ToJson());
            Assert.True((bool)available["available"] && (bool)available["replayEnabled"] && (bool)available["playbackEnabled"]);
            Assert.NotNull(available["time"]?["sec"]);
            Assert.Equal("Replay cursor state available.", (string)available["message"]);

            var playingSnap = snapshot; playingSnap.Status = 0;
            var playing = ReplayCursorState.FromPlayback(true, true, playingSnap, 10, 20);
            Assert.True(playing.Playing && !playing.Ended);

            var endedSnap = snapshot; endedSnap.Status = 3;
            var ended = ReplayCursorState.FromPlayback(true, true, endedSnap, 10, 20);
            Assert.True(!ended.Playing && ended.Ended);
        }

        private static TerunSchemaManifestInfo CreateManifest(string hash)
            => new TerunSchemaManifestInfo(
                1, "dev.unity2foxglove.sdk", "Unity2Foxglove.Terun", 1, hash, hash,
                new List<TerunSchemaTypeInfo>
                {
                    new TerunSchemaTypeInfo("Fixture", new[]
                    {
                        new TerunSchemaContractInfo("Fixture", "/fixture", "Fixture", "json", hash, hash, hash, "FixedRate", 1f, 0f, Array.Empty<TerunSchemaFieldInfo>())
                    })
                });

        private static string CreateTempMcap()
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"u2f-replay-iso-{Guid.NewGuid():N}.mcap");
            using (var fs = File.Create(tmp))
            {
                var rec = new McapRecorder(fs);
                rec.AddChannel(1, "/replay/isolation", "json", "", "", "");
                rec.WriteMessage(1, 1_000_000UL, Encoding.UTF8.GetBytes("{}"));
                rec.Close();
            }
            return tmp;
        }

        private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }

        private sealed class FixedRecordingState : IRecordingStateReader
        {
            public FixedRecordingState(bool isEnabled) => IsEnabled = isEnabled;
            public bool IsEnabled { get; }
            public string CoordinateMode => string.Empty;
        }

        private sealed class CaptureLogger : IFoxgloveLogger
        {
            public readonly List<string> Warnings = new();
            public readonly List<string> Errors = new();
            public void LogWarning(string message) => Warnings.Add(message ?? string.Empty);
            public void LogError(string message) => Errors.Add(message ?? string.Empty);
        }

        private sealed class FakeClock : IFoxgloveClock
        {
            public ulong NowNs { get; private set; }
            public void AdvanceNs(ulong deltaNs) => NowNs += deltaNs;
        }

        private sealed class ThrowingStream : Stream
        {
            private readonly MemoryStream _inner = new();
            public bool ThrowOnWrite { get; set; }
            public bool ThrowOnFlush { get; set; }
            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => true;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => _inner.Position = value; }
            public override void Flush() { if (ThrowOnFlush) throw new IOException("flush failure"); _inner.Flush(); }
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void SetLength(long value) => _inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) { if (ThrowOnWrite) throw new IOException("write failure"); _inner.Write(buffer, offset, count); }
            public override void Write(ReadOnlySpan<byte> buffer) { if (ThrowOnWrite) throw new IOException("write failure"); _inner.Write(buffer); }
        }

        private sealed class NoopTransport : IFoxgloveTransport, IReplayResettableFoxgloveTransport, IClientDataQueueResettableFoxgloveTransport, IFoxgloveTransportStatsProvider
        {
            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Dispose() => Stop();
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void ClearDataQueues() { }
            public void ClearDataQueue(uint clientId) { }
            public TransportStatsSnapshot GetStatsSnapshot() => new() { Supported = true, IsRunning = IsRunning, ActiveClientCount = 0, Clients = Array.Empty<TransportClientStats>() };
        }
    }
}
