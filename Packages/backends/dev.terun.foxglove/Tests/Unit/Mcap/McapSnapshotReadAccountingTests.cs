// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    public sealed class McapSnapshotReadAccountingTests
    {
        [Fact]
        public void CompressedSnapshotCountsSelectionAndPayloadReads()
        {
            var path = Path.Combine(Path.GetTempPath(), $"snapshot-accounting-{Guid.NewGuid():N}.mcap");
            try
            {
                WriteSnapshotAccountingRecording(path);
                using var engine = new McapReplayEngine();
                engine.Load(path);
                var output = engine.Snapshot(20UL, new List<McapMessage>());
                Assert.Equal(new ushort[] { 1, 2 }, output.ConvertAll(message => message.ChannelId));
                Assert.Equal(4, engine.LastSnapshotMetrics.DecompressedChunks);
                Assert.Equal(2, engine.LastSnapshotMetrics.ScanChunkReads);
                Assert.Equal(2, engine.LastSnapshotMetrics.PayloadChunkReads);
                Assert.Equal(1, engine.LastSnapshotMetrics.PeakBufferedChunkCount);
                Assert.True(engine.LastSnapshotMetrics.PeakBufferedChunkBytes > 16 * 1024);
                Assert.Equal(2, engine.LastSnapshotMetrics.PayloadCopies);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void SnapshotCannotCompleteAfterSelectedPayloadChunkFailsCrc()
        {
            var path = Path.Combine(Path.GetTempPath(), $"snapshot-payload-crc-{Guid.NewGuid():N}.mcap");
            try
            {
                WriteSnapshotAccountingRecording(path);
                ulong oldOffset;
                ulong winnerOffset;
                using (var stream = File.OpenRead(path))
                {
                    var chunks = new McapReader(stream).ReadSummary().ChunkIndexes;
                    Assert.Equal(2, chunks.Count);
                    oldOffset = chunks[0].ChunkStartOffset;
                    winnerOffset = chunks[1].ChunkStartOffset;
                }

                FlipSnapshotChunkCrc(path, oldOffset);
                var logger = new SnapshotStageLogger(() => FlipSnapshotChunkCrc(path, winnerOffset));
                using var engine = new McapReplayEngine(logger)
                {
                    CrcMismatchPolicy = McapReplayEngine.CorruptChunkPolicy.Skip
                };
                engine.Load(path);
                var output = new List<McapMessage>();
                Assert.Throws<InvalidDataException>(() => engine.Snapshot(20UL, output));
                Assert.True(logger.ReachedSecondSelectionChunk);
                Assert.Contains(logger.Warnings, message => message.Contains("Snapshot payload chunk CRC mismatch", StringComparison.Ordinal));
                Assert.Empty(output);
                Assert.Equal(1, engine.LastSnapshotMetrics.PayloadChunkReads);
                Assert.Equal(0, engine.LastSnapshotMetrics.ReturnedMessages);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static void WriteSnapshotAccountingRecording(string path)
        {
            using var stream = File.Create(path);
            using var recorder = new McapRecorder(stream, null, new McapWriterOptions
            {
                ChunkSizeBytes = 4 * 1024,
                Compression = "lz4"
            });
            recorder.AddChannel(1, "/snapshot-first", "json", "", "", "");
            recorder.AddChannel(2, "/snapshot-second", "json", "", "", "");
            var random = new Random(222);
            var first = new byte[16 * 1024];
            var second = new byte[16 * 1024];
            random.NextBytes(first);
            random.NextBytes(second);
            recorder.WriteMessage(1, 10UL, first);
            recorder.WriteMessage(2, 20UL, second);
            recorder.Close();
        }

        private static void FlipSnapshotChunkCrc(string path, ulong start)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            var position = checked((long)start + 1 + sizeof(ulong) + 3 * sizeof(ulong));
            stream.Position = position;
            Span<byte> bytes = stackalloc byte[sizeof(uint)];
            stream.ReadExactly(bytes);
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            Assert.NotEqual(0U, crc);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, crc == 1 ? 2U : crc ^ 1U);
            stream.Position = position;
            stream.Write(bytes);
        }

        private sealed class SnapshotStageLogger : IFoxgloveLogger
        {
            private readonly Action _afterSelection;
            internal bool ReachedSecondSelectionChunk { get; private set; }
            internal List<string> Warnings { get; } = new();

            internal SnapshotStageLogger(Action afterSelection) => _afterSelection = afterSelection;

            public void Log(string message) { }
            public void LogError(string message) { }
            public void LogWarning(string message)
            {
                Warnings.Add(message);
                if (!ReachedSecondSelectionChunk && message.Contains("Snapshot chunk CRC mismatch", StringComparison.Ordinal))
                {
                    ReachedSecondSelectionChunk = true;
                    _afterSelection();
                }
            }
        }
    }
}
