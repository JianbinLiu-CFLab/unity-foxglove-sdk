// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Unit tests for MCAP CRC32 integrity, malformed input rejection, recorder ownership, and replay stream disposal.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Covers MCAP CRC32 integrity, malformed summary rejection, recorder close/ownership, and replay stream release.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapIntegrityAndOwnershipTests
    {
        [Fact]
        public void Crc32IsDeterministicAndZeroOnEmpty()
        {
            var data = new byte[] { 0x01, 0x02, 0x03, 0x04 };
            var first = Crc32Helper.Compute(data);
            var second = Crc32Helper.Compute(data);
            Assert.Equal(first, second);
            Assert.NotEqual(0u, first);
            Assert.Equal(0u, Crc32Helper.Compute(Array.Empty<byte>()));
        }

        [Fact]
        public void ChunkCrcRoundtripMatchesAndMismatchIsReportedWithoutThrowing()
        {
            var validBytes = BuildChunkMcap(crcOverride: null, out var rawLength);
            using (var ms = new MemoryStream(validBytes))
            {
                var reader = new McapReader(ms);
                var summary = reader.ReadSummary();
                var index = Assert.Single(summary.ChunkIndexes);
                var uncompressed = reader.ReadChunkRecords(index.ChunkStartOffset, index.ChunkLength, out var crcValid);
                Assert.True(crcValid);
                Assert.Equal(rawLength, uncompressed.Length);
            }

            var corruptBytes = BuildChunkMcap(crcOverride: 0xDEADBEEFu, out _);
            using (var ms = new MemoryStream(corruptBytes))
            {
                var reader = new McapReader(ms);
                var summary = reader.ReadSummary();
                var index = Assert.Single(summary.ChunkIndexes);
                reader.ReadChunkRecords(index.ChunkStartOffset, index.ChunkLength, out var crcValid);
                Assert.False(crcValid);
            }
        }

        [Fact]
        public void MalformedMagicTruncatedStreamAndTrailingMagicMismatchAreRejected()
        {
            Assert.Throws<InvalidDataException>(() => new McapReader(new MemoryStream(new byte[45])).ReadSummary());

            var truncated = new McapReader(new MemoryStream(new byte[16]));
            var truncatedEx = Record.Exception(() => truncated.ReadSummary());
            Assert.True(truncatedEx is EndOfStreamException or InvalidDataException,
                $"Expected EndOfStreamException or InvalidDataException, got {truncatedEx?.GetType().Name}.");

            var badTrailing = BuildMinimalSummaryOnlyMcap();
            badTrailing[^1] ^= 0xFF;
            Assert.Throws<InvalidDataException>(() => new McapReader(new MemoryStream(badTrailing)).ReadSummary());
        }

        [Fact]
        public void RecorderCloseFinalizesAfterFailureAndReleasesOwnedFileStream()
        {
            using (var ms = new MemoryStream())
            using (var recorder = new McapRecorder(ms))
            {
                var failedField = typeof(McapRecorder).GetField("_recordingFailed", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(failedField);
                failedField.SetValue(recorder, true);
                recorder.Close();
                Assert.True(HasTrailingMagic(ms.ToArray()));
            }

            var path = Path.Combine(Path.GetTempPath(), $"u2f-owned-stream-{Guid.NewGuid():N}.mcap");
            try
            {
                var fileStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                using (var recorder = new McapRecorder(fileStream, leaveOpen: false))
                {
                    recorder.WriteMetadata("test", "{}");
                }

                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }

                Assert.True(HasTrailingMagic(File.ReadAllBytes(path)));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ZeroLengthTopicIsPreservedAndAttachmentRecordsFollowSummaryRules()
        {
            using (var ms = new MemoryStream())
            {
                var w = new McapWriter(ms, leaveOpen: true);
                w.WriteMagic();
                w.WriteHeader("", "test");
                w.WriteDataEnd();
                var sumStart = (ulong)ms.Position;
                w.WriteChannel(1, 0, "", "json", new Dictionary<string, string>());
                var sumOffStart = (ulong)ms.Position;
                w.WriteSummaryOffset(0x04, sumStart, (ulong)ms.Position - sumStart);
                w.WriteFooter(sumStart, sumOffStart, 0);
                w.WriteMagic();
                ms.Position = 0;

                var summary = new McapReader(ms).ReadSummary();
                var channel = Assert.Single(summary.Channels);
                Assert.Equal("", channel.Topic);
            }

            using (var ms = new MemoryStream())
            {
                var w = new McapWriter(ms, leaveOpen: true);
                w.WriteMagic();
                w.WriteHeader("", "test");
                w.WriteDataEnd();
                var sumStart = (ulong)ms.Position;
                var attInner = new MemoryStream();
                McapWriter.WriteU64(attInner, 100);
                McapWriter.WriteU64(attInner, 100);
                McapWriter.WriteString(attInner, "calibration");
                McapWriter.WriteString(attInner, "application/json");
                McapWriter.WriteLengthPrefixedBytes(attInner, new byte[] { 1, 2, 3 });
                var attBytes = attInner.ToArray();
                ms.WriteByte(0x09);
                McapWriter.WriteU64(ms, (ulong)attBytes.Length);
                ms.Write(attBytes, 0, attBytes.Length);
                var schemaStart = (ulong)ms.Position;
                w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
                var schemaLen = (ulong)ms.Position - schemaStart;
                var sumOffStart = (ulong)ms.Position;
                w.WriteSummaryOffset(0x03, schemaStart, schemaLen);
                w.WriteFooter(sumStart, sumOffStart, 0);
                w.WriteMagic();
                ms.Position = 0;

                Assert.Throws<InvalidDataException>(() => new McapReader(ms).ReadSummary());
            }

            using (var ms = new MemoryStream())
            {
                var w = new McapWriter(ms, leaveOpen: true);
                w.WriteMagic();
                w.WriteHeader("", "test");
                w.WriteDataEnd();
                var sumStart = (ulong)ms.Position;
                var idxInner = new MemoryStream();
                McapWriter.WriteU64(idxInner, 0);
                McapWriter.WriteU64(idxInner, 0);
                McapWriter.WriteU64(idxInner, 100);
                McapWriter.WriteU64(idxInner, 100);
                McapWriter.WriteU64(idxInner, 3);
                McapWriter.WriteString(idxInner, "calibration");
                McapWriter.WriteString(idxInner, "application/json");
                var idxBytes = idxInner.ToArray();
                ms.WriteByte(0x0A);
                McapWriter.WriteU64(ms, (ulong)idxBytes.Length);
                ms.Write(idxBytes, 0, idxBytes.Length);
                var schemaStart = (ulong)ms.Position;
                w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
                var schemaLen = (ulong)ms.Position - schemaStart;
                var sumOffStart = (ulong)ms.Position;
                w.WriteSummaryOffset(0x03, schemaStart, schemaLen);
                w.WriteFooter(sumStart, sumOffStart, 0);
                w.WriteMagic();
                ms.Position = 0;

                var summary = new McapReader(ms).ReadSummary();
                Assert.Single(summary.Schemas);
            }
        }

        [Fact]
        public void ReplayRejectsUnfinalizedFileAndDisposesPreviousStreamOnReload()
        {
            var unfinalized = Path.Combine(Path.GetTempPath(), $"u2f-unfinalized-{Guid.NewGuid():N}.mcap");
            var first = Path.Combine(Path.GetTempPath(), $"u2f-replay-first-{Guid.NewGuid():N}.mcap");
            var second = Path.Combine(Path.GetTempPath(), $"u2f-replay-second-{Guid.NewGuid():N}.mcap");
            try
            {
                var bytes = new byte[64];
                Buffer.BlockCopy(McapWriter.Magic, 0, bytes, 0, McapWriter.Magic.Length);
                File.WriteAllBytes(unfinalized, bytes);

                var logger = new CaptureLogger();
                var controller = new ReplayController(logger, null, null);
                controller.Enable(unfinalized, playbackClock: null, recordingEnabled: false);
                Assert.False(controller.IsEnabled);
                Assert.Contains(Path.GetFileName(unfinalized), logger.LastError);
                Assert.Contains("not finalized", logger.LastError);

                File.WriteAllBytes(first, BuildMinimalSummaryOnlyMcap());
                File.WriteAllBytes(second, BuildMinimalSummaryOnlyMcap());
                using var engine = new McapReplayEngine();
                var streamField = typeof(McapReplayEngine).GetField("_stream", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(streamField);
                engine.Load(first);
                var previousStream = Assert.IsAssignableFrom<Stream>(streamField.GetValue(engine));
                engine.Load(second);
                Assert.Throws<ObjectDisposedException>(() => _ = previousStream.Position);
            }
            finally
            {
                foreach (var path in new[] { unfinalized, first, second })
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
            }
        }

        private static bool HasTrailingMagic(byte[] bytes)
        {
            var magic = McapWriter.Magic;
            if (bytes == null || bytes.Length < magic.Length)
                return false;
            for (var i = 0; i < magic.Length; i++)
            {
                if (bytes[bytes.Length - magic.Length + i] != magic[i])
                    return false;
            }
            return true;
        }

        private static byte[] BuildMinimalSummaryOnlyMcap()
        {
            var ms = new MemoryStream();
            var w = new McapWriter(ms, leaveOpen: true);
            w.WriteMagic();
            w.WriteHeader("", "test");
            w.WriteDataEnd();
            var sumStart = (ulong)ms.Position;
            var schemaStart = (ulong)ms.Position;
            w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
            var schemaLen = (ulong)ms.Position - schemaStart;
            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x03, schemaStart, schemaLen);
            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            w.Flush();
            return ms.ToArray();
        }

        private static byte[] BuildChunkMcap(uint? crcOverride, out int rawLength)
        {
            var ms = new MemoryStream();
            var w = new McapWriter(ms, leaveOpen: true);
            w.WriteMagic();
            w.WriteHeader("", "test");

            var chunkData = new MemoryStream();
            chunkData.WriteByte(0x05);
            var msgInner = new MemoryStream();
            McapWriter.WriteU16(msgInner, 1);
            McapWriter.WriteU32(msgInner, 1);
            McapWriter.WriteU64(msgInner, 100);
            McapWriter.WriteU64(msgInner, 100);
            msgInner.WriteByte(42);
            var msgBytes = msgInner.ToArray();
            McapWriter.WriteU64(chunkData, (ulong)msgBytes.Length);
            chunkData.Write(msgBytes, 0, msgBytes.Length);
            var raw = chunkData.ToArray();
            rawLength = raw.Length;

            var chunkOffset = (ulong)ms.Position;
            var crc = crcOverride ?? Crc32Helper.Compute(raw);
            w.WriteChunk(100, 100, (ulong)raw.Length, crc, "", (ulong)raw.Length, raw);
            var chunkLen = (ulong)ms.Position - chunkOffset;

            var sumStart = (ulong)ms.Position;
            var chunkIdxStart = (ulong)ms.Position;
            w.WriteChunkIndex(100, 100, chunkOffset, chunkLen,
                new Dictionary<ushort, ulong>(), 0, "", (ulong)raw.Length, (ulong)raw.Length);
            var chunkIdxLen = (ulong)ms.Position - chunkIdxStart;
            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x08, chunkIdxStart, chunkIdxLen);
            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            w.Flush();
            return ms.ToArray();
        }

        private sealed class CaptureLogger : IFoxgloveLogger
        {
            public string LastError { get; private set; } = string.Empty;
            public void LogWarning(string message) { }
            public void LogError(string message) => LastError = message ?? string.Empty;
        }
    }
}
