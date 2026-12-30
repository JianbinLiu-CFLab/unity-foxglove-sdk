// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Verifies file-order iteration and indexless latest-before reads.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapIndexedReaderLazyTraversalTests
    {
        [Fact]
        public void IndexedEnumerationPreservesPhysicalOrder()
        {
            Assert.NotNull(typeof(McapIndexedReader).GetMethod(
                nameof(McapIndexedReader.EnumerateMessages), new[] { typeof(McapReadOptions) }));
            using var reader = new McapIndexedReader(new MemoryStream(BuildLazyTraversalIndexedFixture()), leaveOpen: false);
            var options = new McapReadOptions { Order = McapReadOrder.FileOrder };

            var eager = reader.ReadMessages(options).Select(message => message.LogTime);
            var lazy = reader.EnumerateMessages(options).Select(message => message.LogTime);

            Assert.Equal(new ulong[] { 50, 10, 40, 20, 30 }, eager);
            Assert.Equal(eager, lazy);
        }

        [Fact]
        public void FiltersAndLimitsApplyInPhysicalOrder()
        {
            using var reader = new McapIndexedReader(new MemoryStream(BuildLazyTraversalIndexedFixture()), leaveOpen: false);
            var options = new McapReadOptions
            {
                Order = McapReadOrder.FileOrder,
                Topics = new List<string> { "/lazy/a" },
                StartTimeNs = 30,
                EndTimeNs = 50,
                MaxMessages = 2
            };

            var messages = reader.EnumerateMessages(options);

            Assert.Equal(new ulong[] { 50, 40 }, messages.Select(message => message.LogTime));
        }

        [Theory]
        [InlineData(McapReadOrder.LogTimeAscending)]
        [InlineData(McapReadOrder.LogTimeDescending)]
        public void IndexedEnumerationRejectsSortedOrders(McapReadOrder order)
        {
            using var reader = new McapIndexedReader(new MemoryStream(BuildLazyTraversalIndexedFixture()), leaveOpen: false);

            Assert.Throws<NotSupportedException>(() =>
                reader.EnumerateMessages(new McapReadOptions { Order = order }));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UnindexedEnumerationHonorsLinearFallback(bool summaryless)
        {
            var bytes = summaryless ? BuildLazyTraversalSummarylessFixture() : BuildUnindexedLatestBeforeFixture();
            using var reader = new McapIndexedReader(
                new MemoryStream(bytes), leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests);
            Assert.Empty(reader.Summary.ChunkIndexes);

            var messages = reader.EnumerateMessages(new McapReadOptions
            {
                Order = McapReadOrder.FileOrder,
                AllowLinearFallback = true
            }).ToList();

            Assert.Equal(summaryless ? new ulong[] { 1 } : new ulong[] { 30, 20, 10, 40, 25 },
                messages.Select(message => message.LogTime));
            Assert.Equal((ushort)1, messages[0].ChannelId);
            Assert.Equal(LazyTraversalPayload(summaryless ? "unindexed" : "a30"), messages[0].Data);
            Assert.Throws<InvalidOperationException>(() =>
                reader.EnumerateMessages(new McapReadOptions
                {
                    Order = McapReadOrder.FileOrder,
                    AllowLinearFallback = false
                }).ToList());
        }

        [Fact]
        public void IndexedEnumerationCanOnlyBeClaimedOnce()
        {
            using var reader = new McapIndexedReader(new MemoryStream(BuildLazyTraversalIndexedFixture()), leaveOpen: false);
            var messages = reader.EnumerateMessages(new McapReadOptions { Order = McapReadOrder.FileOrder });

            using var enumerator = messages.GetEnumerator();

            Assert.Throws<InvalidOperationException>(() => messages.GetEnumerator());
        }

        [Fact]
        public void UnindexedLatestBeforePreservesBoundsOnRepeatedReads()
        {
            var bytes = BuildUnindexedLatestBeforeFixture();
            using var stream = new MemoryStream(bytes);
            using var reader = new McapIndexedReader(stream, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests);
            Assert.Empty(reader.Summary.ChunkIndexes);

            var inclusive = reader.ReadLatestBefore(new McapReadOptions { EndTimeNs = 30, ValidateCrcs = false });

            Assert.Equal(new ushort[] { 1, 2 }, inclusive.Select(message => message.ChannelId));
            Assert.Equal(new ulong[] { 30, 20 }, inclusive.Select(message => message.LogTime));
            Assert.Equal(new[] { "{\"value\":\"a30\"}", "{\"value\":\"b20\"}" },
                inclusive.Select(message => Encoding.UTF8.GetString(message.Data)));

            var offset = bytes.AsSpan().IndexOf(LazyTraversalPayload("a30"));
            Assert.True(offset >= 0);
            var updated = LazyTraversalPayload("r30");
            Buffer.BlockCopy(updated, 0, bytes, offset, updated.Length);

            var exclusive = reader.ReadLatestBefore(new McapReadOptions
            {
                EndTimeNs = 40,
                UseOfficialEndTimeSemantics = true,
                ValidateCrcs = false
            });

            Assert.Equal(new ulong[] { 30, 20 }, exclusive.Select(message => message.LogTime));
            Assert.Equal(updated, exclusive[0].Data);
        }

        [Fact]
        public void UnindexedLatestBeforeAvoidsAllocatingTheEagerResultList()
        {
            const int messageCount = 4096;
            var bytes = BuildLatestBeforeAllocationFixture(messageCount);
            using var latestReader = new McapIndexedReader(
                new MemoryStream(bytes), leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests);
            using var scanStream = new MemoryStream(bytes);
            var scanner = new McapReader(scanStream);
            var summary = scanner.ReadSummary();
            var options = new McapReadOptions { EndTimeNs = messageCount, Order = McapReadOrder.FileOrder };
            Action<McapMessage> discard = _ => { };
            Assert.Empty(latestReader.Summary.ChunkIndexes);
            Assert.Single(latestReader.ReadLatestBefore(options));
            scanner.VisitSequentialMessages(summary.DataSectionEndOffset, discard,
                validateCrcs: options.ValidateCrcs, chunkUncompressedSizeLimit: options.ChunkUncompressedSizeLimit);

            var beforeScan = GC.GetAllocatedBytesForCurrentThread();
            scanner.VisitSequentialMessages(summary.DataSectionEndOffset, discard,
                validateCrcs: options.ValidateCrcs, chunkUncompressedSizeLimit: options.ChunkUncompressedSizeLimit);
            var scanBytes = GC.GetAllocatedBytesForCurrentThread() - beforeScan;

            var beforeLatest = GC.GetAllocatedBytesForCurrentThread();
            var latest = latestReader.ReadLatestBefore(options);
            var latestBytes = GC.GetAllocatedBytesForCurrentThread() - beforeLatest;

            Assert.Equal((ulong)messageCount, Assert.Single(latest).LogTime);
            Assert.True(latestBytes - scanBytes <= (long)messageCount * IntPtr.Size / 2,
                $"Expected latest-before to add less than a full result list to the same streaming scan (latest: {latestBytes}, scan: {scanBytes} bytes).");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void IndexedTraversalYieldsBeforeReadingADamagedLaterChunk(bool useDataLoader)
        {
            var bytes = BuildLazyTraversalIndexedFixture();
            using (var summaryStream = new MemoryStream(bytes))
            {
                var indexes = new McapReader(summaryStream).ReadSummary().ChunkIndexes
                    .OrderBy(chunk => chunk.ChunkStartOffset).ToArray();
                Assert.True(indexes.Length > 1);
                bytes[checked((int)indexes[1].ChunkStartOffset)] = McapWriter.OpcodeSchema;
            }

            if (useDataLoader)
            {
                using var loader = new McapDataLoader(
                    new MemoryStream(bytes), leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests);
                loader.Initialize();
                AssertLazyFirstReadPrecedesInvalidChunk(loader.CreateLazyIterator(new McapDataLoaderQuery())
                    .Select(message => message.LogTime));
            }
            else
            {
                using var reader = new McapIndexedReader(new MemoryStream(bytes), leaveOpen: false);
                AssertLazyFirstReadPrecedesInvalidChunk(reader.EnumerateMessages(
                    new McapReadOptions { Order = McapReadOrder.FileOrder }).Select(message => message.LogTime));
            }
        }

        private static void AssertLazyFirstReadPrecedesInvalidChunk(IEnumerable<ulong> timestamps)
        {
            using var enumerator = timestamps.GetEnumerator();
            Assert.True(enumerator.MoveNext());
            Assert.Equal(50UL, enumerator.Current);
            Assert.Throws<InvalidDataException>(() =>
            {
                while (enumerator.MoveNext())
                {
                }
            });
        }

        internal static byte[] BuildLazyTraversalIndexedFixture()
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, null, chunkSizeBytes: 96, leaveOpen: true))
            {
                WriteLazyTraversalChannels(recorder);
                recorder.WriteMessage(1, 50, LazyTraversalPayload("a50"));
                recorder.WriteMessage(2, 10, LazyTraversalPayload("b10"));
                recorder.WriteMessage(1, 40, LazyTraversalPayload("a40"));
                recorder.WriteMessage(2, 20, LazyTraversalPayload("b20"));
                recorder.WriteMessage(1, 30, LazyTraversalPayload("a30"));
            }

            return stream.ToArray();
        }

        private static byte[] BuildUnindexedLatestBeforeFixture()
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, null, UnindexedLazyTraversalOptions(), leaveOpen: true))
            {
                WriteLazyTraversalChannels(recorder);
                recorder.WriteMessage(1, 30, LazyTraversalPayload("a30"));
                recorder.WriteMessage(2, 20, LazyTraversalPayload("b20"));
                recorder.WriteMessage(1, 10, LazyTraversalPayload("a10"));
                recorder.WriteMessage(2, 40, LazyTraversalPayload("b40"));
                recorder.WriteMessage(1, 25, LazyTraversalPayload("a25"));
            }

            return stream.ToArray();
        }

        private static byte[] BuildLatestBeforeAllocationFixture(int messageCount)
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, null, UnindexedLazyTraversalOptions(), leaveOpen: true))
            {
                WriteLazyTraversalChannels(recorder);
                var payload = LazyTraversalPayload("allocation");
                for (var time = 1; time <= messageCount; time++)
                    recorder.WriteMessage(1, (ulong)time, payload);
            }

            return stream.ToArray();
        }

        private static byte[] BuildLazyTraversalSummarylessFixture()
        {
            using var stream = new MemoryStream();
            using var writer = new McapWriter(stream, leaveOpen: true);
            writer.WriteMagic();
            writer.WriteHeader("", "phase219-lazy-read");
            writer.WriteChannel(1, 0, "/lazy/unindexed", "json", null);
            writer.WriteMessage(1, 1, 1, 1, LazyTraversalPayload("unindexed"));
            writer.WriteDataEnd();
            writer.WriteFooter(0, 0, 0);
            writer.WriteMagic();
            return stream.ToArray();
        }

        private static McapWriterOptions UnindexedLazyTraversalOptions()
            => new McapWriterOptions { UseChunking = false, IndexTypes = McapIndexTypes.None };

        private static void WriteLazyTraversalChannels(McapRecorder recorder)
        {
            recorder.AddChannel(1, "/lazy/a", "json", "lazy.A", "jsonschema", "{}");
            recorder.AddChannel(2, "/lazy/b", "json", "lazy.B", "jsonschema", "{}");
        }

        private static byte[] LazyTraversalPayload(string value)
            => Encoding.UTF8.GetBytes("{\"value\":\"" + value + "\"}");
    }
}
