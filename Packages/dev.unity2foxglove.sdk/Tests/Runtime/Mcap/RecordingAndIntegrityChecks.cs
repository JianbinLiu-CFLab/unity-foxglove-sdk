// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests
// Purpose: MCAP CRC32, malformed input rejection, recorder stream ownership and close/finalize behavior.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// MCAP CRC32, malformed input rejection, recorder stream ownership and close/finalize behavior.
    /// Called in order by <see cref="Phase31Validation.Validate"/>.
    /// </summary>
    internal static class RecordingAndIntegrityChecks
    {
        /// <summary>CRC32 is deterministic and non-zero for non-empty input.</summary>
        internal static void VerifyCrc32Deterministic()
        {
            var data = new byte[] { 0x01, 0x02, 0x03, 0x04 };
            var c1 = Crc32Helper.Compute(data);
            var c2 = Crc32Helper.Compute(data);
            Check(c1 == c2, "CRC32 deterministic");
            Check(c1 != 0, "CRC32 non-zero for non-empty input");
        }

        /// <summary>CRC32 of empty input is zero.</summary>
        internal static void VerifyCrc32ZeroOnEmpty()
        {
            var crc = Crc32Helper.Compute(Array.Empty<byte>());
            Check(crc == 0, "CRC32 zero for empty input (0xFFFFFFFF XOR 0xFFFFFFFF = 0)");
        }

        /// <summary>A written chunk is read back with a valid CRC and its uncompressed size.</summary>
        internal static void VerifyCrc32Roundtrip()
        {
            // Write a minimal MCAP with one chunk, verify CRC matches on read.
            var ms = new MemoryStream();
            var w = new McapWriter(ms, leaveOpen: true);
            w.WriteMagic();
            w.WriteHeader("", "test");

            // Schema + one message in raw chunk buffer
            var chunkData = new MemoryStream();
            chunkData.WriteByte(0x05); // Message opcode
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

            var rawCrc = Crc32Helper.Compute(raw);
            var chunkOffset = (ulong)ms.Position;
            w.WriteChunk(100, 100, (ulong)raw.Length, rawCrc, "", (ulong)raw.Length, raw);
            var chunkLen = (ulong)ms.Position - chunkOffset;

            // Summary section: schema, channel, statistics, chunk index, summary offsets
            var sumStart = (ulong)ms.Position;

            var schemaGrpStart = (ulong)ms.Position;
            w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
            var schemaGrpLen = (ulong)ms.Position - schemaGrpStart;

            var channelGrpStart = (ulong)ms.Position;
            w.WriteChannel(1, 1, "/test", "json", new Dictionary<string, string>());
            var channelGrpLen = (ulong)ms.Position - channelGrpStart;

            var statsGrpStart = (ulong)ms.Position;
            w.WriteStatistics(1, 1, 1, 0, 0, 1, 100, 100,
                new Dictionary<ushort, ulong> { [1] = 1 });
            var statsGrpLen = (ulong)ms.Position - statsGrpStart;

            var chunkIdxGrpStart = (ulong)ms.Position;
            w.WriteChunkIndex(100, 100, chunkOffset, chunkLen,
                new Dictionary<ushort, ulong>(), 0, "", (ulong)raw.Length, (ulong)raw.Length);
            var chunkIdxGrpLen = (ulong)ms.Position - chunkIdxGrpStart;

            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x03, schemaGrpStart, schemaGrpLen);
            w.WriteSummaryOffset(0x04, channelGrpStart, channelGrpLen);
            w.WriteSummaryOffset(0x0B, statsGrpStart, statsGrpLen);
            w.WriteSummaryOffset(0x08, chunkIdxGrpStart, chunkIdxGrpLen);

            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            w.Flush();

            // Read back
            ms.Position = 0;
            var reader = new McapReader(ms);
            var summary = reader.ReadSummary();
            Check(summary.ChunkIndexes.Count == 1, "roundtrip: one chunk index");
            var ci = summary.ChunkIndexes[0];
            var uncompressed = reader.ReadChunkRecords(ci.ChunkStartOffset, ci.ChunkLength, out var crcValid);
            Check(crcValid, "roundtrip: chunk CRC passes");
            Check(uncompressed.Length == raw.Length, "roundtrip: uncompressed size matches");
        }

        /// <summary>The reader rejects a file with a wrong leading magic.</summary>
        internal static void VerifyMalformedMagicRejected()
        {
            var ms = new MemoryStream(new byte[45]);
            var reader = new McapReader(ms);
            try { reader.ReadSummary(); Check(false, "magic: should have thrown"); }
            catch (InvalidDataException) { /* expected */ }
        }

        /// <summary>The reader rejects a truncated stream.</summary>
        internal static void VerifyTruncatedStreamRejected()
        {
            // Stream shorter than the minimum valid MCAP (magic + footer + trailing magic = 45 bytes).
            var ms = new MemoryStream(new byte[16]);
            var reader = new McapReader(ms);
            try { reader.ReadSummary(); Check(false, "truncated stream: should have thrown"); }
            catch (EndOfStreamException) { /* expected — too short to read anything */ }
            catch (InvalidDataException) { /* also acceptable */ }
        }

        /// <summary>The reader rejects a file with a wrong trailing magic.</summary>
        internal static void VerifyTrailingMagicMismatchRejected()
        {
            var bytes = BuildMinimalSummaryOnlyMcap();
            bytes[bytes.Length - 1] ^= 0xFF;
            var reader = new McapReader(new MemoryStream(bytes));
            try { reader.ReadSummary(); Check(false, "trailing magic mismatch: should have thrown"); }
            catch (InvalidDataException) { /* expected */ }
        }

        /// <summary>Recorder close still writes the trailing magic after a recording failure.</summary>
        internal static void VerifyRecorderCloseFinalizesAfterFailureFlag()
        {
            using var ms = new MemoryStream();
            using var recorder = new McapRecorder(ms);

            var failedField = typeof(McapRecorder).GetField("_recordingFailed", BindingFlags.Instance | BindingFlags.NonPublic);
            Check(failedField != null, "recorder exposes internal failure flag for close robustness test");
            failedField.SetValue(recorder, true);

            recorder.Close();

            var bytes = ms.ToArray();
            Check(HasTrailingMagic(bytes), "recorder close writes trailing magic even after recording failure");
        }

        /// <summary>A recorder that owns its file stream finalizes and closes it on dispose.</summary>
        internal static void VerifyRecorderOwnsFileStreamWhenRequested()
        {
            var path = Path.Combine(Path.GetTempPath(), "unity2foxglove_owned_recorder_stream.mcap");
            try
            {
                var fileStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                using (var recorder = new McapRecorder(fileStream, leaveOpen: false))
                {
                    recorder.WriteMetadata("test", "{}");
                }

                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    // Opening with FileShare.None proves the recorder released its owned FileStream.
                }

                var bytes = File.ReadAllBytes(path);
                Check(HasTrailingMagic(bytes), "owned recorder stream is finalized and closed for exclusive reopen");
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
        }

        static bool HasTrailingMagic(byte[] bytes)
        {
            var magic = McapWriter.Magic;
            if (bytes == null || bytes.Length < magic.Length)
                return false;
            for (var i = 0; i < magic.Length; i++)
                if (bytes[bytes.Length - magic.Length + i] != magic[i])
                    return false;
            return true;
        }

        /// <summary>A chunk CRC mismatch is reported without throwing.</summary>
        internal static void VerifyCrcMismatchDetected()
        {
            var bytes = BuildChunkMcap(crcOverride: 0xDEADBEEF);
            var ms = new MemoryStream(bytes);
            var reader = new McapReader(ms);
            var summary = reader.ReadSummary();
            var ci = summary.ChunkIndexes[0];
            reader.ReadChunkRecords(ci.ChunkStartOffset, ci.ChunkLength, out var crcValid);
            Check(!crcValid, "CRC mismatch detected without throwing");
        }

        /// <summary>A channel with an empty topic is decoded with the empty topic kept.</summary>
        internal static void VerifyZeroLengthTopicHandled()
        {
            var ms = new MemoryStream();
            var w = new McapWriter(ms, leaveOpen: true);
            w.WriteMagic();
            w.WriteHeader("", "test");
            w.WriteDataEnd();
            var sumStart = (ulong)ms.Position;
            // Channel with zero-length topic
            w.WriteChannel(1, 0, "", "json", new Dictionary<string, string>());
            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x04, sumStart, (ulong)ms.Position - sumStart);
            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            ms.Position = 0;
            var reader = new McapReader(ms);
            var summary = reader.ReadSummary();
            Check(summary.Channels.Count == 1, "zero topic: channel decoded");
            Check(summary.Channels[0].Topic == "", "zero topic: empty string preserved");
        }

        /// <summary>The reader rejects an attachment record in the summary section.</summary>
        internal static void VerifyAttachmentInSummaryRejected()
        {
            // Craft a minimal MCAP with an attachment record in the summary section.
            var ms = new MemoryStream();
            var w = new McapWriter(ms, leaveOpen: true);
            w.WriteMagic();
            w.WriteHeader("", "test");
            w.WriteDataEnd();

            // Write an Attachment record (opcode 0x09) in summary
            var sumStart = (ulong)ms.Position;
            var attInner = new MemoryStream();
            McapWriter.WriteU64(attInner, 100); // log time
            McapWriter.WriteU64(attInner, 100); // create time
            McapWriter.WriteString(attInner, "calibration"); // name
            McapWriter.WriteString(attInner, "application/json"); // media type
            McapWriter.WriteLengthPrefixedBytes(attInner, new byte[] { 1, 2, 3 }); // data
            var attBytes = attInner.ToArray();
            ms.WriteByte(0x09);
            McapWriter.WriteU64(ms, (ulong)attBytes.Length);
            ms.Write(attBytes, 0, attBytes.Length);

            // Also have a valid schema so summary section isn't completely empty
            var schemaGrpStart = (ulong)ms.Position;
            w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
            var schemaGrpLen = (ulong)ms.Position - schemaGrpStart;

            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x03, schemaGrpStart, schemaGrpLen);

            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            ms.Position = 0;

            var reader = new McapReader(ms);
            try
            {
                reader.ReadSummary();
                Check(false, "attachment in summary: should have thrown");
            }
            catch (InvalidDataException)
            {
                // Attachment records belong in the data section, never the summary.
            }
        }

        /// <summary>The reader skips attachment index records and still decodes schemas.</summary>
        internal static void VerifyAttachmentIndexSafeSkip()
        {
            var ms = new MemoryStream();
            var w = new McapWriter(ms, leaveOpen: true);
            w.WriteMagic();
            w.WriteHeader("", "test");
            w.WriteDataEnd();

            var sumStart = (ulong)ms.Position;
            var idxInner = new MemoryStream();
            McapWriter.WriteU64(idxInner, 0); // attachment offset
            McapWriter.WriteU64(idxInner, 0); // attachment length
            McapWriter.WriteU64(idxInner, 100); // log time
            McapWriter.WriteU64(idxInner, 100); // create time
            McapWriter.WriteU64(idxInner, 3); // data size
            McapWriter.WriteString(idxInner, "calibration");
            McapWriter.WriteString(idxInner, "application/json");
            var idxBytes = idxInner.ToArray();
            ms.WriteByte(0x0A);
            McapWriter.WriteU64(ms, (ulong)idxBytes.Length);
            ms.Write(idxBytes, 0, idxBytes.Length);

            var schemaGrpStart = (ulong)ms.Position;
            w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
            var schemaGrpLen = (ulong)ms.Position - schemaGrpStart;
            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x03, schemaGrpStart, schemaGrpLen);
            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            ms.Position = 0;

            var reader = new McapReader(ms);
            var summary = reader.ReadSummary();
            Check(summary.Schemas.Count == 1, "attachment index skip: schema still decoded");
        }

        /// <summary>Builds a finalized MCAP file with only a summary section.</summary>
        internal static byte[] BuildMinimalSummaryOnlyMcap()
        {
            var ms = new MemoryStream();
            var w = new McapWriter(ms, leaveOpen: true);
            w.WriteMagic();
            w.WriteHeader("", "test");
            w.WriteDataEnd();
            var sumStart = (ulong)ms.Position;
            var schemaGrpStart = (ulong)ms.Position;
            w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
            var schemaGrpLen = (ulong)ms.Position - schemaGrpStart;
            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x03, schemaGrpStart, schemaGrpLen);
            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            w.Flush();
            return ms.ToArray();
        }

        static byte[] BuildChunkMcap(uint? crcOverride = null)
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

            var chunkOffset = (ulong)ms.Position;
            var crc = crcOverride ?? Crc32Helper.Compute(raw);
            w.WriteChunk(100, 100, (ulong)raw.Length, crc, "", (ulong)raw.Length, raw);
            var chunkLen = (ulong)ms.Position - chunkOffset;

            var sumStart = (ulong)ms.Position;
            var chunkIdxGrpStart = (ulong)ms.Position;
            w.WriteChunkIndex(100, 100, chunkOffset, chunkLen,
                new Dictionary<ushort, ulong>(), 0, "", (ulong)raw.Length, (ulong)raw.Length);
            var chunkIdxGrpLen = (ulong)ms.Position - chunkIdxGrpStart;
            var sumOffStart = (ulong)ms.Position;
            w.WriteSummaryOffset(0x08, chunkIdxGrpStart, chunkIdxGrpLen);
            w.WriteFooter(sumStart, sumOffStart, 0);
            w.WriteMagic();
            w.Flush();
            return ms.ToArray();
        }

        static void Check(bool condition, string description)
        {
            if (!condition)
                throw new Exception($"[Phase31] Check failed: {description}");
        }
    }
}
