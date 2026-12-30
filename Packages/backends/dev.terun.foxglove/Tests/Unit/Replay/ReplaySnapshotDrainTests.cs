// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay snapshot drain lease selection, callback gate non-blocking, and duplicate detection tests.

using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplaySnapshotDrainTests
    {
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
