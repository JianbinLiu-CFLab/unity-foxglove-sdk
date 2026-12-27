// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Checks the background queue for rows that are slow to encode.

using System;
using System.Collections.Generic;
using System.Threading;
using Unity.RerunSDK.Core;
using Xunit;

namespace Unity.RerunSDK.Core.Tests
{
    public class RerunBackgroundRowsTests
    {
        private static RerunBackgroundRows IgnoringErrors() => new RerunBackgroundRows(_ => { });

        private static void QueueRow(RerunBackgroundRows rows, Action encodeAndWrite)
        {
            Assert.True(rows.TryBegin());
            rows.Run(encodeAndWrite);
        }

        [Fact]
        public void RowsRunInOrderOnAnotherThread()
        {
            var rows = IgnoringErrors();
            var order = new List<int>();
            var threads = new List<int>();
            for (var i = 0; i < RerunBackgroundRows.Limit; i++)
            {
                var number = i;
                QueueRow(rows, () =>
                {
                    Thread.Sleep(5);
                    order.Add(number);
                    threads.Add(Environment.CurrentManagedThreadId);
                });
            }

            Assert.True(rows.WaitForAll(5000));
            Assert.Equal(new[] { 0, 1, 2 }, order);
            Assert.DoesNotContain(Environment.CurrentManagedThreadId, threads);
        }

        [Fact]
        public void OneFailedRowDoesNotStopTheNext()
        {
            var errors = new List<string>();
            var rows = new RerunBackgroundRows(error => errors.Add(error.Message));
            var nextRan = false;
            QueueRow(rows, () => throw new InvalidOperationException("cannot encode"));
            QueueRow(rows, () => nextRan = true);

            Assert.True(rows.WaitForAll(5000));
            Assert.True(nextRan);
            Assert.Equal(new[] { "cannot encode" }, errors);
        }

        [Fact]
        public void RowsOverTheLimitAreSkippedUntilOneEnds()
        {
            using var release = new ManualResetEventSlim();
            var rows = IgnoringErrors();
            for (var i = 0; i < RerunBackgroundRows.Limit; i++)
                QueueRow(rows, () => release.Wait(5000));

            Assert.False(rows.TryBegin());
            Assert.Equal(1, rows.Skipped);

            release.Set();
            Assert.True(rows.WaitForAll(5000));
            Assert.True(rows.TryBegin());
            Assert.Equal(1, rows.Skipped);
        }

        [Fact]
        public void WaitForAllGivesUpAfterTheTimeout()
        {
            using var release = new ManualResetEventSlim();
            var rows = IgnoringErrors();
            QueueRow(rows, () => release.Wait(5000));

            Assert.False(rows.WaitForAll(20));
            Assert.Equal(1, rows.Open);

            release.Set();
            Assert.True(rows.WaitForAll(5000));
        }

        [Fact]
        public void ACanceledRowNoLongerCounts()
        {
            var rows = IgnoringErrors();
            Assert.True(rows.TryBegin());
            Assert.Equal(1, rows.Open);

            rows.Cancel();

            Assert.True(rows.WaitForAll(0));
        }

        [Fact]
        public void TakePendingClaimsConcurrentMissedOutputsWithoutDroppingFlags()
        {
            var clearState = new RerunPendingClearOutputs();
            clearState.MarkShown(fromScript: false);
            Assert.Equal(RerunOutputs.All, clearState.TakePending(hasExplicitFrame: false));
            Assert.False(clearState.HasPending(hasExplicitFrame: false));

            clearState.RecordMissed(RerunOutputs.Live);
            Assert.True(clearState.HasPending(hasExplicitFrame: false));

            clearState.RecordMissed(RerunOutputs.File);
            Assert.Equal(RerunOutputs.All, clearState.TakePending(hasExplicitFrame: false));
            Assert.False(clearState.HasPending(hasExplicitFrame: false));

            clearState.MarkShown(fromScript: true);
            Assert.False(clearState.HasPending(hasExplicitFrame: false));
            Assert.Equal(RerunOutputs.None, clearState.TakePending(hasExplicitFrame: false));
            Assert.Equal(RerunOutputs.All, clearState.TakePending(hasExplicitFrame: true));
        }

        [Fact]
        public void ConcurrentTakePendingAndRecordMissedNeverLoseAnOutput()
        {
            var rows = IgnoringErrors();
            var clearState = new RerunPendingClearOutputs();
            using var overlap = new Barrier(2);

            for (var round = 0; round < 200; round++)
            {
                clearState.MarkClearedAll();
                clearState.RecordMissed(RerunOutputs.Live);

                QueueRow(rows, () =>
                {
                    Assert.True(overlap.SignalAndWait(5000));
                    clearState.RecordMissed(RerunOutputs.File);
                });

                Assert.True(clearState.HasPending(hasExplicitFrame: false));
                Assert.True(overlap.SignalAndWait(5000));
                var first = clearState.TakePending(hasExplicitFrame: false);

                Assert.True(rows.WaitForAll(5000));
                var second = clearState.TakePending(hasExplicitFrame: false);

                Assert.Equal(RerunOutputs.All, first | second);
                Assert.Equal(RerunOutputs.None, first & second);
                Assert.False(clearState.HasPending(hasExplicitFrame: false));
            }
        }
    }
}
