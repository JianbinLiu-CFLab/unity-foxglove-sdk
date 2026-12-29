// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Behavioral tests for McapIndexedReader, sequential fallback limits, backfill early-stop,
//          remote file stream/cap/range contracts, lazy decoded single-pass, and segment bounds.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Covers indexed reader API/queries/ownership/corruption isolation, sequential limits, remote responses, and DataLoader bounds.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapIndexedReaderAndHardeningTests
    {
        private const string Token = "remote-token";
        private const string SourceId = "remote-source";

        /// <summary>McapIndexedReader exposes summary, metadata/attachment roundtrip, query filters, reusable list clearing, ownership, and corrupt-chunk isolation.</summary>
        [Fact]
        public void IndexedReaderSummaryQueriesOwnershipAndCorruptChunkIsolationHold()
        {
            using (var summaryMs = CreateSummaryFixture())
            using (var indexed = new McapIndexedReader(summaryMs, leaveOpen: true))
            {
                Assert.NotNull(indexed.Summary);
                Assert.Equal(2, indexed.Channels.Count);
                Assert.Contains(indexed.Channels, c => c.Topic == "/idx/a");
                Assert.Contains(indexed.Channels, c => c.Topic == "/idx/b");
                var att = indexed.ReadAttachment(Assert.Single(indexed.AttachmentIndexes));
                Assert.Equal("idx.txt", att.Name);
                Assert.Equal("idx", Encoding.UTF8.GetString(att.Data));
                Assert.True(att.CrcValid);
                var meta = indexed.ReadMetadata(Assert.Single(indexed.MetadataIndexes));
                Assert.Equal("idx.metadata", meta.Name);
                Assert.Contains("\"ok\":true", meta.Metadata["value"], StringComparison.Ordinal);
            }

            using (var queryMs = CreateQueryFixture())
            using (var indexed = new McapIndexedReader(queryMs, leaveOpen: true))
            {
                Assert.Equal(new ulong[] { 10, 20, 30, 40, 50, 60 }, indexed.ReadMessages().Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 10, 30, 50 }, indexed.ReadMessages(new McapReadOptions { Topics = new List<string> { "/idx/a" } }).Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 20, 40, 60 }, indexed.ReadMessages(new McapReadOptions { ChannelIds = new List<ushort> { 2 } }).Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 10, 20, 30, 40, 50, 60 }, indexed.ReadMessages(new McapReadOptions { Topics = new List<string> { "/idx/a" }, ChannelIds = new List<ushort> { 2 } }).Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 20, 30, 40, 50 }, indexed.ReadMessages(new McapReadOptions { StartTimeNs = 20, EndTimeNs = 50 }).Select(m => m.LogTime));
                Assert.Empty(indexed.ReadMessages(new McapReadOptions { StartTimeNs = 50, EndTimeNs = 20 }));
                Assert.Empty(indexed.ReadMessages(new McapReadOptions { Topics = new List<string> { "/idx/missing" } }));
                Assert.Equal(new ulong[] { 50, 60 }, indexed.ReadMessages(new McapReadOptions { MaxMessages = 2 }).Select(m => m.LogTime));

                var reusable = new List<McapMessage> { new McapMessage { LogTime = 999 } };
                var returned = indexed.ReadMessages(new McapReadOptions { Topics = new List<string> { "/idx/a" } }, reusable);
                Assert.Same(reusable, returned);
                Assert.Equal(new ulong[] { 10, 30, 50 }, reusable.Select(m => m.LogTime));
            }

            Assert.Throws<ArgumentNullException>(() => new McapIndexedReader(null));
            Assert.Throws<NotSupportedException>(() => new McapIndexedReader(new NonSeekableStream(CreateSummaryFixture())));
            Assert.Equal("stream", Assert.Throws<ArgumentNullException>(() => new McapDataLoader((Stream)null)).ParamName);

            var callerOwned = CreateSummaryFixture();
            using (new McapIndexedReader(callerOwned, leaveOpen: true)) { }
            Assert.True(callerOwned.CanRead && callerOwned.CanSeek);
            callerOwned.Dispose();

            var owned = CreateSummaryFixture();
            new McapIndexedReader(owned, leaveOpen: false).Dispose();
            Assert.False(owned.CanRead);

            var invalidPath = TempPath("invalid");
            File.WriteAllBytes(invalidPath, Encoding.UTF8.GetBytes("not an mcap"));
            try
            {
                Assert.ThrowsAny<Exception>(() => { using var _ = McapIndexedReader.OpenRead(invalidPath); });
                File.Delete(invalidPath);
                Assert.False(File.Exists(invalidPath));
            }
            finally { TryDelete(invalidPath); }

            var corruptBytes = CreateTwoChunkFixtureBytes(out var firstEnd, out var secondStart);
            using (var firstOnly = new McapIndexedReader(new MemoryStream(corruptBytes), leaveOpen: false))
                Assert.Equal(new ulong[] { 10 }, firstOnly.ReadMessages(new McapReadOptions { StartTimeNs = 0, EndTimeNs = firstEnd }).Select(m => m.LogTime));
            using (var withCorrupt = new McapIndexedReader(new MemoryStream(corruptBytes), leaveOpen: false))
                Assert.Throws<InvalidDataException>(() => withCorrupt.ReadMessages(new McapReadOptions { StartTimeNs = secondStart, EndTimeNs = ulong.MaxValue }));
        }

        /// <summary>Sequential fallback limits, unindexed warnings, latest-at backfill, sparse early-stop, chunk CRC hard-fail, and segment bounds hold.</summary>
        [Fact]
        public void SequentialLimitsBackfillEarlyStopCrcHardFailAndSegmentBoundsHold()
        {
            var defaults = McapSequentialReadLimits.Default;
            Assert.Equal(100000, defaults.MaxMessages);
            Assert.Equal(256L * 1024L * 1024L, defaults.MaxPayloadBytes);
            Assert.Throws<ArgumentOutOfRangeException>(() => { var invalid = McapSequentialReadLimits.Default; invalid.MaxMessages = -1; invalid.Validate(); });

            using (var direct = CreateDirectFixture())
            using (var reader = new McapIndexedReader(direct, leaveOpen: true))
                Assert.True(reader.Summary.SequentialMessages == null || reader.Summary.SequentialMessages.Count == 0);
            using (var direct = CreateDirectFixture())
            using (var reader = new McapIndexedReader(direct, leaveOpen: true, new McapSequentialReadLimits { MaxMessages = 2, MaxPayloadBytes = 0 }))
                Assert.Contains("MaxMessages", Assert.Throws<InvalidOperationException>(() => reader.ReadMessages()).Message, StringComparison.OrdinalIgnoreCase);
            using (var direct = CreateDirectFixture())
            using (var reader = new McapIndexedReader(direct, leaveOpen: true, new McapSequentialReadLimits { MaxMessages = 0, MaxPayloadBytes = 8 }))
                Assert.Contains("MaxPayloadBytes", Assert.Throws<InvalidOperationException>(() => reader.ReadMessages()).Message, StringComparison.OrdinalIgnoreCase);

            using (var direct = CreateDirectFixture())
            using (var loader = new McapDataLoader(direct, leaveOpen: true))
            {
                Assert.Contains(loader.Initialize().Problems, p => p.Code == "UnindexedSequentialFallback");
                var directBackfill = loader.GetBackfill(new McapDataLoaderBackfillQuery { TimeNs = 45, Topics = new List<string> { "/seq/a", "/seq/b" } });
                Assert.Equal(new ulong[] { 40, 15 }, directBackfill.Select(m => m.LogTime));
            }

            using (var indexed = CreateIndexedBackfillFixture())
            using (var loader = new McapDataLoader(indexed, leaveOpen: true))
                Assert.Equal(new ulong[] { 40, 15 }, loader.GetBackfill(new McapDataLoaderBackfillQuery { TimeNs = 45, ChannelIds = new List<ushort> { 1, 2 } }).Select(m => m.LogTime));

            using (var sparse = new MemoryStream(BuildSparseIndexedBackfillFixtureWithOlderChunk()))
            using (var loader = new McapDataLoader(sparse, leaveOpen: true))
            {
                var backfill = loader.GetBackfill(new McapDataLoaderBackfillQuery { TimeNs = 100 });
                Assert.Equal(new ushort[] { 1, 2, 3 }, backfill.Select(m => m.ChannelId));
                Assert.Equal(new ulong[] { 90, 91, 92 }, backfill.Select(m => m.LogTime));
            }

            using (var badIndexed = new MemoryStream(BuildChunkMcap(summaryStart: true, badCrc: true, includeSchemaChannel: false)))
            using (var reader = new McapIndexedReader(badIndexed, leaveOpen: true))
                Assert.Contains("CRC", Assert.Throws<InvalidDataException>(() => reader.ReadMessages()).Message, StringComparison.OrdinalIgnoreCase);
            using (var badSeq = new MemoryStream(BuildChunkMcap(summaryStart: false, badCrc: true, includeSchemaChannel: false)))
                Assert.Contains("CRC", Assert.Throws<InvalidDataException>(() => new McapIndexedReader(badSeq, leaveOpen: true)).Message, StringComparison.OrdinalIgnoreCase);

            using (var chunked = new MemoryStream(BuildChunkMcap(summaryStart: false, badCrc: false, includeSchemaChannel: true)))
            using (var reader = new McapIndexedReader(chunked, leaveOpen: true))
            {
                Assert.Single(reader.Schemas);
                Assert.Single(reader.Channels);
                Assert.Single(reader.ReadMessages());
            }

            var schemaContent = BuildSchemaContent(1, "Seq.Bounded", "jsonschema", Encoding.UTF8.GetBytes("{}"));
            Assert.Contains("segment", Assert.Throws<InvalidDataException>(() => McapRecordDecoder.DecodeSchema(WrapWithPadding(schemaContent), 1, schemaContent.Length - 1)).Message, StringComparison.OrdinalIgnoreCase);
            var channelContent = BuildChannelContent(1, 1, "/seq/bounded", "json");
            Assert.Contains("segment", Assert.Throws<InvalidDataException>(() => McapRecordDecoder.DecodeChannel(WrapWithPadding(channelContent), 1, channelContent.Length - 1)).Message, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Remote data source caps, stream disposal, wrong source IDs, range channel ID preservation, and lazy decoded single-pass hold.</summary>
        [Fact]
        public void RemoteDataSourceCapsStreamLifetimeRangeIdsAndLazyDecodedSinglePassHold()
        {
            var path = TempPath("remote");
            try
            {
                using (var fs = File.Create(path))
                using (var src = CreateDirectFixture())
                    src.CopyTo(fs);

                var small = new RemoteMcapDataSourcePrototype(path, SourceId, "small", Token);
                var smallSourceId = small.GetManifest(new RemoteMcapRequest { BearerToken = "Bearer " + Token }).Manifest.Sources.Single().Id;
                var req = new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = smallSourceId };
                var ok = small.GetData(req);
                Assert.Equal(RemoteMcapResponseStatus.Ok, ok.Status);
                Assert.Equal(new FileInfo(path).Length, ok.Data.Length);

                var capped = new RemoteMcapDataSourcePrototype(path, SourceId, "capped", Token, maxInMemoryDataBytes: 32);
                var cappedSourceId = capped.GetManifest(new RemoteMcapRequest { BearerToken = "Bearer " + Token }).Manifest.Sources.Single().Id;
                var cappedReq = new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = cappedSourceId };
                var cappedData = capped.GetData(cappedReq);
                Assert.Equal(RemoteMcapResponseStatus.Unsupported, cappedData.Status);
                Assert.Contains(cappedData.Problems, p => p.Code == "DataTooLargeForInMemoryResponse");
                Assert.True(cappedData.Data == null || cappedData.Data.Length == 0);

                using (var cappedStream = capped.GetDataStream(cappedReq))
                {
                    Assert.Equal(RemoteMcapResponseStatus.Unsupported, cappedStream.Status);
                    Assert.Contains(cappedStream.Problems, p => p.Code == "DataTooLargeForInMemoryResponse");
                }

                using (var directStream = capped.GetDirectFileStream(cappedReq))
                {
                    Assert.Equal(RemoteMcapResponseStatus.Ok, directStream.Status);
                    Assert.True(directStream.DataStream != null && directStream.DataStream.CanRead);
                    Assert.Equal(new FileInfo(path).Length, directStream.Length);
                }

                using (var wrongSource = small.GetDirectFileStream(new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = "other" }))
                {
                    Assert.Equal(RemoteMcapResponseStatus.NotFound, wrongSource.Status);
                    Assert.Null(wrongSource.DataStream);
                }

                var owned = small.GetDataStream(req);
                var underlying = owned.DataStream;
                owned.Dispose();
                Assert.True(underlying == null || !underlying.CanRead);

                using (var slice = RemoteMcapRangeWriter.CreateSlice(path, new RemoteMcapRequest { SourceId = smallSourceId, StartTimeNs = 0, EndTimeNs = 100 }, maxInMemoryDataBytes: -1))
                using (var reader = new McapIndexedReader(slice, leaveOpen: true))
                {
                    Assert.Equal(new ushort[] { 1, 2 }, reader.Summary.Channels.Select(c => c.Id).OrderBy(id => id));
                    Assert.Equal(new ushort[] { 1, 2 }, reader.ReadMessages().Select(m => m.ChannelId).Distinct().OrderBy(id => id));
                }

                using (var loader = new McapDataLoader(path, McapSequentialReadLimits.UnlimitedForTests))
                {
                    var lazy = loader.CreateLazyDecodedIterator(new McapDataLoaderQuery { MaxMessages = 0 });
                    var decoded = lazy.ToList();
                    Assert.Equal(4, decoded.Count);
                    Assert.All(decoded, m =>
                    {
                        Assert.Equal(McapDecodedPayloadKind.Unsupported, m.Payload.Kind);
                        Assert.Contains(m.Problems, p => p.Code == "McapDecodeUnsupported");
                    });
                    Assert.Throws<InvalidOperationException>(() => lazy.ToList());
                }

                var jsonPath = TempPath("remote-json");
                try
                {
                    using (var fs = File.Create(jsonPath))
                    using (var src = CreateJsonRangeFixture())
                        src.CopyTo(fs);

                    using (var slice = RemoteMcapRangeWriter.CreateSlice(jsonPath, new RemoteMcapRequest { SourceId = SourceId, StartTimeNs = 0, EndTimeNs = 100 }, maxInMemoryDataBytes: -1))
                    using (var reader = new McapIndexedReader(slice, leaveOpen: true))
                    {
                        var expectedIds = new ushort[] { 7, 9 };
                        Assert.Equal(expectedIds, reader.Summary.Channels.Select(c => c.Id).OrderBy(id => id));
                        Assert.Equal(expectedIds, reader.ReadMessages().Select(m => m.ChannelId).Distinct().OrderBy(id => id));
                    }

                    using (var loader = new McapDataLoader(jsonPath, McapSequentialReadLimits.UnlimitedForTests))
                    {
                        var lazy = loader.CreateLazyDecodedIterator(new McapDataLoaderQuery { MaxMessages = 0 });
                        var decoded = lazy.ToList();
                        Assert.Equal(2, decoded.Count);
                        Assert.All(decoded, m => Assert.Equal(McapDecodedPayloadKind.Json, m.Payload.Kind));
                        Assert.Throws<InvalidOperationException>(() => lazy.ToList());
                    }
                }
                finally { TryDelete(jsonPath); }
            }
            finally { TryDelete(path); }
        }

        private static MemoryStream CreateSummaryFixture()
        {
            var ms = new MemoryStream();
            using (var rec = new McapRecorder(ms))
            {
                rec.AddChannel(1, "/idx/a", "json", "Idx.A", "jsonschema", "{\"type\":\"object\"}");
                rec.AddChannel(2, "/idx/b", "json", "Idx.B", "jsonschema", "{\"type\":\"object\"}");
                rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"a\":1}"));
                rec.WriteMessage(2, 20, Encoding.UTF8.GetBytes("{\"b\":2}"));
                rec.WriteMetadata("idx.metadata", "{\"ok\":true}");
                rec.AddAttachment("idx.txt", "text/plain", Encoding.UTF8.GetBytes("idx"), 123, 0);
                rec.Close();
            }
            ms.Position = 0;
            return ms;
        }

        private static MemoryStream CreateQueryFixture()
        {
            var ms = new MemoryStream();
            using (var rec = new McapRecorder(ms))
            {
                rec.AddChannel(1, "/idx/a", "json", "Idx.A", "jsonschema", "{\"type\":\"object\"}");
                rec.AddChannel(2, "/idx/b", "json", "Idx.B", "jsonschema", "{\"type\":\"object\"}");
                rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                rec.WriteMessage(2, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
                rec.WriteMessage(1, 30, Encoding.UTF8.GetBytes("{\"a\":30}"));
                rec.WriteMessage(2, 40, Encoding.UTF8.GetBytes("{\"b\":40}"));
                rec.WriteMessage(1, 50, Encoding.UTF8.GetBytes("{\"a\":50}"));
                rec.WriteMessage(2, 60, Encoding.UTF8.GetBytes("{\"b\":60}"));
                rec.Close();
            }
            ms.Position = 0;
            return ms;
        }

        private static MemoryStream CreateJsonRangeFixture()
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "seq-json-range");
                writer.WriteSchema(3, "Seq.JsonRange", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                writer.WriteChannel(9, 3, "/seq/b", "json", new Dictionary<string, string>());
                writer.WriteChannel(7, 3, "/seq/a", "json", new Dictionary<string, string>());
                writer.WriteMessage(7, 1, 10, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                writer.WriteMessage(9, 1, 20, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }
            ms.Position = 0;
            return ms;
        }

        private static MemoryStream CreateDirectFixture()
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "seq-direct");
                writer.WriteSchema(1, "Seq.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                writer.WriteChannel(1, 1, "/seq/a", "binary", new Dictionary<string, string>());
                writer.WriteChannel(2, 1, "/seq/b", "binary", new Dictionary<string, string>());
                writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("payload-a10"));
                writer.WriteMessage(2, 1, 15, 15, Encoding.UTF8.GetBytes("payload-b15"));
                writer.WriteMessage(1, 2, 40, 40, Encoding.UTF8.GetBytes("payload-a40"));
                writer.WriteMessage(2, 2, 50, 50, Encoding.UTF8.GetBytes("payload-b50"));
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }
            ms.Position = 0;
            return ms;
        }

        private static MemoryStream CreateIndexedBackfillFixture()
        {
            var ms = new MemoryStream();
            using (var rec = new McapRecorder(ms, null, 96, "", leaveOpen: true))
            {
                rec.AddChannel(1, "/seq/a", "json", "Seq.A", "jsonschema", "{}");
                rec.AddChannel(2, "/seq/b", "json", "Seq.B", "jsonschema", "{}");
                rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                rec.WriteMessage(2, 15, Encoding.UTF8.GetBytes("{\"b\":15}"));
                rec.WriteMessage(1, 40, Encoding.UTF8.GetBytes("{\"a\":40}"));
                rec.WriteMessage(2, 50, Encoding.UTF8.GetBytes("{\"b\":50}"));
                rec.Close();
            }
            ms.Position = 0;
            return ms;
        }

        private static byte[] CreateTwoChunkFixtureBytes(out ulong firstEnd, out ulong secondStart)
        {
            using var clean = new MemoryStream();
            using (var rec = new McapRecorder(clean, chunkSizeBytes: 80))
            {
                rec.AddChannel(1, "/idx/corrupt", "json", "Idx.Corrupt", "jsonschema", "{\"type\":\"object\"}");
                rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes(new string('a', 64)));
                rec.WriteMessage(1, 100, Encoding.UTF8.GetBytes(new string('b', 64)));
                rec.Close();
            }
            clean.Position = 0;
            var summary = new McapReader(clean).ReadSummary();
            Assert.True(summary.ChunkIndexes.Count >= 2);
            firstEnd = summary.ChunkIndexes[0].MessageEndTime;
            secondStart = summary.ChunkIndexes[1].MessageStartTime;
            var bytes = clean.ToArray();
            bytes[checked((int)(summary.ChunkIndexes[1].ChunkStartOffset + 9 + 24))] ^= 0x01;
            return bytes;
        }

        private static byte[] BuildSparseIndexedBackfillFixtureWithOlderChunk()
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "sparse-indexed");
                var freshOff = (ulong)ms.Position;
                var freshRaw = BuildChunkMessages((1, 1u, 90UL, 90UL, "fresh-1"), (2, 1u, 91UL, 91UL, "fresh-2"), (3, 1u, 92UL, 92UL, "fresh-3"));
                writer.WriteChunk(90, 92, (ulong)freshRaw.Length, Crc32Helper.Compute(freshRaw), "", (ulong)freshRaw.Length, freshRaw);
                var freshLen = (ulong)ms.Position - freshOff;
                var oldOff = (ulong)ms.Position;
                var oldRaw = BuildChunkMessages((1, 2u, 10UL, 10UL, "old-1"), (2, 2u, 11UL, 11UL, "old-2"), (3, 2u, 12UL, 12UL, "old-3"));
                writer.WriteChunk(10, 12, (ulong)oldRaw.Length, Crc32Helper.Compute(oldRaw), "", (ulong)oldRaw.Length, oldRaw);
                var oldLen = (ulong)ms.Position - oldOff;
                var summaryOff = (ulong)ms.Position;
                writer.WriteSchema(1, "Seq.Sparse", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                for (ushort ch = 1; ch <= 10; ch++) writer.WriteChannel(ch, 1, "/sparse/" + ch, "json", new Dictionary<string, string>());
                var active = new Dictionary<ushort, ulong> { [1] = 0, [2] = 0, [3] = 0 };
                writer.WriteChunkIndex(90, 92, freshOff, freshLen, active, 0, "", (ulong)freshRaw.Length, (ulong)freshRaw.Length);
                writer.WriteChunkIndex(10, 12, oldOff, oldLen, active, 0, "", (ulong)oldRaw.Length, (ulong)oldRaw.Length);
                writer.WriteFooter(summaryOff, 0, 0);
                writer.WriteMagic();
                writer.Flush();
            }
            return ms.ToArray();
        }

        private static byte[] BuildChunkMcap(bool summaryStart, bool badCrc, bool includeSchemaChannel)
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "chunk-crc");
                var chunkData = new MemoryStream();
                if (includeSchemaChannel)
                {
                    WriteInnerRecord(chunkData, 0x03, BuildSchemaContent(1, "Seq.Chunk", "jsonschema", Encoding.UTF8.GetBytes("{}")));
                    WriteInnerRecord(chunkData, 0x04, BuildChannelContent(1, 1, "/seq/chunk", "json"));
                }
                WriteInnerMessage(chunkData, 1, 1, 100, 100, Encoding.UTF8.GetBytes("{}"));
                var raw = chunkData.ToArray();
                var off = (ulong)ms.Position;
                var crc = badCrc ? 0xDEADBEEFu : Crc32Helper.Compute(raw);
                writer.WriteChunk(100, 100, (ulong)raw.Length, crc, "", (ulong)raw.Length, raw);
                var len = (ulong)ms.Position - off;
                var summaryOff = summaryStart ? (ulong)ms.Position : 0UL;
                if (summaryStart) writer.WriteChunkIndex(100, 100, off, len, new Dictionary<ushort, ulong>(), 0, "", (ulong)raw.Length, (ulong)raw.Length);
                writer.WriteFooter(summaryOff, 0, 0);
                writer.WriteMagic();
                writer.Flush();
            }
            return ms.ToArray();
        }

        private static byte[] BuildChunkMessages(params (ushort Ch, uint Seq, ulong Log, ulong Pub, string Payload)[] msgs)
        {
            var data = new MemoryStream();
            foreach (var m in msgs) WriteInnerMessage(data, m.Ch, m.Seq, m.Log, m.Pub, Encoding.UTF8.GetBytes(m.Payload));
            return data.ToArray();
        }

        private static byte[] BuildSchemaContent(ushort id, string name, string enc, byte[] data)
        {
            var c = new MemoryStream();
            McapWriter.WriteU16(c, id); McapWriter.WriteString(c, name); McapWriter.WriteString(c, enc); McapWriter.WriteLengthPrefixedBytes(c, data);
            return c.ToArray();
        }

        private static byte[] BuildChannelContent(ushort ch, ushort sid, string topic, string enc)
        {
            var c = new MemoryStream();
            McapWriter.WriteU16(c, ch); McapWriter.WriteU16(c, sid); McapWriter.WriteString(c, topic); McapWriter.WriteString(c, enc); McapWriter.WriteStringMap(c, new Dictionary<string, string>());
            return c.ToArray();
        }

        private static void WriteInnerMessage(Stream s, ushort ch, uint seq, ulong log, ulong pub, byte[] data)
        {
            var c = new MemoryStream();
            McapWriter.WriteU16(c, ch); McapWriter.WriteU32(c, seq); McapWriter.WriteU64(c, log); McapWriter.WriteU64(c, pub);
            if (data != null && data.Length > 0) c.Write(data, 0, data.Length);
            WriteInnerRecord(s, 0x05, c.ToArray());
        }

        private static void WriteInnerRecord(Stream s, byte op, byte[] content) { s.WriteByte(op); McapWriter.WriteU64(s, (ulong)(content?.Length ?? 0)); if (content?.Length > 0) s.Write(content, 0, content.Length); }
        private static byte[] WrapWithPadding(byte[] content) { var b = new byte[content.Length + 2]; Buffer.BlockCopy(content, 0, b, 1, content.Length); return b; }
        private static string TempPath(string tag) => Path.Combine(Path.GetTempPath(), $"u2f-w4b3-{tag}-{Guid.NewGuid():N}.mcap");
        private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

        private sealed class NonSeekableStream : Stream
        {
            private readonly Stream _inner;
            public NonSeekableStream(Stream inner) => _inner = inner;
            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() => _inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
        }
    }
}
