// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Replay
{
    public sealed partial class ExternalReplayCursorProgressTests
    {
        [Theory]
        [InlineData(0.5f, false)]
        [InlineData(0.5f, true)]
        [InlineData(2f, false)]
        [InlineData(2f, true)]
        public void ExternalCursorPreservesSpeedForBothPlaybackResumeCommands(float speed, bool range)
        {
            var path = WriteReplayCursorRecording("/preserve-playback-speed");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                runtime.ApplyPlaybackCommand(1, speed, false, 0UL);
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs);
                runtime.Tick();
                if (range)
                {
                    AdmitReplayCursor(runtime, lease, 2, CursorTargetNs, didSeek: false);
                    runtime.Tick();
                }

                var state = runtime.GetExternalReplayCursorState();
                Assert.Equal(range ? CursorTargetNs : ReplayStartNs, state.TimeNs);
                Assert.False(state.Playing);
                Assert.Equal(speed, state.Speed);
                Assert.Equal(range ? ReplayCursorDispatchPath.Range : ReplayCursorDispatchPath.Snapshot,
                    ReadCursorReceipts(lease).LastDispatched.Value.Path);
                runtime.ReplayPlay();
                state = runtime.GetExternalReplayCursorState();
                Assert.True(state.Playing);
                Assert.Equal(speed, state.Speed);

                runtime.ReplayPause();
                var resumed = runtime.ApplyPlaybackControl(0, 0f, false, 0UL, "preserve-speed");
                Assert.Equal(0, resumed.Status);
                Assert.Equal(speed, resumed.Speed);
                Assert.Equal(1.25f, runtime.ApplyPlaybackControl(0, 1.25f, false, 0UL, "set-speed").Speed);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RejectedSceneDispatchForcesSnapshotRecovery(bool rejectRange)
        {
            var path = Path.Combine(Path.GetTempPath(), $"replay-snapshot-budget-{Guid.NewGuid():N}.mcap");
            try
            {
                var bulk = new byte[33 * 1024 * 1024];
                using (var stream = File.Create(path))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, "/retained-pose", "json", "", "", "");
                    recorder.AddChannel(2, "/next-pose", "json", "", "", "");
                    recorder.AddChannel(3, "/aux-pose", "json", "", "", "");
                    recorder.WriteMessage(1, ReplayStartNs, new byte[] { 1 });
                    recorder.WriteMessage(2, ReplayStartNs + 10UL, bulk);
                    recorder.WriteMessage(3, ReplayStartNs + 20UL, bulk);
                    recorder.WriteMessage(2, CursorTargetNs, new byte[] { 2 });
                    recorder.WriteMessage(3, CursorTargetNs, new byte[] { 3 });
                    recorder.WriteMessage(2, ReplayEndNs, new byte[] { 3 });
                    recorder.Close();
                }

                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                var delivered = new List<ReplayMessageContext>();
                runtime.OnReplayMessageContext += delivered.Add;
                long sequence = 0;
                if (rejectRange)
                {
                    AdmitReplayCursor(runtime, lease, ++sequence, ReplayStartNs);
                    runtime.Tick();
                    Assert.Equal(ReplayCursorDispatchPath.Snapshot, ReadCursorReceipts(lease).LastDispatched.Value.Path);
                    Assert.Equal("/retained-pose", Assert.Single(delivered).Topic);
                    delivered.Clear();
                }

                AdmitReplayCursor(runtime, lease, ++sequence, ReplayStartNs + 20UL, didSeek: false);
                runtime.Tick();
                var rejected = ReadCursorReceipts(lease);
                Assert.Equal(ReplayCursorDispatchIssue.QueueFull, rejected.Issue);
                Assert.Equal(rejectRange ? 1L : (long?)null, rejected.LastDispatched?.Receipt.Sequence);
                Assert.Empty(delivered);

                AdmitReplayCursor(runtime, lease, ++sequence, CursorTargetNs, didSeek: false);
                runtime.Tick();
                var recovered = ReadCursorReceipts(lease);
                Assert.Equal(ReplayCursorDispatchPath.Snapshot, recovered.LastDispatched.Value.Path);
                Assert.Null(recovered.Issue);
                Assert.Contains(delivered, context => context.Topic == "/retained-pose");
                Assert.Contains(delivered, context => context.Topic == "/next-pose" && context.Payload[0] == 2);

                AdmitReplayCursor(runtime, lease, ++sequence, ReplayEndNs, didSeek: false);
                runtime.Tick();
                Assert.Equal(ReplayCursorDispatchPath.Range, ReadCursorReceipts(lease).LastDispatched.Value.Path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void ExternalCursorUsesRangeAtFiveHundredMillisecondsAndSnapshotBeyondIt()
        {
            const ulong boundary = ReplayStartNs + 500_000_000UL;
            const ulong beyond = boundary + 500_000_001UL;
            var path = Path.Combine(Path.GetTempPath(), $"replay-cursor-jump-boundary-{Guid.NewGuid():N}.mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, "/cursor-boundary", "json", "", "", "");
                    recorder.WriteMessage(1, ReplayStartNs, new byte[] { 1 });
                    recorder.WriteMessage(1, boundary, new byte[] { 2 });
                    recorder.WriteMessage(1, beyond, new byte[] { 3 });
                    recorder.Close();
                }

                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs);
                runtime.Tick();
                AdmitReplayCursor(runtime, lease, 2, boundary, didSeek: false);
                runtime.Tick();
                Assert.Equal(ReplayCursorDispatchPath.Range, ReadCursorReceipts(lease).LastDispatched.Value.Path);
                AdmitReplayCursor(runtime, lease, 3, beyond, didSeek: false);
                runtime.Tick();
                Assert.Equal(ReplayCursorDispatchPath.Snapshot, ReadCursorReceipts(lease).LastDispatched.Value.Path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void RecoverableSceneReadFailureReturnsToTheHostAndKeepsCursorScope()
        {
            var path = WriteFaultingReplayCursorRecording();
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);
                var scope = lease.Progress.CaptureScope();
                runtime.Tick();
                Assert.True(runtime.ReplayEnabled);
                var rejected = ReadCursorReceipts(lease);
                Assert.Equal(ReplayCursorDispatchIssue.QueryFailed, rejected.Issue);
                Assert.Null(rejected.LastDispatched);

                AdmitReplayCursor(runtime, lease, 2, ReplayStartNs + 1UL, didSeek: false);
                runtime.Tick();
                var recovered = ReadCursorReceipts(lease);
                Assert.Equal(scope, lease.Progress.CaptureScope());
                Assert.Equal(ReplayCursorDispatchPath.Snapshot, recovered.LastDispatched.Value.Path);
                Assert.Equal(2L, recovered.LastDispatched.Value.Receipt.Sequence);

                var controller = (ReplayController)typeof(FoxgloveRuntime).GetField(
                    "_replay", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .GetValue(runtime);
                AdmitReplayCursor(runtime, lease, 3, CursorTargetNs, didSeek: false);
                runtime.Tick();
                var failedAdvance = ReadCursorReceipts(lease);
                Assert.Equal(ReplayCursorDispatchIssue.QueryFailed, failedAdvance.Issue);
                Assert.Equal(2L, failedAdvance.LastDispatched.Value.Receipt.Sequence);
                Assert.Equal(McapReplayEngine.Status.Paused, controller.Engine.CurrentStatus);

                AdmitReplayCursor(runtime, lease, 4, ReplayStartNs, didSeek: true);
                runtime.Tick();
                Assert.Equal(4L, ReadCursorReceipts(lease).LastDispatched.Value.Receipt.Sequence);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void CorruptPlaybackTickReturnsToTheHostAndAllowsReload()
        {
            var corruptPath = WriteFaultingReplayCursorRecording();
            var validPath = WriteReplayCursorRecording("/valid-after-read-fault");
            try
            {
                using var runtime = OpenReplayCursorRuntime(corruptPath);
                runtime.ReplayPlay();
                runtime.ApplyPlaybackCommand(0, 1f, true, CursorTargetNs);
                runtime.Tick();
                Assert.False(runtime.ReplayEnabled);
                Assert.False(runtime.GetExternalReplayCursorState().Available);
                runtime.Tick();

                runtime.EnableReplay(validPath, SchemaIdentityMode.Off);
                Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
                runtime.ReplayPause();
                var messages = new List<ReplayMessageContext>();
                runtime.OnReplayMessageContext += messages.Add;
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs);
                runtime.Tick();
                Assert.Equal("/valid-after-read-fault", Assert.Single(messages).Topic);
                Assert.Equal(ReplayCursorDispatchPath.Snapshot, ReadCursorReceipts(lease).LastDispatched.Value.Path);
            }
            finally
            {
                File.Delete(corruptPath);
                File.Delete(validPath);
            }
        }
    }
}
