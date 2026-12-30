// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Steady-state allocation budgets for the MCAP writer, recorder chunk path and amendment copy.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>
    /// Pins the reuse of recorder, writer and amendment buffers through the
    /// bytes the current thread allocates while recording.
    /// </summary>
    [Trait("Domain", "Mcap")]
    [Collection(nameof(McapWriterAllocationTestCollection))]
    public sealed class McapWriterAllocationTests
    {
        private const int ChunkSizeBytes = 16 * 1024;
        private const int PayloadBytes = 1024;
        private const int MeasuredMessages = 1600;

        /// <summary>Messages between chunk flushes allocate nothing, whatever the compression.</summary>
        [Theory]
        [InlineData("")]
        [InlineData("lz4")]
        [InlineData("zstd")]
        public void ChunkedMessagesAllocateNothingBetweenFlushes(string compression)
        {
            var writes = MeasureSteadyStateMessageAllocations(compression).MessageWrites;
            Assert.NotEmpty(writes);
            Assert.Equal(0L, writes.Max());
        }

        /// <summary>
        /// A chunk flush reuses the recorder's index scratch state, LZ4 output stream,
        /// zstd compressor and zstd output buffer.
        /// </summary>
        [Theory]
        [InlineData("", 496)]
        [InlineData("lz4", 1016)]
        [InlineData("zstd", 496)]
        public void ChunkFlushStaysWithinTheReuseBudget(string compression, long budgetBytes)
        {
            var flushes = MeasureSteadyStateMessageAllocations(compression).ChunkFlushes;
            Assert.NotEmpty(flushes);
            var largest = flushes.Max();
            Assert.True(largest <= budgetBytes, $"Largest chunk flush allocated {largest} bytes; budget is {budgetBytes}.");
        }

        /// <summary>The first chunk fills without growing the chunk buffer.</summary>
        [Fact]
        public void FirstChunkFillsWithoutGrowingTheChunkBuffer()
        {
            var output = new MemoryStream(1 << 20);
            using var recorder = new McapRecorder(
                output,
                null,
                new McapWriterOptions { ChunkSizeBytes = ChunkSizeBytes },
                leaveOpen: true);
            recorder.AddChannel(1, "/allocation/first-chunk", "json", "Allocation", "jsonschema", "{}");
            var payload = new byte[512];

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < 25; index++)
                recorder.WriteMessage(1, (ulong)index + 1, payload);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(allocated <= 2048, $"Filling the first chunk allocated {allocated} bytes.");
        }

        /// <summary>String and string-map writes allocate nothing once the writer is warm.</summary>
        [Fact]
        public void StringAndStringMapWritesAllocateNothingAfterWarmup()
        {
            var stream = new MemoryStream(1 << 20);
            var empty = new Dictionary<string, string>();
            var single = new Dictionary<string, string> { ["a"] = "1" };
            var several = new Dictionary<string, string> { ["c"] = "3", ["a"] = "1", ["b"] = "2" };
            var text = new string('x', 2000) + "é中";
            for (var warmup = 0; warmup < 4; warmup++)
                WriteStringSamples(stream, text, empty, single, several);
            stream.Position = 0;

            var before = GC.GetAllocatedBytesForCurrentThread();
            WriteStringSamples(stream, text, empty, single, several);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0, allocated);
        }

        /// <summary>Amending a file larger than the transfer buffer does not allocate a fresh 64 KiB buffer.</summary>
        [Fact]
        public void AmendmentCopyReusesThePooledTransferBuffer()
        {
            var directory = Path.Combine(Path.GetTempPath(), "u2f-amend-alloc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                long allocated = 0;
                for (var run = 0; run < 2; run++)
                {
                    var path = Path.Combine(directory, run + ".mcap");
                    WriteLargeRecording(path);
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    using (var amendment = new McapAmendmentWriter(path))
                    {
                        amendment.AddMetadata("allocation", new Dictionary<string, string> { ["run"] = "1" });
                        amendment.Close();
                    }
                    allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                }

                Assert.True(allocated < 64 * 1024, $"Amending a 1.2 MiB file allocated {allocated} bytes.");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private static (List<long> MessageWrites, List<long> ChunkFlushes) MeasureSteadyStateMessageAllocations(string compression)
        {
            var output = new MemoryStream(8 << 20);
            var payload = new byte[PayloadBytes];
            new Random(7).NextBytes(payload);
            using var recorder = new McapRecorder(
                output,
                null,
                new McapWriterOptions { ChunkSizeBytes = ChunkSizeBytes, Compression = compression },
                leaveOpen: true);
            recorder.AddChannel(1, "/allocation/steady", "json", "Allocation", "jsonschema", "{}");
            ulong logTime = 1;
            var messageWrites = new List<long>(MeasuredMessages);
            var chunkFlushes = new List<long>();
            Assert.True(GC.TryStartNoGCRegion(8 << 20), "Steady-state allocation sampling requires a GC-free window.");
            try
            {
                for (var index = 0; index < 2000; index++)
                    recorder.WriteMessage(1, logTime++, payload);

                for (var index = 0; index < MeasuredMessages; index++)
                {
                    var beforePosition = output.Position;
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    recorder.WriteMessage(1, logTime++, payload);
                    var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    var samples = output.Position == beforePosition ? messageWrites : chunkFlushes;
                    samples.Add(bytes);
                }
            }
            finally
            {
                GC.EndNoGCRegion();
            }

            return (messageWrites, chunkFlushes);
        }

        private static void WriteStringSamples(
            Stream stream,
            string text,
            Dictionary<string, string> empty,
            Dictionary<string, string> single,
            Dictionary<string, string> several)
        {
            McapWriter.WriteString(stream, text);
            McapWriter.WriteStringMap(stream, null);
            McapWriter.WriteStringMap(stream, empty);
            McapWriter.WriteStringMap(stream, single);
            McapWriter.WriteStringMap(stream, several);
        }

        private static void WriteLargeRecording(string path)
        {
            var payload = new byte[4096];
            new Random(3).NextBytes(payload);
            using var file = File.Create(path);
            using var recorder = new McapRecorder(file, null, new McapWriterOptions { ChunkSizeBytes = 64 * 1024 }, leaveOpen: true);
            recorder.AddChannel(1, "/allocation/amend", "json", "Allocation", "jsonschema", "{}");
            for (var index = 0; index < 300; index++)
                recorder.WriteMessage(1, (ulong)index + 1, payload);
            recorder.Close();
        }
    }

    [CollectionDefinition(nameof(McapWriterAllocationTestCollection), DisableParallelization = true)]
    public sealed class McapWriterAllocationTestCollection
    {
    }
}
