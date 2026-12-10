// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed class ReplayCursorWireAndDrainTests
    {
        [Theory]
        [InlineData("{\"sec\":1.9,\"nsec\":7}")]
        [InlineData("{\"sec\":true,\"nsec\":7}")]
        [InlineData("{\"sec\":\"123\",\"nsec\":7}")]
        [InlineData("{\"sec\":1e3,\"nsec\":7}")]
        [InlineData("{\"sec\":-0.4,\"nsec\":7}")]
        [InlineData("{\"sec\":1,\"nsec\":7.0}")]
        [InlineData("{\"sec\":1,\"nsec\":false}")]
        [InlineData("{\"sec\":1,\"nsec\":\"7\"}")]
        [InlineData("{\"nsec\":7}")]
        [InlineData("{\"sec\":0}")]
        [InlineData("{\"sec\":-1,\"nsec\":0}")]
        [InlineData("{\"sec\":0,\"nsec\":1000000000}")]
        [InlineData("{\"sec\":18446744073,\"nsec\":709551616}")]
        public void SplitCursorTimeRequiresInRangeIntegerTokens(string time)
        {
            Assert.False(ReplayCursorRequest.TryParseJson(
                "{\"time\":" + time + "}", out _, out var error));
            Assert.NotEmpty(error);
        }

        [Theory]
        [InlineData(0L, 0, 0UL)]
        [InlineData(18446744073L, 709551615, ulong.MaxValue)]
        public void SplitCursorTimePreservesExactNanoseconds(long sec, int nsec, ulong expected)
        {
            var json = FormattableString.Invariant(
                $"{{\"time\":{{\"sec\":{sec},\"nsec\":{nsec}}},\"sequence\":\"42\",\"didSeek\":false}}");
            Assert.True(ReplayCursorRequest.TryParseJson(json, out var request, out var error), error);
            Assert.Equal(expected, request.TimeNs);
            Assert.Equal(42, request.Sequence);
            Assert.False(request.DidSeek);
        }

        [Fact]
        public void CursorParserDoesNotClassifyInternalNullReferenceAsInvalidInput()
        {
            var failure = new NullReferenceException("Document reader failed.");
            Assert.Same(failure, Assert.Throws<NullReferenceException>(() =>
                ReplayCursorRequest.TryParseJson("{}", _ => throw failure, out _, out _)));
            Assert.False(ReplayCursorRequest.TryParseJson("{\"time\":[]}", out _, out _));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SnapshotDrainSelectsTheCurrentPendingRequestAfterWaitingForLease(bool revoke)
        {
            var controller = new ExternalReplayCursorController { Enabled = true };
            var lease = new ReplayCursorGenerationLease();
            var original = ReplayCursorRequest.CreateForTests(10UL, "old", 1, false).WithGenerationLease(lease);
            var replacement = ReplayCursorRequest.CreateForTests(20UL, "new", 2, false)
                .WithGenerationLease(revoke ? new ReplayCursorGenerationLease() : lease);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(original, true, 0UL, 100UL, out _));

            ReplayCursorRequest drained = default;
            var succeeded = false;
            var drain = new Thread(() => succeeded = controller.TryDrainLatest(out drained)) { IsBackground = true };
            Assert.True(lease.TryExecuteIfActive(() =>
            {
                drain.Start();
                Assert.True(SpinWait.SpinUntil(() =>
                    (drain.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)));
                controller.Enabled = false;
                if (revoke)
                    lease.Revoke();
                controller.Enabled = true;
                Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                    controller.TryEnqueue(replacement, true, 0UL, 100UL, out _));
            }));

            Assert.True(drain.Join(TimeSpan.FromSeconds(5)));
            Assert.True(succeeded);
            Assert.Equal(replacement.TimeNs, drained.TimeNs);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Duplicate,
                controller.TryEnqueue(replacement, true, 0UL, 100UL, out _));
            Assert.False(controller.TryDrainLatest(out _));
        }

        [Fact]
        public async Task IdleSnapshotDrainReturnsWhileAnAppliedCallbackOwnsTheGate()
        {
            var controller = new ExternalReplayCursorController { Enabled = true };
            var request = ReplayCursorRequest.CreateForTests(100UL, "cursor", 1);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));

            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            var applying = Task.Factory.StartNew(() => controller.TryDrainLatest(_ =>
            {
                entered.SetResult(true);
                release.Wait(TimeSpan.FromSeconds(10));
            }), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var timeout = TimeSpan.FromSeconds(5);
            try
            {
                await entered.Task.WaitAsync(timeout);
                var idle = Task.Run(() => controller.TryDrainLatest(out _));
                Assert.False(await idle.WaitAsync(timeout));
            }
            finally
            {
                release.Set();
                await applying.WaitAsync(timeout);
            }
        }

        [Fact]
        public void SnapshotDrainKeepsLeaseLessDuplicateDetectionUntilDisabled()
        {
            var controller = new ExternalReplayCursorController { Enabled = true };
            var request = ReplayCursorRequest.CreateForTests(123UL, "local", 1, false);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));
            Assert.True(controller.TryDrainLatest(out var drained));
            Assert.Equal(request.TimeNs, drained.TimeNs);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Duplicate,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));
            controller.Enabled = false;
            Assert.False(controller.TryDrainLatest(out _));
            controller.Enabled = true;
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));
        }
    }
}
