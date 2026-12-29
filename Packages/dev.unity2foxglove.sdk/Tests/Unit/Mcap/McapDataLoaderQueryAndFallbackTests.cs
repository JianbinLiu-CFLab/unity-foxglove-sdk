// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Behavioral tests for McapDataLoader queries, backfill, Terun schema metadata
//          diagnostics, summaryless direct-message fallback, and malformed record boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Covers McapDataLoader API surface, query/backfill semantics, schema diagnostics, and direct fallback.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapDataLoaderQueryAndFallbackTests
    {
        private const string CurrentHash = "1111111111111111111111111111111111111111111111111111111111111111";
        private const string MismatchedHash = "2222222222222222222222222222222222222222222222222222222222222222";
        private const string CurrentTerunHash = "3333333333333333333333333333333333333333333333333333333333333333";
        private const string MismatchedTerunHash = "4444444444444444444444444444444444444444444444444444444444444444";

        /// <summary>DataLoader DTOs avoid UnityEngine dependencies and constructors enforce seekability and EOF.</summary>
        [Fact]
        public void DataLoaderDtosRemainEngineFreeAndConstructorsEnforceStreamBoundaries()
        {
            var dtoTypes = new[]
            {
                typeof(McapDataLoaderInitialization),
                typeof(McapDataLoaderChannel),
                typeof(McapDataLoaderSchema),
                typeof(McapDataLoaderProblem),
                typeof(McapDataLoaderTimeRange),
                typeof(McapDataLoaderMessage),
                typeof(McapDataLoaderQuery),
                typeof(McapDataLoaderBackfillQuery)
            };

            foreach (var dto in dtoTypes)
                Assert.False(TypeReferencesUnityEngine(dto), $"Unexpected UnityEngine reference on {dto.Name}.");

            using var seekable = CreateLoaderFixture();
            Assert.Throws<NotSupportedException>(() => new McapDataLoader(new NonSeekableStream(seekable), leaveOpen: true));

            var invalidPath = Path.Combine(Path.GetTempPath(), "u2f-dataloader-invalid-" + Guid.NewGuid().ToString("N") + ".mcap");
            File.WriteAllText(invalidPath, "not an mcap");
            try
            {
                Assert.Throws<EndOfStreamException>(() => new McapDataLoader(invalidPath));
            }
            finally
            {
                TryDelete(invalidPath);
            }
        }

        /// <summary>Initialize returns independent snapshots and iterator filters isolate caller mutations and edge ranges.</summary>
        [Fact]
        public void InitializationSnapshotsQueriesAndBackfillPreserveExpectedSemantics()
        {
            using var ms = CreateLoaderFixture();
            using var loader = new McapDataLoader(ms, leaveOpen: true);

            var first = loader.Initialize();
            var second = loader.Initialize();
            Assert.NotSame(first, second);
            Assert.Equal(3, first.Channels.Count);
            Assert.Equal(3, first.Schemas.Count);
            Assert.Equal(1, first.MetadataIndexes.Count);
            Assert.Equal(1, first.AttachmentIndexes.Count);
            Assert.True(first.TimeRange.HasRange);
            Assert.Equal(10UL, first.TimeRange.StartTimeNs);
            Assert.Equal(80UL, first.TimeRange.EndTimeNs);
            Assert.True(first.HasTotalMessageCount);
            Assert.Equal(9UL, first.TotalMessageCount);

            // Mutating caller DTO must not corrupt subsequent queries or channel projections.
            first.Channels.Clear();
            Assert.Equal(3, loader.Initialize().Channels.Count);
            var byTopic = loader.CreateIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dl/a" } }).ToList();
            Assert.Equal(new ulong[] { 10, 30, 50 }, byTopic.Select(m => m.LogTime));
            Assert.All(byTopic, m => Assert.Equal("/dl/a", m.Topic));
            Assert.All(byTopic, m => Assert.Equal((ushort)1, m.SchemaId));

            var byChannel = loader.CreateIterator(new McapDataLoaderQuery { ChannelIds = new List<ushort> { 2 } }).ToList();
            Assert.Equal(new ulong[] { 20, 40, 60 }, byChannel.Select(m => m.LogTime));

            var byRange = loader.CreateIterator(new McapDataLoaderQuery { StartTimeNs = 30UL, EndTimeNs = 60UL }).ToList();
            Assert.Equal(new ulong[] { 30, 40, 50, 50, 60 }, byRange.Select(m => m.LogTime));

            var latest = loader.CreateIterator(new McapDataLoaderQuery { MaxMessages = 2 }).ToList();
            Assert.Equal(new ulong[] { 80, 80 }, latest.Select(m => m.LogTime));

            Assert.Empty(loader.CreateIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dl/missing" } }));
            Assert.Empty(loader.CreateIterator(new McapDataLoaderQuery { ChannelIds = new List<ushort> { 99 } }));
            Assert.Empty(loader.CreateIterator(new McapDataLoaderQuery { StartTimeNs = 50, EndTimeNs = 20 }));

            var backfill = loader.GetBackfill(new McapDataLoaderBackfillQuery
            {
                TimeNs = 55UL,
                ChannelIds = new List<ushort> { 1, 2, 3 }
            });
            Assert.Equal(new[] { "1:50", "2:40", "3:50" }, backfill.Select(m => m.ChannelId + ":" + m.LogTime));

            Assert.Empty(loader.GetBackfill(new McapDataLoaderBackfillQuery { TimeNs = 5UL, ChannelIds = new List<ushort> { 1, 2 } }));
            var inclusive = loader.GetBackfill(new McapDataLoaderBackfillQuery { TimeNs = 50UL, ChannelIds = new List<ushort> { 1, 2 } });
            Assert.Equal(new[] { "1:50", "2:40" }, inclusive.Select(m => m.ChannelId + ":" + m.LogTime));
            var afterEnd = loader.GetBackfill(new McapDataLoaderBackfillQuery { TimeNs = 999UL, ChannelIds = new List<ushort> { 1, 2 } });
            Assert.Equal(new[] { "1:50", "2:60" }, afterEnd.Select(m => m.ChannelId + ":" + m.LogTime));

            var tied = loader.GetBackfill(new McapDataLoaderBackfillQuery
            {
                TimeNs = 80UL,
                Topics = new List<string> { "/dl/tie" }
            });
            var winner = Assert.Single(tied);
            Assert.Equal((ushort)3, winner.ChannelId);
            Assert.Equal(80UL, winner.LogTime);
            Assert.Equal(2U, winner.Sequence);
        }

        /// <summary>Sparse backfill returns only channels with prior hits.</summary>
        [Fact]
        public void SparseBackfillOmitsChannelsWithoutMessages()
        {
            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms, leaveOpen: true))
            {
                recorder.AddChannel(1, "/sparse/a", "json", "Sparse.A", "jsonschema", "{}");
                recorder.AddChannel(2, "/sparse/empty", "json", "Sparse.Empty", "jsonschema", "{}");
                recorder.AddChannel(3, "/sparse/c", "json", "Sparse.C", "jsonschema", "{}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                recorder.WriteMessage(3, 90, Encoding.UTF8.GetBytes("{\"c\":90}"));
                recorder.Close();
            }

            ms.Position = 0;
            using var loader = new McapDataLoader(ms, leaveOpen: true);
            loader.Initialize();
            var backfill = loader.GetBackfill(new McapDataLoaderBackfillQuery
            {
                TimeNs = 100,
                ChannelIds = new List<ushort> { 1, 2, 3 }
            });
            Assert.Equal(new[] { "1:10", "3:90" }, backfill.Select(m => m.ChannelId + ":" + m.LogTime));
        }

        /// <summary>Terun metadata governance compares global hash, diagnoses missing/malformed/mismatch, and preserves raw iteration.</summary>
        [Fact]
        public void TerunSchemaMetadataDiagnosticsFollowGlobalHashAndStayDiagnosticOnly()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            TerunSchemaInfoRegistry.RegisterGenerated(CreateSchemaInfo(CurrentHash));
            try
            {
                TerunSchemaMcapMetadata.TryCreateJson(CreateSchemaInfo(CurrentHash), out var matchingJson);
                TerunSchemaMcapMetadata.TryCreateJson(CreateSchemaInfo(CurrentHash, MismatchedTerunHash), out var sameGlobalJson);
                TerunSchemaMcapMetadata.TryCreateJson(CreateSchemaInfo(MismatchedHash), out var mismatchedJson);

                using (var matching = CreateLoaderFixture(matchingJson))
                using (var loader = new McapDataLoader(matching, leaveOpen: true))
                    Assert.Contains(loader.Initialize().Problems, p => p.Code == "TerunSchemaMetadataMatch");

                using (var sameGlobal = CreateLoaderFixture(sameGlobalJson))
                using (var loader = new McapDataLoader(sameGlobal, leaveOpen: true))
                    Assert.Contains(loader.Initialize().Problems, p => p.Code == "TerunSchemaMetadataMatch");

                using (var missing = CreateLoaderFixture(includeTerunMetadata: false))
                using (var loader = new McapDataLoader(missing, leaveOpen: true))
                    Assert.Contains(loader.Initialize().Problems, p => p.Code == "TerunSchemaMetadataMissing");

                using (var malformed = CreateLoaderFixture("{not-json}"))
                using (var loader = new McapDataLoader(malformed, leaveOpen: true))
                    Assert.Contains(loader.Initialize().Problems, p => p.Code == "TerunSchemaMetadataMalformed");

                using (var mismatch = CreateLoaderFixture(mismatchedJson))
                using (var loader = new McapDataLoader(mismatch, leaveOpen: true))
                {
                    Assert.Contains(loader.Initialize().Problems,
                        p => p.Code == "TerunSchemaMetadataMismatch" && p.Severity == McapDataLoaderProblemSeverity.Error);
                    Assert.NotEmpty(loader.CreateIterator(new McapDataLoaderQuery()));
                }
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        /// <summary>Summaryless and summary-present direct MCAPs support indexed/loader fallback, backfill, and reject malformed records.</summary>
        [Fact]
        public void DirectMessageFallbackSupportsQueriesBackfillAndRejectsMalformedRecords()
        {
            using (var ms = CreateDirectMcap(includeSummary: false, includeDataEnd: false, includeUnknownRecords: true))
            using (var indexed = new McapIndexedReader(ms, leaveOpen: true))
            {
                Assert.NotNull(indexed.Summary);
                Assert.Equal(2, indexed.Channels.Count);
                Assert.Single(indexed.Schemas);
                Assert.Single(indexed.MetadataIndexes);
                Assert.Single(indexed.AttachmentIndexes);
                Assert.Equal(4UL, indexed.Summary.Statistics.MessageCount);

                Assert.Equal(new ulong[] { 10, 20, 30, 40 }, indexed.ReadMessages().Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 10, 30 }, indexed.ReadMessages(new McapReadOptions { Topics = new List<string> { "/direct/a" } }).Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 20, 40 }, indexed.ReadMessages(new McapReadOptions { ChannelIds = new List<ushort> { 2 } }).Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 20, 30 }, indexed.ReadMessages(new McapReadOptions { StartTimeNs = 20, EndTimeNs = 30 }).Select(m => m.LogTime));
                Assert.Equal(new ulong[] { 30, 40 }, indexed.ReadMessages(new McapReadOptions { MaxMessages = 2 }).Select(m => m.LogTime));

                ms.Position = 0;
                using var loader = new McapDataLoader(ms, leaveOpen: true);
                var init = loader.Initialize();
                Assert.Equal(2, init.Channels.Count);
                Assert.True(init.HasTotalMessageCount);
                Assert.Equal(new ulong[] { 20, 40 }, loader.CreateIterator(new McapDataLoaderQuery { Topics = new List<string> { "/direct/b" } }).Select(m => m.LogTime));
                var backfill = loader.GetBackfill(new McapDataLoaderBackfillQuery
                {
                    TimeNs = 35UL,
                    Topics = new List<string> { "/direct/a", "/direct/b" }
                });
                Assert.Equal(new[] { "1:30", "2:20" }, backfill.Select(m => m.ChannelId + ":" + m.LogTime));
            }

            using (var withSummary = CreateDirectMcap(includeSummary: true, includeDataEnd: true, includeUnknownRecords: true))
            using (var indexed = new McapIndexedReader(withSummary, leaveOpen: true))
            {
                Assert.Empty(indexed.Summary.ChunkIndexes);
                Assert.Equal(4UL, indexed.Summary.Statistics.MessageCount);
                var union = indexed.ReadMessages(new McapReadOptions
                {
                    Topics = new List<string> { "/direct/a" },
                    ChannelIds = new List<ushort> { 2 }
                });
                Assert.Equal(new ulong[] { 10, 20, 30, 40 }, union.Select(m => m.LogTime));
            }

            Assert.Throws<InvalidDataException>(() => new McapIndexedReader(CreateMalformedDirectMcap("opcode"), leaveOpen: false));
            Assert.Throws<InvalidDataException>(() => new McapIndexedReader(CreateMalformedDirectMcap("crossing"), leaveOpen: false));
            Assert.Throws<InvalidDataException>(() => new McapIndexedReader(CreateMalformedDirectMcap("oversized"), leaveOpen: false));
            Assert.Throws<InvalidDataException>(() => new McapIndexedReader(CreateMalformedDirectMcap("bad-summary"), leaveOpen: false));
        }

        private static MemoryStream CreateLoaderFixture(string terunMetadataJson = null, bool includeTerunMetadata = true)
        {
            if (includeTerunMetadata && terunMetadataJson == null)
                TerunSchemaMcapMetadata.TryCreateJson(CreateSchemaInfo(CurrentHash), out terunMetadataJson);

            var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms, leaveOpen: true))
            {
                recorder.AddChannel(1, "/dl/a", "json", "Dl.A", "jsonschema", "{\"type\":\"object\"}");
                recorder.AddChannel(2, "/dl/b", "json", "Dl.B", "jsonschema", "{\"type\":\"object\"}");
                recorder.AddChannel(3, "/dl/tie", "json", "Dl.Tie", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                recorder.WriteMessage(2, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
                recorder.WriteMessage(1, 30, Encoding.UTF8.GetBytes("{\"a\":30}"));
                recorder.WriteMessage(2, 40, Encoding.UTF8.GetBytes("{\"b\":40}"));
                recorder.WriteMessage(1, 50, Encoding.UTF8.GetBytes("{\"a\":50}"));
                recorder.WriteMessage(3, 50, Encoding.UTF8.GetBytes("{\"tie\":50}"));
                recorder.WriteMessage(2, 60, Encoding.UTF8.GetBytes("{\"b\":60}"));
                recorder.WriteMessage(3, 80, Encoding.UTF8.GetBytes("{\"tie\":\"80a\"}"));
                recorder.WriteMessage(3, 80, Encoding.UTF8.GetBytes("{\"tie\":\"80b\"}"));
                recorder.AddAttachment("dl.txt", "text/plain", Encoding.UTF8.GetBytes("dl"), 75);
                if (includeTerunMetadata)
                    recorder.WriteMetadata(TerunSchemaMcapMetadata.MetadataName, terunMetadataJson);
                recorder.Close();
            }

            ms.Position = 0;
            return ms;
        }

        private static MemoryStream CreateDirectMcap(bool includeSummary, bool includeDataEnd, bool includeUnknownRecords)
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "direct-fixture");
                if (includeUnknownRecords)
                    writer.WriteRecord(0x80, Encoding.UTF8.GetBytes("private-data"));
                writer.WriteSchema(1, "Direct.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                writer.WriteChannel(1, 1, "/direct/a", "json", new Dictionary<string, string>());
                writer.WriteChannel(2, 1, "/direct/b", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                writer.WriteMessage(2, 1, 20, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
                writer.WriteMetadata("direct.metadata", new Dictionary<string, string> { ["value"] = "ok" });
                writer.WriteAttachment(25, 0, "direct.txt", "text/plain", Encoding.UTF8.GetBytes("direct"));
                if (includeUnknownRecords)
                    writer.WriteRecord(0x81, Encoding.UTF8.GetBytes("private-data-2"));
                writer.WriteMessage(1, 2, 30, 30, Encoding.UTF8.GetBytes("{\"a\":30}"));
                writer.WriteMessage(2, 2, 40, 40, Encoding.UTF8.GetBytes("{\"b\":40}"));
                if (includeDataEnd)
                    writer.WriteDataEnd();

                var summaryStart = includeSummary ? (ulong)writer.Position : 0UL;
                if (includeSummary)
                {
                    writer.WriteSchema(1, "Direct.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                    writer.WriteChannel(1, 1, "/direct/a", "json", new Dictionary<string, string>());
                    writer.WriteChannel(2, 1, "/direct/b", "json", new Dictionary<string, string>());
                    if (includeUnknownRecords)
                        writer.WriteRecord(0x80, Encoding.UTF8.GetBytes("summary-private"));
                    writer.WriteStatistics(
                        4, 1, 2, 1, 1, 0, 10, 40,
                        new Dictionary<ushort, ulong> { [1] = 2, [2] = 2 });
                }

                writer.WriteFooter(summaryStart, 0, 0);
                writer.WriteMagic();
            }

            ms.Position = 0;
            return ms;
        }

        private static MemoryStream CreateMalformedDirectMcap(string mode)
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "direct-" + mode);
                switch (mode)
                {
                    case "opcode":
                        writer.WriteRecord(0x00, Array.Empty<byte>());
                        writer.WriteFooter(0, 0, 0);
                        break;
                    case "crossing":
                        writer.WriteBytes(new byte[] { 0x80 });
                        WriteU64(ms, 8);
                        writer.WriteBytes(new byte[] { 1, 2, 3, 4 });
                        writer.WriteFooter(0, 0, 0);
                        break;
                    case "oversized":
                        writer.WriteBytes(new byte[] { 0x80 });
                        WriteU64(ms, McapReader.DefaultRecordSizeLimit + 1);
                        writer.WriteFooter(0, 0, 0);
                        break;
                    case "bad-summary":
                        writer.WriteFooter(ulong.MaxValue, 0, 0);
                        break;
                }
                writer.WriteMagic();
            }

            ms.Position = 0;
            return ms;
        }

        private static TerunSchemaManifestInfo CreateSchemaInfo(string globalHash, string terunHash = CurrentTerunHash)
            => new TerunSchemaManifestInfo(
                1,
                "dev.unity2foxglove.sdk",
                "DataLoaderFixture",
                1,
                globalHash,
                terunHash,
                new List<TerunSchemaTypeInfo>());

        private static bool TypeReferencesUnityEngine(Type type)
            => type.GetFields(BindingFlags.Instance | BindingFlags.Public)
                .Select(f => f.FieldType)
                .Concat(type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p => p.GetIndexParameters().Length == 0)
                    .Select(p => p.PropertyType))
                .Any(ReferencesUnityEngineType);

        private static bool ReferencesUnityEngineType(Type type)
        {
            if (type == null)
                return false;
            if ((type.Namespace ?? string.Empty).StartsWith("UnityEngine", StringComparison.Ordinal))
                return true;
            if (type.HasElementType && ReferencesUnityEngineType(type.GetElementType()))
                return true;
            return type.IsGenericType && type.GetGenericArguments().Any(ReferencesUnityEngineType);
        }

        private static void WriteU64(Stream stream, ulong value)
        {
            for (var i = 0; i < 8; i++)
                stream.WriteByte((byte)(value >> (8 * i)));
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }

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
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _inner.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
