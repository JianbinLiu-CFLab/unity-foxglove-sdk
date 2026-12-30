// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed partial class ExternalReplayCursorProgressTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void QueuedCursorCannotEnterAReplacementReplayWithTheSameRange(bool disableFirst)
        {
            var originalPath = WriteReplayCursorRecording("/original");
            var replacementPath = WriteReplayCursorRecording("/replacement");
            try
            {
                using var runtime = new FoxgloveRuntime();
                runtime.Start("cursor-reload", port: 0);
                runtime.EnableReplay(originalPath, SchemaIdentityMode.Off);
                runtime.ReplayPause();
                runtime.SetExternalReplayCursorEnabled(true);
                var batches = new List<ReplayBatchContext>();
                runtime.OnReplayBatchCompleted += batch => batches.Add(batch);
                var lease = new ReplayCursorGenerationLease();
                var pending = ReplayCursorRequest.CreateForTests(
                    CursorTargetNs, "cursor-reload", 1, didSeek: false).WithGenerationLease(lease);
                Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                    runtime.TryEnqueueExternalReplayCursor(pending, out _));

                if (disableFirst)
                    runtime.DisableReplay();
                runtime.EnableReplay(replacementPath, SchemaIdentityMode.Off);
                runtime.ReplayPause();
                Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
                var replacementStart = runtime.GetExternalReplayCursorState().TimeNs;
                runtime.Tick();

                Assert.Equal(replacementStart, runtime.GetExternalReplayCursorState().TimeNs);
                Assert.Empty(batches);
                var sameTarget = ReplayCursorRequest.CreateForTests(
                    CursorTargetNs, "cursor-reload", 2, didSeek: false).WithGenerationLease(lease);
                Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                    runtime.TryEnqueueExternalReplayCursor(sameTarget, out _));
                runtime.Tick();
                Assert.Equal(CursorTargetNs, runtime.GetExternalReplayCursorState().TimeNs);
                Assert.Single(batches);
            }
            finally
            {
                File.Delete(originalPath);
                File.Delete(replacementPath);
            }
        }

        [Theory]
        [InlineData(0UL)]
        [InlineData(800_000_000UL)]
        public async Task AdmissionObservedBeforeReloadCannotUseTheReplacementRange(ulong offset)
        {
            var originalPath = WriteReplayCursorRecording("/original");
            var replacementPath = WriteReplayCursorRecording("/replacement", offset);
            try
            {
                using var runtime = OpenReplayCursorRuntime(originalPath);
                var lease = new ReplayCursorGenerationLease();
                var observed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var resumeAdmission = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var pending = Task.Run(async () =>
                {
                    var view = runtime.CaptureExternalCursorAdmission();
                    observed.SetResult(true);
                    await resumeAdmission.Task;
                    return runtime.TryCommitObservedExternalCursor(
                        CursorCommand(lease, 1, CursorTargetNs), view, out _);
                });
                try
                {
                    await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    runtime.EnableReplay(replacementPath, SchemaIdentityMode.Off);
                    runtime.ReplayPause();
                }
                finally
                {
                    resumeAdmission.TrySetResult(true);
                }

                Assert.Equal(ExternalReplayCursorEnqueueResult.ReplayUnavailable,
                    await pending.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Null(ReadCursorReceipts(lease).LatestAccepted);
                var dispatched = new List<string>();
                runtime.OnReplayMessageContext += context => dispatched.Add(context.Topic);
                runtime.Tick();
                Assert.Equal(ReplayStartNs + offset, runtime.GetExternalReplayCursorState().TimeNs);
                Assert.Empty(dispatched);

                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs + offset);
                runtime.Tick();
                Assert.Equal(new[] { "/replacement" }, dispatched);
            }
            finally
            {
                File.Delete(originalPath);
                File.Delete(replacementPath);
            }
        }

        [Fact]
        public void ReplayPreflightFailurePreservesThePendingReceipt()
        {
            var path = WriteReplayCursorRecording("/original");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);
                var before = ReadCursorReceipts(lease);

                runtime.EnableReplay(path + ".missing", SchemaIdentityMode.Off);

                Assert.True(runtime.ReplayEnabled);
                Assert.NotEmpty(runtime.ReplayStartFailureMessage);
                var after = ReadCursorReceipts(lease);
                Assert.Equal(before.Scope, after.Scope);
                Assert.Same(before.LatestAccepted, after.LatestAccepted);
                runtime.Tick();
                Assert.Same(before.LatestAccepted, ReadCursorReceipts(lease).LastDispatched.Value.Receipt);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void RuntimeRestartClearsOldCursorAuthorityEvenWithTheSameRecording()
        {
            var path = WriteReplayCursorRecording("/retained");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                var cursor = CursorCommand(lease, 1, CursorTargetNs, didSeek: false);
                Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                    runtime.TryEnqueueExternalReplayCursor(cursor, out _));
                var oldScope = lease.Progress.CaptureScope();
                runtime.Stop();

                Assert.True(runtime.ReplayEnabled);
                Assert.NotEqual(oldScope, lease.Progress.CaptureScope());
                Assert.Null(ReadCursorReceipts(lease).LatestAccepted);
                Assert.Equal(ExternalReplayCursorEnqueueResult.ReplayUnavailable,
                    runtime.TryEnqueueExternalReplayCursor(cursor, out _));

                runtime.Start("cursor-restarted", port: 0);
                runtime.Tick();
                Assert.Equal(ReplayStartNs, runtime.GetExternalReplayCursorState().TimeNs);
                Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                    runtime.TryEnqueueExternalReplayCursor(cursor, out _));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OlderFailureCannotChangeAnAcceptedSuccessorOrAReplacementScope(bool commitBeforeRetirement)
        {
            var path = WriteReplayCursorRecording("/late-failure");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs + 1UL);
                var older = ReadCursorReceipts(lease).LatestAccepted;
                if (commitBeforeRetirement)
                {
                    older.ReportIssue(ReplayCursorDispatchIssue.QueryFailed);
                    Assert.Equal(ReplayCursorDispatchIssue.QueryFailed, ReadCursorReceipts(lease).Issue);
                }

                AdmitReplayCursor(runtime, lease, 2, CursorTargetNs);
                var successor = ReadCursorReceipts(lease).LatestAccepted;
                older.ReportIssue(ReplayCursorDispatchIssue.QueryFailed);
                Assert.Same(successor, ReadCursorReceipts(lease).LatestAccepted);
                Assert.Null(ReadCursorReceipts(lease).Issue);
                Assert.NotNull(ReadCursorReceipts(lease).PendingAgeMs);

                runtime.EnableReplay(path, SchemaIdentityMode.Off);
                runtime.ReplayPause();
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);
                var replacement = ReadCursorReceipts(lease).LatestAccepted;
                successor.ReportIssue(ReplayCursorDispatchIssue.QueryFailed);
                older.ReportIssue(ReplayCursorDispatchIssue.QueryFailed);
                Assert.NotEqual(older.Scope, replacement.Scope);
                Assert.Same(replacement, ReadCursorReceipts(lease).LatestAccepted);
                Assert.Null(ReadCursorReceipts(lease).Issue);
                Assert.NotNull(ReadCursorReceipts(lease).PendingAgeMs);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData("runtime restart")]
        [InlineData("playback range")]
        [InlineData("endpoint lease")]
        public void RetirementDiscardsDeferredBatchesThatHaveNotBegunDispatch(string retirement)
        {
            var path = WriteReplayCursorRecording("/deferred-old-batch");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                var payloads = new List<byte>();
                runtime.OnReplayMessageContext += context => payloads.Add(context.Payload[0]);
                var retiredWithDeferredWork = false;
                runtime.OnReplayBatchCompleted += _ =>
                {
                    if (retiredWithDeferredWork)
                        return;

                    AdmitReplayCursor(runtime, lease, 2, CursorTargetNs);
                    runtime.Tick();
                    if (retirement == "runtime restart")
                    {
                        runtime.Stop();
                        runtime.Start("retired-cursor", port: 0);
                    }
                    else if (retirement == "playback range")
                        runtime.EnablePlaybackControl(ReplayStartNs + 1, ReplayEndNs);
                    else
                        lease.Revoke();
                    retiredWithDeferredWork = true;
                };
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs);

                runtime.Tick();

                Assert.True(retiredWithDeferredWork);
                Assert.Equal(new byte[] { 1 }, payloads);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void FirstAdvanceAfterEndpointReplacementRebuildsSceneBaseline()
        {
            var path = WriteReplayCursorRecording("/restart-baseline");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var original = new ReplayCursorGenerationLease();
                var replacement = new ReplayCursorGenerationLease();
                var payloads = new List<byte>();
                runtime.OnReplayMessageContext += context => payloads.Add(context.Payload[0]);
                var retired = false;
                runtime.OnReplayBatchCompleted += _ =>
                {
                    if (retired)
                        return;

                    AdmitReplayCursor(runtime, original, 2, CursorTargetNs, didSeek: false);
                    runtime.Tick();
                    original.Revoke();
                    retired = true;
                };
                AdmitReplayCursor(runtime, original, 1, ReplayStartNs + 1);
                runtime.Tick();
                Assert.True(retired);
                Assert.Equal(new byte[] { 1 }, payloads);

                AdmitReplayCursor(runtime, replacement, 1, CursorTargetNs + 1, didSeek: false);
                runtime.Tick();

                Assert.Equal(new byte[] { 1, 2 }, payloads);
                Assert.Equal(ReplayCursorDispatchPath.Snapshot, ReadCursorReceipts(replacement).LastDispatched.Value.Path);

                AdmitReplayCursor(runtime, replacement, 2, CursorTargetNs + 2, didSeek: false);
                runtime.Tick();
                Assert.Equal(ReplayCursorDispatchPath.Range, ReadCursorReceipts(replacement).LastDispatched.Value.Path);
                Assert.Equal(new byte[] { 1, 2 }, payloads);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void StopBeforeFirstStartRetiresThePreStartCursor()
        {
            var path = WriteReplayCursorRecording("/pre-start-cursor");
            try
            {
                using var runtime = new FoxgloveRuntime();
                runtime.EnableReplay(path, SchemaIdentityMode.Off);
                runtime.ReplayPause();
                runtime.SetExternalReplayCursorEnabled(true);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);
                var oldScope = lease.Progress.CaptureScope();

                runtime.Stop();
                runtime.Start("after-pre-start-stop", port: 0);
                runtime.Tick();

                Assert.NotEqual(oldScope, lease.Progress.CaptureScope());
                Assert.Null(ReadCursorReceipts(lease).LatestAccepted);
                Assert.Equal(ReplayStartNs, runtime.GetExternalReplayCursorState().TimeNs);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
