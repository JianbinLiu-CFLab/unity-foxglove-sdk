// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Behavioral tests for MCAP writer options, streaming reader and query parity,
//          post-recording amendment writer, and McapRecordReader bounds hardening.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Covers writer option layouts/CRCs, streaming reader parity, amendment lifecycle, and test record reader bounds.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapWriterStreamingAndAmendmentTests
    {
        /// <summary>Writer option defaults, normalization masking, and unsupported compression checks hold.</summary>
        [Fact]
        public void WriterOptionDefaultsNormalizationAndUnsupportedCompressionBehaveAsSpecified()
        {
            Assert.Equal(McapRecorder.DefaultChunkSizeBytes, McapWriterOptions.DefaultChunkSizeBytes);

            var defaults = McapWriterOptions.Normalize(null);
            Assert.True(defaults.UseChunking);
            Assert.Equal(McapIndexTypes.All, defaults.IndexTypes);
            Assert.True(defaults.RepeatChannels);
            Assert.True(defaults.RepeatSchemas);
            Assert.True(defaults.UseStatistics);
            Assert.True(defaults.UseSummaryOffsets);
            Assert.True(defaults.EnableCrcs);
            Assert.False(defaults.EnableDataCrcs);

            var normalized = McapWriterOptions.Normalize(new McapWriterOptions
            {
                ChunkSizeBytes = -1,
                Compression = null,
                UseChunking = false,
                IndexTypes = McapIndexTypes.All
            });
            Assert.Equal(McapRecorder.DefaultChunkSizeBytes, normalized.ChunkSizeBytes);
            Assert.Equal(McapRecorder.DefaultChunkSizeBytes, McapWriterOptions.Normalize(new McapWriterOptions { ChunkSizeBytes = 0 }).ChunkSizeBytes);
            Assert.Equal(string.Empty, normalized.Compression);
            Assert.False(normalized.HasIndex(McapIndexTypes.Chunk));
            Assert.False(normalized.HasIndex(McapIndexTypes.Message));
            Assert.True(normalized.HasIndex(McapIndexTypes.Attachment));
            Assert.True(normalized.HasIndex(McapIndexTypes.Metadata));

            Assert.Throws<NotSupportedException>(() =>
                McapWriterOptions.Normalize(new McapWriterOptions { Compression = "brotli" }));
        }

        /// <summary>Default, direct, summary/index-gated, and CRC-gated writer layouts emit expected MCAP records.</summary>
        [Fact]
        public void WriterLayoutsHonorChunkingIndexesSummariesAndIndependentCrcGates()
        {
            var defaultRecords = Parse(CreateWriterSample(new McapWriterOptions { ChunkSizeBytes = 96 }));
            Assert.Equal(1, Count(defaultRecords, McapWriter.OpcodeChunk));
            Assert.Equal(1, Count(defaultRecords, McapWriter.OpcodeMessageIndex));
            Assert.Equal(1, Count(defaultRecords, McapWriter.OpcodeChunkIndex));
            Assert.Equal(2, Count(defaultRecords, McapWriter.OpcodeSchema));
            Assert.Equal(2, Count(defaultRecords, McapWriter.OpcodeChannel));
            Assert.Equal(1, Count(defaultRecords, McapWriter.OpcodeStatistics));
            Assert.True(Count(defaultRecords, McapWriter.OpcodeSummaryOffset) >= 4);
            Assert.Equal(0u, ReadDataEndCrc(defaultRecords));
            Assert.NotEqual(0u, McapRecordReader.DecodeFooter(defaultRecords.Last(r => r.Opcode == McapWriter.OpcodeFooter).Content).summaryCrc);

            var directBytes = CreateWriterSample(new McapWriterOptions
            {
                UseChunking = false,
                IndexTypes = McapIndexTypes.All,
                EnableDataCrcs = true,
                UseStatistics = true
            });
            var directRecords = Parse(directBytes);
            Assert.Equal(1, Count(directRecords, McapWriter.OpcodeMessage));
            Assert.Equal(0, Count(directRecords, McapWriter.OpcodeChunk));
            Assert.Equal(0, Count(directRecords, McapWriter.OpcodeMessageIndex));
            Assert.Equal(0, Count(directRecords, McapWriter.OpcodeChunkIndex));
            Assert.NotEqual(0u, ReadDataEndCrc(directRecords));

            var directPath = TempPath("writer-direct");
            try
            {
                File.WriteAllBytes(directPath, directBytes);
                using var reader = McapIndexedReader.OpenRead(directPath);
                var msgs = reader.ReadMessages(new McapReadOptions { Topics = new List<string> { "/writer/direct" } });
                Assert.Single(msgs);
                Assert.Equal("{\"ok\":true}", Encoding.UTF8.GetString(msgs[0].Data));
            }
            finally
            {
                TryDelete(directPath);
            }

            var noIndexes = Parse(CreateWriterSample(new McapWriterOptions { ChunkSizeBytes = 96, IndexTypes = McapIndexTypes.None }));
            Assert.Equal(0, Count(noIndexes, McapWriter.OpcodeMessageIndex));
            Assert.Equal(0, Count(noIndexes, McapWriter.OpcodeChunkIndex));

            var emptySummary = Parse(CreateWriterSample(new McapWriterOptions
            {
                ChunkSizeBytes = 96,
                IndexTypes = McapIndexTypes.None,
                RepeatSchemas = false,
                RepeatChannels = false,
                UseStatistics = false,
                UseSummaryOffsets = false
            }));
            var emptyFooter = McapRecordReader.DecodeFooter(emptySummary.Last(r => r.Opcode == McapWriter.OpcodeFooter).Content);
            Assert.Equal(0UL, emptyFooter.summaryStart);
            Assert.Equal(0UL, emptyFooter.summaryOffsetStart);
            Assert.Equal(0, Count(emptySummary, McapWriter.OpcodeSummaryOffset));

            var chunkIndexed = Parse(CreateWriterSample(new McapWriterOptions
            {
                ChunkSizeBytes = 96,
                IndexTypes = McapIndexTypes.Chunk,
                RepeatSchemas = false,
                RepeatChannels = true,
                UseStatistics = false,
                UseSummaryOffsets = true
            }));
            Assert.Equal(2, Count(chunkIndexed, McapWriter.OpcodeSchema));
            Assert.Equal(2, Count(chunkIndexed, McapWriter.OpcodeChannel));
            Assert.Equal(0, Count(chunkIndexed, McapWriter.OpcodeStatistics));
            Assert.Equal(1, Count(chunkIndexed, McapWriter.OpcodeChunkIndex));

            var crcOff = Parse(CreateWriterSample(
                new McapWriterOptions { ChunkSizeBytes = 96, EnableCrcs = false, EnableDataCrcs = true },
                rec => rec.AddAttachment("att.bin", "application/octet-stream", new byte[] { 1, 2, 3 }, 20)));
            var chunk = McapRecordReader.DecodeChunk(crcOff.First(r => r.Opcode == McapWriter.OpcodeChunk).Content);
            var crcOffFooter = McapRecordReader.DecodeFooter(crcOff.Last(r => r.Opcode == McapWriter.OpcodeFooter).Content);
            Assert.Equal(0u, chunk.crc);
            Assert.Equal(0u, crcOffFooter.summaryCrc);
            Assert.Equal(0u, ReadAttachmentCrc(crcOff.First(r => r.Opcode == McapWriter.OpcodeAttachment).Content));
            Assert.NotEqual(0u, ReadDataEndCrc(crcOff));
        }

        /// <summary>Streaming and indexed readers honor ordering, exclusive end-time, fallback, metadata/attachments, and CRC validation.</summary>
        [Fact]
        public void StreamingAndIndexedReadersHonorQuerySemanticsFallbackAndCrcOptions()
        {
            var defaults = new McapReadOptions();
            Assert.Equal(McapReadOrder.LogTimeAscending, defaults.Order);
            Assert.False(defaults.UseOfficialEndTimeSemantics);
            Assert.True(defaults.AllowLinearFallback);
            Assert.True(defaults.ValidateCrcs);

            var direct = CreateTimedSample(new McapWriterOptions { UseChunking = false, EnableDataCrcs = true });
            using (var reader = new McapStreamingReader(new NonSeekableReadStream(new MemoryStream(direct)), leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests))
            {
                var res = reader.Read(new McapReadOptions { Order = McapReadOrder.FileOrder });
                Assert.Equal("thirty,ten,twenty", Payloads(res.Messages));
                Assert.Single(res.Summary.Channels);
                Assert.Single(res.Summary.Schemas);
            }

            var chunked = CreateTimedSample(new McapWriterOptions { ChunkSizeBytes = 96 });
            using (var reader = new McapStreamingReader(new NonSeekableReadStream(new MemoryStream(chunked)), leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests))
            {
                var res = reader.Read();
                Assert.Equal("ten,twenty,thirty", Payloads(res.Messages));
            }

            using (var asc = new McapStreamingReader(new MemoryStream(direct), false, McapSequentialReadLimits.UnlimitedForTests))
                Assert.Equal("ten,twenty,thirty", Payloads(asc.Read(new McapReadOptions { Order = McapReadOrder.LogTimeAscending }).Messages));
            using (var desc = new McapStreamingReader(new MemoryStream(direct), false, McapSequentialReadLimits.UnlimitedForTests))
                Assert.Equal("thirty,twenty,ten", Payloads(desc.Read(new McapReadOptions { Order = McapReadOrder.LogTimeDescending }).Messages));
            using (var incl = new McapStreamingReader(new MemoryStream(direct), false, McapSequentialReadLimits.UnlimitedForTests))
                Assert.Equal("ten,twenty", Payloads(incl.Read(new McapReadOptions { StartTimeNs = 10, EndTimeNs = 20 }).Messages));
            using (var excl = new McapStreamingReader(new MemoryStream(direct), false, McapSequentialReadLimits.UnlimitedForTests))
                Assert.Equal("ten", Payloads(excl.Read(new McapReadOptions { StartTimeNs = 10, EndTimeNs = 20, UseOfficialEndTimeSemantics = true }).Messages));
            using (var orFilter = new McapStreamingReader(new MemoryStream(direct), false, McapSequentialReadLimits.UnlimitedForTests))
                Assert.Equal(3, orFilter.Read(new McapReadOptions { Topics = new List<string> { "/stream/topic" }, ChannelIds = new List<ushort> { 999 } }).Messages.Count);

            var directPath = TempPath("stream-direct");
            var chunkedPath = TempPath("stream-chunked");
            var summarylessPath = TempPath("stream-summaryless");
            try
            {
                File.WriteAllBytes(directPath, direct);
                using (var indexed = McapIndexedReader.OpenRead(directPath, McapSequentialReadLimits.UnlimitedForTests))
                {
                    Assert.Equal(3, indexed.ReadMessages().Count);
                    Assert.Throws<InvalidOperationException>(() => indexed.ReadMessages(new McapReadOptions { AllowLinearFallback = false }));
                }

                var counting = new CountingSeekStream(new MemoryStream(direct));
                using (var indexed = new McapIndexedReader(counting, leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests))
                {
                    counting.ResetSeekToStartCount();
                    Assert.Equal(3, indexed.ReadMessages().Count);
                    Assert.Single(indexed.ReadLatestBefore(new McapReadOptions { EndTimeNs = 30 }));
                    Assert.Equal(1, counting.SeekToStartCount);
                    Assert.True(counting.SeekFromBeginCount >= 2);
                }
                Assert.False(counting.CanRead);

                File.WriteAllBytes(chunkedPath, chunked);
                using (var indexed = McapIndexedReader.OpenRead(chunkedPath, McapSequentialReadLimits.UnlimitedForTests))
                {
                    Assert.Equal("thirty,twenty,ten", Payloads(indexed.ReadMessages(new McapReadOptions { Order = McapReadOrder.LogTimeDescending })));
                    Assert.Equal("ten", Payloads(indexed.ReadMessages(new McapReadOptions { EndTimeNs = 20, UseOfficialEndTimeSemantics = true })));
                }

                var summarylessBytes = CreateTimedSample(new McapWriterOptions
                {
                    UseChunking = false,
                    IndexTypes = McapIndexTypes.None,
                    RepeatSchemas = false,
                    RepeatChannels = false,
                    UseStatistics = false,
                    UseSummaryOffsets = false,
                    EnableDataCrcs = true
                }, rec =>
                {
                    rec.WriteMetadata("stream.metadata", "{\"ok\":true}");
                    rec.AddAttachment("stream.bin", "application/octet-stream", new byte[] { 1, 2, 3 }, 40);
                });
                using (var streaming = new McapStreamingReader(new NonSeekableReadStream(new MemoryStream(summarylessBytes)), false, McapSequentialReadLimits.UnlimitedForTests))
                {
                    var res = streaming.Read();
                    Assert.Single(res.Metadata);
                    Assert.Single(res.Attachments);
                }

                File.WriteAllBytes(summarylessPath, summarylessBytes);
                using (var indexed = McapIndexedReader.OpenRead(summarylessPath, McapSequentialReadLimits.UnlimitedForTests))
                {
                    Assert.Single(indexed.MetadataIndexes);
                    Assert.Single(indexed.AttachmentIndexes);
                    Assert.Equal("stream.metadata", indexed.ReadMetadata(indexed.MetadataIndexes[0]).Name);
                    Assert.Equal("stream.bin", indexed.ReadAttachment(indexed.AttachmentIndexes[0]).Name);
                }

                var corrupted = (byte[])direct.Clone();
                CorruptDataEndCrc(corrupted);
                using (var strict = new McapStreamingReader(new MemoryStream(corrupted), false, McapSequentialReadLimits.UnlimitedForTests))
                    Assert.Throws<InvalidDataException>(() => strict.Read(new McapReadOptions { ValidateCrcs = true }));
                using (var relaxed = new McapStreamingReader(new MemoryStream(corrupted), false, McapSequentialReadLimits.UnlimitedForTests))
                    Assert.Equal(3, relaxed.Read(new McapReadOptions { ValidateCrcs = false }).Messages.Count);
            }
            finally
            {
                TryDelete(directPath);
                TryDelete(chunkedPath);
                TryDelete(summarylessPath);
            }
        }

        /// <summary>Amendment writer preserves messages, updates DataEnd CRC/statistics, handles failed terminal close, no-op close, and rejects summaryless files.</summary>
        [Fact]
        public void AmendmentWriterPreservesMessagesUpdatesCrcAndEnforcesTerminalFailureState()
        {
            var indexedPath = CreateIndexedAmendmentFixture(enableDataCrcs: false);
            var crcPath = CreateIndexedAmendmentFixture(enableDataCrcs: true);
            var failedPath = CreateIndexedAmendmentFixture(enableDataCrcs: false);
            var statlessPath = CreateStatlessSummaryFixture();
            var noopPath = CreateIndexedAmendmentFixture(enableDataCrcs: false);
            var summarylessPath = CreateSummarylessFixture();
            try
            {
                var before = ReadMessagePayloads(indexedPath);
                using (var writer = new McapAmendmentWriter(indexedPath))
                {
                    writer.AddMetadata("amend.new", new Dictionary<string, string> { ["value"] = "{\"added\":true}" });
                    writer.AddAttachment("amend-new.txt", "text/plain", Encoding.UTF8.GetBytes("new attachment"), 14920, 14921);
                    writer.Close();
                }

                using (var reader = McapIndexedReader.OpenRead(indexedPath, McapSequentialReadLimits.UnlimitedForTests))
                {
                    Assert.Equal(before, ReadMessagePayloads(indexedPath));
                    Assert.Equal(new[] { "amend.existing", "amend.new" }, reader.MetadataIndexes.Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal));
                    Assert.Equal(new[] { "amend-existing.txt", "amend-new.txt" }, reader.AttachmentIndexes.Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal));
                    Assert.Equal("{\"added\":true}", reader.ReadMetadata(reader.MetadataIndexes.Single(i => i.Name == "amend.new")).Metadata["value"]);
                    Assert.Equal("new attachment", Encoding.UTF8.GetString(reader.ReadAttachment(reader.AttachmentIndexes.Single(i => i.Name == "amend-new.txt")).Data));
                    Assert.Equal(2UL, reader.Summary.Statistics.MetadataCount);
                    Assert.Equal(2UL, reader.Summary.Statistics.AttachmentCount);
                    Assert.Single(FindBackups(indexedPath));
                }

                var originalCrc = ReadDataSectionCrc(crcPath);
                Assert.NotEqual(0u, originalCrc);
                using (var writer = new McapAmendmentWriter(crcPath))
                {
                    writer.AddMetadata("amend.crc", new Dictionary<string, string> { ["value"] = "crc" });
                    writer.Close();
                }
                var amendedCrc = ReadDataSectionCrc(crcPath);
                Assert.True(amendedCrc != 0u && amendedCrc != originalCrc);
                Assert.Equal(originalCrc, ReadDataSectionCrc(Assert.Single(FindBackups(crcPath))));

                var failingOps = new FailingReplaceOperations();
                var failingWriter = new McapAmendmentWriter(failedPath, enableCrcs: true, failingOps);
                failingWriter.AddMetadata("amend.fail", new Dictionary<string, string> { ["value"] = "fail" });
                Assert.Throws<IOException>(failingWriter.Close);
                var terminalError = Assert.Throws<InvalidOperationException>(failingWriter.Close);
                Assert.Contains("failed terminal state", terminalError.Message, StringComparison.Ordinal);
                Assert.Equal(1, failingOps.ReplaceCalls);
                failingWriter.Dispose();
                Assert.Equal(1, failingOps.ReplaceCalls);

                using (var writer = new McapAmendmentWriter(statlessPath))
                {
                    writer.AddMetadata("amend.statless", new Dictionary<string, string> { ["value"] = "statless" });
                    writer.AddAttachment("statless.txt", "text/plain", Encoding.UTF8.GetBytes("statless"), 14930, 14931);
                    writer.Close();
                }
                using (var reader = McapIndexedReader.OpenRead(statlessPath, McapSequentialReadLimits.UnlimitedForTests))
                {
                    Assert.Equal((ushort)1, reader.Summary.Statistics.SchemaCount);
                    Assert.Equal(1U, reader.Summary.Statistics.ChannelCount);
                    Assert.Equal(1UL, reader.Summary.Statistics.MessageCount);
                    Assert.Equal(1UL, reader.Summary.Statistics.MetadataCount);
                    Assert.Equal(1UL, reader.Summary.Statistics.AttachmentCount);
                    Assert.Equal("amend.statless", Assert.Single(reader.MetadataIndexes).Name);
                    Assert.Equal("statless.txt", Assert.Single(reader.AttachmentIndexes).Name);
                }

                var beforeLen = new FileInfo(noopPath).Length;
                using (var writer = new McapAmendmentWriter(noopPath))
                    writer.Close();
                Assert.Equal(beforeLen, new FileInfo(noopPath).Length);
                Assert.Empty(FindBackups(noopPath));

                Assert.Throws<InvalidDataException>(() => new McapAmendmentWriter(summarylessPath));
            }
            finally
            {
                foreach (var p in new[] { indexedPath, crcPath, failedPath, statlessPath, noopPath, summarylessPath })
                    TryDelete(p);
            }
        }

        /// <summary>McapRecordReader rejects truncated/oversized records and trailing chunk bytes while decoding valid metadata and zero-length records.</summary>
        [Fact]
        public void RecordReaderValidatesLengthBoundsMetadataAndChunkPayloadLength()
        {
            var truncated = BuildRecordOnly(McapWriter.OpcodeHeader, 10);
            Assert.Contains("remaining buffer", Assert.Throws<InvalidDataException>(() => McapRecordReader.Parse(truncated)).Message, StringComparison.OrdinalIgnoreCase);

            var oversized = BuildRecordOnly(McapWriter.OpcodeHeader, (ulong)int.MaxValue + 1UL);
            Assert.Contains("test parser limit", Assert.Throws<InvalidDataException>(() => McapRecordReader.Parse(oversized)).Message, StringComparison.OrdinalIgnoreCase);

            var zero = McapRecordReader.Parse(BuildRecordOnly(McapWriter.OpcodeHeader, 0));
            Assert.Single(zero.records);
            Assert.Empty(zero.records[0].Content);

            var decodedChannel = McapRecordReader.DecodeChannelWithMetadata(BuildChannelContent(("coordinate_mode", "unity")));
            Assert.Equal((ushort)7, decodedChannel.id);
            Assert.Equal((ushort)3, decodedChannel.schemaId);
            Assert.Equal("/scene", decodedChannel.topic);
            Assert.Equal("json", decodedChannel.encoding);
            Assert.Equal("unity", decodedChannel.metadata["coordinate_mode"]);

            var chunk = McapRecordReader.DecodeChunk(BuildChunkContent(new byte[] { 1, 2, 3, 4 }));
            Assert.Equal(4UL, chunk.compressedSize);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, chunk.records);

            Assert.Contains("trailing", Assert.Throws<InvalidDataException>(() => McapRecordReader.DecodeChunk(BuildChunkContent(new byte[] { 1, 2 }, trailingBytes: 1))).Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("test parser limit", Assert.Throws<InvalidDataException>(() => McapRecordReader.DecodeChunk(BuildChunkContent(new byte[] { 1, 2 }, sizeOverride: (ulong)int.MaxValue + 1UL))).Message, StringComparison.OrdinalIgnoreCase);
        }

        private static byte[] CreateWriterSample(McapWriterOptions options, Action<McapRecorder> extra = null)
        {
            using var ms = new MemoryStream();
            using (var rec = new McapRecorder(ms, null, options, leaveOpen: true))
            {
                rec.AddChannel(1, "/writer/direct", "json", "Writer.Sample", "jsonschema", "{\"type\":\"object\"}");
                rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"ok\":true}"));
                extra?.Invoke(rec);
            }
            return ms.ToArray();
        }

        private static byte[] CreateTimedSample(McapWriterOptions options, Action<McapRecorder> extra = null)
        {
            using var ms = new MemoryStream();
            using (var rec = new McapRecorder(ms, null, options, leaveOpen: true))
            {
                rec.AddChannel(1, "/stream/topic", "json", "Stream.Sample", "jsonschema", "{\"type\":\"string\"}");
                rec.WriteMessage(1, 30, Encoding.UTF8.GetBytes("thirty"));
                rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("ten"));
                rec.WriteMessage(1, 20, Encoding.UTF8.GetBytes("twenty"));
                extra?.Invoke(rec);
            }
            return ms.ToArray();
        }

        private static string CreateIndexedAmendmentFixture(bool enableDataCrcs)
        {
            var path = TempPath(enableDataCrcs ? "amend-crc" : "amend");
            using var fs = File.Create(path);
            using var rec = new McapRecorder(fs, null, new McapWriterOptions { ChunkSizeBytes = 128, EnableDataCrcs = enableDataCrcs }, leaveOpen: true);
            rec.AddChannel(1, "/amend/a", "json", "Amend.A", "jsonschema", "{\"type\":\"object\"}");
            rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"v\":\"a10\"}"));
            rec.WriteMetadata("amend.existing", "{\"existing\":true}");
            rec.AddAttachment("amend-existing.txt", "text/plain", Encoding.UTF8.GetBytes("existing"), 14910, 14911);
            rec.Close();
            return path;
        }

        private static string CreateStatlessSummaryFixture()
        {
            var path = TempPath("amend-statless");
            using var fs = File.Create(path);
            using var writer = new McapWriter(fs, leaveOpen: true);
            writer.WriteMagic();
            writer.WriteHeader("amend", "tests");
            writer.WriteSchema(1, "Amend.Statless", "jsonschema", Encoding.UTF8.GetBytes("{}"));
            writer.WriteChannel(1, 1, "/amend/statless", "json", new Dictionary<string, string>());
            writer.WriteMessage(1, 0, 14930, 14930, Encoding.UTF8.GetBytes("{\"v\":\"statless\"}"));
            writer.WriteDataEnd();
            var summary = new McapFileSummary();
            summary.Schemas.Add(new McapSchema { Id = 1, Name = "Amend.Statless", Encoding = "jsonschema", Data = Encoding.UTF8.GetBytes("{}") });
            summary.Channels.Add(new McapChannel { Id = 1, SchemaId = 1, Topic = "/amend/statless", MessageEncoding = "json", Metadata = new Dictionary<string, string>() });
            McapSummarySerializer.WriteSummaryAndFooter(writer, summary, writeSummaryOffsets: true, enableSummaryCrc: true);
            writer.WriteMagic();
            writer.Flush();
            return path;
        }

        private static string CreateSummarylessFixture()
        {
            var path = TempPath("amend-summaryless");
            using var fs = File.Create(path);
            using var rec = new McapRecorder(fs, null, new McapWriterOptions { UseChunking = false, RepeatSchemas = false, RepeatChannels = false, UseStatistics = false, UseSummaryOffsets = false, IndexTypes = McapIndexTypes.None }, leaveOpen: true);
            rec.AddChannel(1, "/amend/summaryless", "json", "Amend.Summaryless", "jsonschema", "{}");
            rec.WriteMessage(1, 1, Encoding.UTF8.GetBytes("{}"));
            rec.Close();
            return path;
        }

        private static McapRecordReader.McapRecord[] Parse(byte[] data)
        {
            var parsed = McapRecordReader.Parse(data);
            Assert.True(parsed.hasLeadingMagic && parsed.hasTrailingMagic);
            return parsed.records.ToArray();
        }

        private static int Count(McapRecordReader.McapRecord[] records, byte opcode)
            => records.Count(r => r.Opcode == opcode);

        private static uint ReadDataEndCrc(McapRecordReader.McapRecord[] records)
        {
            var off = 0;
            return McapBinaryReader.ReadU32LE(records.First(r => r.Opcode == McapWriter.OpcodeDataEnd).Content, ref off);
        }

        private static uint ReadAttachmentCrc(byte[] content)
        {
            var off = content.Length - 4;
            return McapBinaryReader.ReadU32LE(content, ref off);
        }

        private static uint ReadDataSectionCrc(string path)
        {
            using var stream = File.OpenRead(path);
            return new McapReader(stream).ReadTrailerInfo().DataSectionCrc;
        }

        private static IReadOnlyList<string> ReadMessagePayloads(string path)
        {
            using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
            return reader.ReadMessages(new McapReadOptions { Order = McapReadOrder.FileOrder, MaxMessages = 0 })
                .Select(m => Encoding.UTF8.GetString(m.Data)).ToList();
        }

        private static void CorruptDataEndCrc(byte[] bytes)
        {
            var offset = McapWriter.MagicLength;
            while (offset + McapWriter.RecordHeaderLength <= bytes.Length && !McapBinaryReader.MatchesMagic(bytes, offset))
            {
                var opcode = bytes[offset++];
                var len = McapBinaryReader.ReadU64LE(bytes, ref offset);
                if (opcode == McapWriter.OpcodeDataEnd) { bytes[offset] ^= 0x5A; return; }
                offset += checked((int)len);
            }
            throw new InvalidDataException("DataEnd record not found.");
        }

        private static string Payloads(IReadOnlyList<McapMessage> messages)
            => string.Join(",", messages.Select(m => Encoding.UTF8.GetString(m.Data ?? Array.Empty<byte>())));

        private static byte[] BuildRecordOnly(byte opcode, ulong length)
        {
            var data = new byte[9];
            data[0] = opcode;
            for (var i = 0; i < 8; i++) data[1 + i] = (byte)(length >> (8 * i));
            return data;
        }

        private static byte[] BuildChannelContent((string key, string value) metadata)
        {
            using var stream = new MemoryStream();
            WriteU16(stream, 7); WriteU16(stream, 3); WriteStr(stream, "/scene"); WriteStr(stream, "json");
            using var map = new MemoryStream();
            WriteStr(map, metadata.key); WriteStr(map, metadata.value);
            var mapBytes = map.ToArray();
            WriteU32(stream, (uint)mapBytes.Length);
            stream.Write(mapBytes, 0, mapBytes.Length);
            return stream.ToArray();
        }

        private static byte[] BuildChunkContent(byte[] compressed, ulong? sizeOverride = null, int trailingBytes = 0)
        {
            using var stream = new MemoryStream();
            WriteU64(stream, 10); WriteU64(stream, 20); WriteU64(stream, 30); WriteU32(stream, 0); WriteStr(stream, string.Empty);
            WriteU64(stream, sizeOverride ?? (ulong)compressed.Length);
            stream.Write(compressed, 0, compressed.Length);
            for (var i = 0; i < trailingBytes; i++) stream.WriteByte(0xFF);
            return stream.ToArray();
        }

        private static void WriteU16(Stream s, ushort v) { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); }
        private static void WriteU32(Stream s, uint v) { for (var i = 0; i < 4; i++) s.WriteByte((byte)(v >> (8 * i))); }
        private static void WriteU64(Stream s, ulong v) { for (var i = 0; i < 8; i++) s.WriteByte((byte)(v >> (8 * i))); }
        private static void WriteStr(Stream s, string v) { var b = Encoding.UTF8.GetBytes(v ?? string.Empty); WriteU32(s, (uint)b.Length); s.Write(b, 0, b.Length); }
        private static string TempPath(string tag) => Path.Combine(Path.GetTempPath(), $"u2f-{tag}-{Guid.NewGuid():N}.mcap");
        private static List<string> FindBackups(string path) => Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + "*.bak").ToList();
        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); if (File.Exists(path + ".bak")) File.Delete(path + ".bak"); foreach (var b in FindBackups(path)) File.Delete(b); } catch { }
        }

        private sealed class FailingReplaceOperations : IMcapAmendmentFileOperations
        {
            public int ReplaceCalls;
            public void Replace(string sourcePath, string destinationPath, string backupPath) { ReplaceCalls++; throw new IOException("injected replace failure"); }
            public void Move(string sourcePath, string destinationPath) => throw new IOException("unexpected move");
            public bool Exists(string path) => File.Exists(path);
        }

        private sealed class CountingSeekStream : Stream
        {
            private readonly Stream _inner;
            public CountingSeekStream(Stream inner) => _inner = inner;
            public int SeekToStartCount { get; private set; }
            public int SeekFromBeginCount { get; private set; }
            public void ResetSeekToStartCount() { SeekToStartCount = 0; SeekFromBeginCount = 0; }
            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => _inner.Position = value; }
            public override void Flush() => _inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) { if (origin == SeekOrigin.Begin) SeekFromBeginCount++; if (offset == 0 && origin == SeekOrigin.Begin) SeekToStartCount++; return _inner.Seek(offset, origin); }
            public override void SetLength(long value) => _inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
            protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
        }

        private sealed class NonSeekableReadStream : Stream
        {
            private readonly Stream _inner;
            public NonSeekableReadStream(Stream inner) => _inner = inner;
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() => _inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
