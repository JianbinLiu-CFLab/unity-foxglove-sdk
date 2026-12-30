// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed partial class ExternalReplayCursorProgressTests
    {
        internal const ulong ReplayStartNs = 100_000_000_000UL;
        internal const ulong CursorTargetNs = ReplayStartNs + 200_000_000UL;
        private const ulong ReplayEndNs = ReplayStartNs + 400_000_000UL;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void McapQueryFailureFinishesOnlyItsAcceptedReceipt(bool snapshot)
        {
            var path = WriteFaultingReplayCursorRecording();
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                long ticks = 0;
                var lease = new ReplayCursorGenerationLease(new ExternalReplayCursorProgress(() => ticks, 1000));
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs + 1UL);
                ticks = 50;
                runtime.Tick();
                var success = ReadCursorReceipts(lease).LastDispatched.Value;

                AdmitReplayCursor(runtime, lease, 2, CursorTargetNs, didSeek: snapshot);
                var faulting = ReadCursorReceipts(lease).LatestAccepted;
                ticks = 100;
                var rejectedRead = Record.Exception(() => runtime.Tick());
                if (rejectedRead != null)
                    Assert.IsType<InvalidDataException>(rejectedRead);
                Assert.True(runtime.ReplayEnabled);

                foreach (var readAt in new long[] { 110, 6000 })
                {
                    ticks = readAt;
                    var progress = ReadCursorReceipts(lease);
                    Assert.Same(faulting, progress.LatestAccepted);
                    Assert.Equal(ReplayCursorDispatchIssue.QueryFailed, progress.Issue);
                    Assert.Null(progress.PendingAgeMs);
                    Assert.Same(success.Receipt, progress.LastDispatched.Value.Receipt);
                    Assert.Equal(success.LatencyMs, progress.LastDispatched.Value.LatencyMs);
                }

                AdmitReplayCursor(runtime, lease, 3, ReplayStartNs + 1UL);
                Assert.Null(ReadCursorReceipts(lease).Issue);
                Assert.Equal(0d, ReadCursorReceipts(lease).PendingAgeMs);
                runtime.Tick();
                Assert.Equal(3L, ReadCursorReceipts(lease).LastDispatched.Value.Receipt.Sequence);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void SparseExternalAdvanceCompletesWithoutAnEmptyPublicBatch()
        {
            var path = WriteReplayCursorRecording("/sparse");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                var callbacks = 0;
                runtime.OnReplayBatchCompleted += _ => callbacks++;
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs + 1UL);
                runtime.Tick();

                AdmitReplayCursor(runtime, lease, 2, ReplayStartNs + 2UL, didSeek: false);
                runtime.Tick();
                var progress = ReadCursorReceipts(lease);

                Assert.Same(progress.LatestAccepted, progress.LastDispatched.Value.Receipt);
                Assert.Equal(ReplayCursorDispatchPath.Range, progress.LastDispatched.Value.Path);
                Assert.Equal(0, progress.LastDispatched.Value.MessageCount);
                Assert.Equal(1, callbacks);
                Assert.Null(progress.PendingAgeMs);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void UnseekableReplayDoesNotReportAnEmptySnapshotAsDispatched()
        {
            var path = WriteReplayCursorRecording("/unseekable", chunked: false);
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);

                runtime.Tick();
                var progress = ReadCursorReceipts(lease);

                Assert.Equal(1L, progress.LatestAccepted.Sequence);
                Assert.Equal(ReplayCursorDispatchIssue.SeekUnsupported, progress.Issue);
                Assert.Null(progress.LastDispatched);
                Assert.Null(progress.PendingAgeMs);

                AdmitReplayCursor(runtime, lease, 2, CursorTargetNs + 1, didSeek: false);
                runtime.Tick();
                var advance = ReadCursorReceipts(lease);
                Assert.True(advance.Issue is ReplayCursorDispatchIssue.SeekUnsupported
                    or ReplayCursorDispatchIssue.ReplayUnavailable);
                Assert.Null(advance.LastDispatched);
                Assert.Null(advance.PendingAgeMs);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void EmptyIndexedSnapshotCompletesWithoutAPublicBatch()
        {
            var path = Path.Combine(Path.GetTempPath(), $"replay-empty-snapshot-{Guid.NewGuid():N}.mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var writer = new McapWriter(stream))
                {
                    writer.WriteMagic();
                    writer.WriteHeader("", "replay-snapshot-test");
                    ulong chunkOffset = (ulong)stream.Position;
                    writer.WriteChunk(0, 0, 0, 0, "", 0, Array.Empty<byte>());
                    ulong chunkLength = (ulong)stream.Position - chunkOffset;
                    writer.WriteDataEnd(0);
                    ulong summaryOffset = (ulong)stream.Position;
                    writer.WriteStatistics(0, 0, 0, 0, 0, 1, 0, 0, new Dictionary<ushort, ulong>());
                    writer.WriteChunkIndex(0, 0, chunkOffset, chunkLength, new Dictionary<ushort, ulong>(), 0, "", 0, 0);
                    writer.WriteFooter(summaryOffset, 0, 0);
                    writer.WriteMagic();
                }

                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                var batches = 0;
                runtime.OnReplayBatchCompleted += _ => batches++;
                AdmitReplayCursor(runtime, lease, 1, 0);

                runtime.Tick();
                var progress = ReadCursorReceipts(lease);

                Assert.Same(progress.LatestAccepted, progress.LastDispatched.Value.Receipt);
                Assert.Equal(ReplayCursorDispatchPath.Snapshot, progress.LastDispatched.Value.Path);
                Assert.Equal(0, progress.LastDispatched.Value.MessageCount);
                Assert.Null(progress.PendingAgeMs);
                Assert.Equal(0, batches);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void DenseAdvanceDispatchesBeyondTickCapAndRejectsAnOversizeBatchAtomically()
        {
            const ulong denseEnd = ReplayStartNs + 13_000_000UL;
            const ulong oversizeEnd = ReplayStartNs + 295_000_000UL;
            var path = Path.Combine(Path.GetTempPath(), $"replay-dense-cursor-{Guid.NewGuid():N}.mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, "/dense", "json", "", "", "");
                    recorder.WriteMessage(1, ReplayStartNs, Array.Empty<byte>());
                    for (ulong i = 1; i <= 12; i++)
                        recorder.WriteMessage(1, ReplayStartNs + i * 1_000_000UL, Array.Empty<byte>());
                    for (ulong i = 0; i < 8193; i++)
                        recorder.WriteMessage(1, ReplayStartNs + 100_000_000UL + i * 10_000UL, Array.Empty<byte>());
                    for (ulong i = 0; i < 12; i++)
                        recorder.WriteMessage(1, ReplayStartNs + 300_000_000UL + i * 1_000_000UL, Array.Empty<byte>());
                    recorder.WriteMessage(1, ReplayEndNs, Array.Empty<byte>());
                    recorder.Close();
                }

                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                var messages = 0;
                runtime.OnReplayMessageContext += _ => messages++;
                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs + 1);
                runtime.Tick();
                Assert.Equal(1, messages);

                AdmitReplayCursor(runtime, lease, 2, denseEnd, didSeek: false);
                runtime.Tick();
                Assert.Equal(13, messages);
                var dense = ReadCursorReceipts(lease).LastDispatched.Value;
                Assert.Equal(12, dense.MessageCount);

                AdmitReplayCursor(runtime, lease, 3, oversizeEnd, didSeek: false);
                runtime.Tick();
                var rejected = ReadCursorReceipts(lease);
                Assert.Equal(ReplayCursorDispatchIssue.QueueFull, rejected.Issue);
                Assert.Equal(3L, rejected.LatestAccepted.Sequence);
                Assert.Null(rejected.PendingAgeMs);
                Assert.Same(dense.Receipt, rejected.LastDispatched.Value.Receipt);
                Assert.Equal(13, messages);

                runtime.ReplayPlay();
                runtime.ApplyPlaybackCommand(0, 1f, true, ReplayStartNs + 312_000_000UL);
                runtime.Tick();
                Assert.Equal(21, messages);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void BackwardSeekAndCoalescedExplicitSeekConfirmOnlyTheDispatchedId()
        {
            var path = WriteReplayCursorRecording("/coalesced");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, ReplayEndNs);
                runtime.Tick();
                var first = ReadCursorReceipts(lease).LastDispatched.Value;

                AdmitReplayCursor(runtime, lease, 2, CursorTargetNs, didSeek: false);
                var discarded = ReadCursorReceipts(lease).LatestAccepted;
                AdmitReplayCursor(runtime, lease, 3, CursorTargetNs);
                var latest = ReadCursorReceipts(lease).LatestAccepted;
                Assert.True(first.Receipt.Id < discarded.Id && discarded.Id < latest.Id);
                Assert.Same(first.Receipt, ReadCursorReceipts(lease).LastDispatched.Value.Receipt);

                runtime.Tick();
                var backward = ReadCursorReceipts(lease).LastDispatched.Value;
                Assert.Same(latest, backward.Receipt);
                Assert.Equal(ReplayCursorDispatchPath.Snapshot, backward.Path);
                Assert.Equal(ExternalReplayCursorEnqueueResult.Duplicate, runtime.TryEnqueueExternalReplayCursor(
                    CursorCommand(lease, 4, CursorTargetNs, didSeek: false), out _));
                Assert.Same(latest, ReadCursorReceipts(lease).LatestAccepted);

                AdmitReplayCursor(runtime, lease, 4, CursorTargetNs);
                runtime.Tick();
                Assert.Equal(4L, ReadCursorReceipts(lease).LastDispatched.Value.Receipt.Sequence);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void ReentrantDrainAndListenerFailureWaitForRemainingBatchHandlers()
        {
            var path = WriteReplayCursorRecording("/reentrant");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                ExternalReplayCursorProgressSnapshot duringReentrantDrain = null;
                ExternalReplayCursorProgressSnapshot duringFinalHandler = null;
                runtime.OnReplayBatchCompleted += _ =>
                {
                    runtime.Tick();
                    duringReentrantDrain = ReadCursorReceipts(lease);
                    throw new InvalidOperationException("Replay listener failed in test.");
                };
                runtime.OnReplayBatchCompleted += _ => duringFinalHandler = ReadCursorReceipts(lease);
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);

                runtime.Tick();

                Assert.Null(duringReentrantDrain.LastDispatched);
                Assert.Null(duringFinalHandler.LastDispatched);
                var completed = ReadCursorReceipts(lease);
                Assert.Same(completed.LatestAccepted, completed.LastDispatched.Value.Receipt);
                Assert.Null(completed.Issue);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void DisablingCursorCancelsTheExactMailboxEntryWithinTheScope()
        {
            var path = WriteReplayCursorRecording("/cancelled");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);
                var accepted = ReadCursorReceipts(lease).LatestAccepted;

                runtime.SetExternalReplayCursorEnabled(false);
                runtime.Tick();
                var cancelled = ReadCursorReceipts(lease);

                Assert.Same(accepted, cancelled.LatestAccepted);
                Assert.Equal(ReplayCursorDispatchIssue.Cancelled, cancelled.Issue);
                Assert.Null(cancelled.PendingAgeMs);
                Assert.Null(cancelled.LastDispatched);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void LeaseLessAdvanceFinishesTheLeasedReceiptItDiscards()
        {
            var path = WriteReplayCursorRecording("/mixed-admission");
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs);
                var accepted = ReadCursorReceipts(lease).LatestAccepted;
                var untracked = ReplayCursorRequest.CreateForTests(ReplayEndNs, "local-cursor", 2);
                Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                    runtime.TryEnqueueExternalReplayCursor(untracked, out _));
                runtime.Tick();

                Assert.Equal(ReplayEndNs, runtime.GetExternalReplayCursorState().TimeNs);
                var progress = ReadCursorReceipts(lease);
                Assert.Same(accepted, progress.LatestAccepted);
                Assert.Equal(ReplayCursorDispatchIssue.Cancelled, progress.Issue);
                Assert.Null(progress.PendingAgeMs);
                Assert.Null(progress.LastDispatched);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static FoxgloveRuntime OpenReplayCursorRuntime(string path)
        {
            var runtime = new FoxgloveRuntime();
            runtime.Start("external-replay-receipts", port: 0);
            runtime.EnableReplay(path, SchemaIdentityMode.Off);
            Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
            runtime.ReplayPause();
            runtime.SetExternalReplayCursorEnabled(true);
            return runtime;
        }

        private static ReplayCursorRequest CursorCommand(
            ReplayCursorGenerationLease lease, long sequence, ulong timeNs, bool didSeek = true)
            => ReplayCursorRequest.CreateForTests(timeNs, "external-replay-receipts", sequence, didSeek)
                .WithGenerationLease(lease);

        private static void AdmitReplayCursor(
            FoxgloveRuntime runtime, ReplayCursorGenerationLease lease, long sequence, ulong timeNs, bool didSeek = true)
            => Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                runtime.TryEnqueueExternalReplayCursor(CursorCommand(lease, sequence, timeNs, didSeek), out _));

        private static ExternalReplayCursorProgressSnapshot ReadCursorReceipts(ReplayCursorGenerationLease lease)
            => lease.Progress.ReadSnapshot(lease.Progress.CaptureScope());

        internal static string WriteFaultingReplayCursorRecording()
        {
            var path = WriteReplayCursorRecording("/corrupt-later-chunk", chunkSizeBytes: 1);
            using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
            var chunks = new McapReader(stream).ReadSummary().ChunkIndexes;
            Assert.Equal(3, chunks.Count);
            stream.Position = (long)chunks[1].ChunkStartOffset + 1 + sizeof(ulong) + 2 * sizeof(ulong);
            Span<byte> invalidUncompressedSize = stackalloc byte[sizeof(ulong)];
            BinaryPrimitives.WriteUInt64LittleEndian(invalidUncompressedSize, ulong.MaxValue);
            stream.Write(invalidUncompressedSize);
            return path;
        }

        private static string WriteReplayCursorRecording(
            string topic, ulong offset = 0, int chunkSizeBytes = McapRecorder.DefaultChunkSizeBytes, bool chunked = true)
        {
            var path = Path.Combine(Path.GetTempPath(), $"replay-cursor-{Guid.NewGuid():N}.mcap");
            using var stream = File.Create(path);
            using var recorder = new McapRecorder(stream, null,
                new McapWriterOptions { ChunkSizeBytes = chunkSizeBytes, UseChunking = chunked });
            recorder.AddChannel(1, topic, "json", "", "", "");
            recorder.WriteMessage(1, ReplayStartNs + offset, new byte[] { 1 });
            recorder.WriteMessage(1, CursorTargetNs + offset, new byte[] { 2 });
            recorder.WriteMessage(1, ReplayEndNs + offset, new byte[] { 3 });
            recorder.Close();
            return path;
        }
    }
}
