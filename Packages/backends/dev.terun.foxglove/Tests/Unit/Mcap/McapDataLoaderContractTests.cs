// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    public sealed partial class McapDataLoaderContractTests
    {
        [Fact]
        public void ChannelAndTopicFiltersUseUnionSemantics()
        {
            using var stream = BuildTwoChannelMcap();
            using var loader = new McapDataLoader(stream, leaveOpen: true);

            var messages = loader.CreateIterator(new McapDataLoaderQuery
            {
                ChannelIds = new List<ushort> { 1 },
                Topics = new List<string> { "/b" }
            }).ToList();

            Assert.Equal(new ushort[] { 1, 2 }, messages.Select(message => message.ChannelId).ToArray());
        }

        [Fact]
        public void InitializeReturnsIndependentSnapshots()
        {
            using var stream = BuildTwoChannelMcap();
            using var loader = new McapDataLoader(stream, leaveOpen: true);

            var first = loader.Initialize();
            first.Channels[0].Topic = "mutated";
            first.Channels.Clear();

            var second = loader.Initialize();
            Assert.NotSame(first, second);
            Assert.Equal(2, second.Channels.Count);
            Assert.Equal("/a", second.Channels[0].Topic);
        }

        [Fact]
        public void EagerAndLazyMaxMessagesUseDocumentedRetentionPolicies()
        {
            using var stream = BuildOrderedMessagesMcap();
            using var loader = new McapDataLoader(stream, leaveOpen: true);
            var query = new McapDataLoaderQuery { MaxMessages = 2 };

            var eager = loader.CreateIterator(query).Select(message => message.LogTime).ToArray();
            var lazy = loader.CreateLazyIterator(query).Select(message => message.LogTime).ToArray();

            Assert.Equal(new ulong[] { 2, 3 }, eager);
            Assert.Equal(new ulong[] { 1, 2 }, lazy);
        }

        [Fact]
        public void AmendmentStatisticsAccumulateRecordsWhenIndexesWereOmitted()
        {
            var path = Path.Combine(Path.GetTempPath(), "mcap-amendment-review-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                File.WriteAllBytes(path, BuildUnindexedAttachmentMetadataMcap());
                using (var amendment = new McapAmendmentWriter(path))
                {
                    amendment.AddAttachment("new", "application/octet-stream", new byte[] { 2 }, 2);
                    amendment.AddMetadata("new", new Dictionary<string, string> { ["k"] = "v" });
                    amendment.Close();
                }

                using var stream = File.OpenRead(path);
                var summary = new McapReader(stream).ReadSummary();
                Assert.Equal((ulong)2, summary.Statistics.AttachmentCount);
                Assert.Equal((ulong)3, summary.Statistics.MetadataCount);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                var backup = path + ".bak";
                if (File.Exists(backup)) File.Delete(backup);
            }
        }

        [Fact]
        public void MetadataLookupFallsBackWhenMetadataIndexesWereOmitted()
        {
            using var stream = BuildMetadataWithoutIndexMcap();
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            var metadata = reader.FindMetadata("review");

            Assert.NotNull(metadata);
            Assert.Equal("v", metadata.Metadata["k"]);
            Assert.Null(reader.FindMetadata(name => name == "review", _ => false));
        }

        [Fact]
        public void MetadataLookupFallsBackWhenMetadataIndexIsPartial()
        {
            using var stream = BuildPartiallyIndexedMetadataMcap();
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            var metadata = reader.FindMetadata("unindexed");

            Assert.NotNull(metadata);
            Assert.Equal("fallback", metadata.Metadata["k"]);
        }

        [Fact]
        public void MetadataLookupDoesNotScanWhenMetadataIndexLacksRequestedName()
        {
            using var source = BuildCompleteMetadataIndexMcap();
            using var stream = new CountingReadStream(source.ToArray());
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            stream.ResetReadOperations();

            Assert.Null(reader.FindMetadata("missing"));
            Assert.Equal(3, stream.ReadOperations);
        }

        [Fact]
        public void MetadataLookupDoesNotScanWhenOnlyTheContentDiffers()
        {
            using var source = BuildCompleteMetadataIndexMcap();
            using var stream = new CountingReadStream(source.ToArray());
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            stream.ResetReadOperations();

            Assert.Null(reader.FindMetadata(_ => true, _ => false));
            Assert.Equal(6, stream.ReadOperations);
        }

        [Fact]
        public void MetadataLookupDoesNotScanWhenStatisticsDeclareNoMetadata()
        {
            using var source = BuildNoMetadataWithCorruptDataRecordMcap();
            using var stream = new CountingReadStream(source.ToArray());
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            stream.ResetReadOperations();

            Assert.Null(reader.FindMetadata("missing"));
            Assert.Equal(0, stream.ReadOperations);
        }

        [Fact]
        public void MetadataLookupRejectsAnIndexPointingAtTheWrongRecord()
        {
            using var stream = BuildPartiallyIndexedMetadataMcap("unindexed");
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            var metadata = reader.FindMetadata("unindexed");

            Assert.NotNull(metadata);
            Assert.Equal("fallback", metadata.Metadata["k"]);
        }

        [Fact]
        public void MetadataLookupFallsBackWhenIndexCountMatchesButCoverageIsIncomplete()
        {
            using var stream = BuildDuplicateIndexedMetadataMcap();
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            var metadata = reader.FindMetadata("hidden");

            Assert.NotNull(metadata);
            Assert.Equal("fallback", metadata.Metadata["k"]);
        }

        [Fact]
        public void IndexedReaderCachesMetadataIndexCompletenessAcrossMisses()
        {
            using var source = BuildCompleteMetadataIndexMcap();
            using var stream = new CountingReadStream(source.ToArray());
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            stream.ResetReadOperations();

            Assert.Null(reader.FindMetadata("missing-first"));
            Assert.Equal(3, stream.ReadOperations);

            stream.ResetReadOperations();

            Assert.Null(reader.FindMetadata("missing-second"));
            Assert.Equal(0, stream.ReadOperations);
        }

        [Fact]
        public void ReplayEngineFindMetadataRevalidatesIndexCompletenessAfterSummaryMutation()
        {
            var path = Path.Combine(Path.GetTempPath(), $"w6-s1-summary-mutation-{Guid.NewGuid():N}.mcap");
            try
            {
                using (var source = BuildCompleteMetadataIndexMcap())
                    File.WriteAllBytes(path, source.ToArray());

                using var engine = new McapReplayEngine();
                engine.Load(path);

                // Trigger completeness verification before mutating the exposed summary list.
                Assert.Null(engine.FindMetadata("missing"));

                engine.Summary.MetadataIndexes.Clear();

                // Data-section fallback must still locate the record after Summary mutation.
                var metadata = engine.FindMetadata("indexed");
                Assert.NotNull(metadata);
                Assert.Equal("indexed", metadata.Metadata["k"]);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ReplayEngineReloadIsolatesMetadataLookupCacheBetweenFiles()
        {
            var firstPath = Path.Combine(Path.GetTempPath(), $"w6-s1-reload-first-{Guid.NewGuid():N}.mcap");
            var secondPath = Path.Combine(Path.GetTempPath(), $"w6-s1-reload-second-{Guid.NewGuid():N}.mcap");
            try
            {
                using (var first = BuildCompleteMetadataIndexMcap())
                    File.WriteAllBytes(firstPath, first.ToArray());
                File.WriteAllBytes(secondPath, BuildUnindexedAttachmentMetadataMcap());

                using var engine = new McapReplayEngine();
                engine.Load(firstPath);
                Assert.Equal("indexed", engine.FindMetadata("indexed")?.Metadata["k"]);
                Assert.Null(engine.FindMetadata("old"));

                engine.Load(secondPath);
                Assert.Null(engine.FindMetadata("indexed"));
                Assert.Equal("v", engine.FindMetadata("old")?.Metadata["k"]);
            }
            finally
            {
                if (File.Exists(firstPath))
                    File.Delete(firstPath);
                if (File.Exists(secondPath))
                    File.Delete(secondPath);
            }
        }

        [Fact]
        public void ReplayMetadataLookupFallsBackWhenIndexCountMatchesButCoverageIsIncomplete()
        {
            var path = Path.Combine(Path.GetTempPath(), "mcap-replay-duplicate-index-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = BuildDuplicateIndexedMetadataMcap())
                    File.WriteAllBytes(path, stream.ToArray());

                using var engine = new McapReplayEngine();
                engine.Load(path);
                var metadata = engine.FindMetadata("hidden");

                Assert.NotNull(metadata);
                Assert.Equal("fallback", metadata.Metadata["k"]);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void ReplayMetadataLookupFallsBackWhenMetadataIndexIsPartial()
        {
            var path = Path.Combine(Path.GetTempPath(), "mcap-replay-partial-metadata-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = BuildPartiallyIndexedMetadataMcap())
                    File.WriteAllBytes(path, stream.ToArray());

                using var engine = new McapReplayEngine();
                engine.Load(path);
                var metadata = engine.FindMetadata("unindexed");

                Assert.NotNull(metadata);
                Assert.Equal("fallback", metadata.Metadata["k"]);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void ReplayMetadataLookupDoesNotScanWhenStatisticsDeclareNoMetadata()
        {
            var path = Path.Combine(Path.GetTempPath(), "mcap-replay-empty-metadata-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = BuildNoMetadataWithCorruptDataRecordMcap())
                    File.WriteAllBytes(path, stream.ToArray());

                using var engine = new McapReplayEngine();
                engine.Load(path);
                Assert.Null(engine.FindMetadata("missing"));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void MetadataFallbackReturnsFreshValuesAndHonorsCumulativeBounds()
        {
            using (var stream = BuildMetadataWithoutIndexMcap())
            using (var reader = new McapIndexedReader(stream, leaveOpen: true))
            {
                var first = reader.FindMetadata("review");
                first.Metadata["k"] = "caller mutation";

                var second = reader.FindMetadata("review");
                Assert.Equal("v", second.Metadata["k"]);
            }

            using (var stream = BuildPartiallyIndexedMetadataMcap())
            using (var reader = new McapReader(stream))
            {
                var summary = reader.ReadSummary();
                Assert.Throws<InvalidOperationException>(() =>
                    reader.BuildMetadataIndexInDataSection(
                        summary.DataSectionEndOffset,
                        maxRecords: 1,
                        maxBytes: 0));
            }
        }

        [Fact]
        public void LatestTieUsesStableSourcePositionAcrossSequentialCandidates()
        {
            using var stream = BuildTieMcap();
            using var reader = new McapReader(stream);
            var summary = reader.ReadSummary();
            var latest = new Dictionary<ushort, McapMessage>();
            reader.VisitSequentialMessages(
                summary.DataSectionEndOffset,
                message => McapLatestAtQuery.ConsiderLatestCandidate(
                    message,
                    new McapReadOptions { EndTimeNs = 100 },
                    null,
                    latest));

            Assert.Single(latest);
            Assert.Equal(new byte[] { 2 }, latest[1].Data);
            Assert.True(latest[1].SourceOffset > 0);
        }

        [Fact]
        public void LatestTieMatchesIndexedAndSequentialReadLatestBeforePaths()
        {
            using var stream = BuildIndexedTieMcap();
            using var reader = new McapIndexedReader(stream, leaveOpen: true);
            var options = new McapReadOptions
            {
                EndTimeNs = 100,
                ChannelIds = new List<ushort> { 1 }
            };

            Assert.NotEmpty(reader.Summary.ChunkIndexes);
            var indexed = reader.ReadLatestBefore(options);
            Assert.Single(indexed);
            Assert.Equal(new byte[] { 2 }, indexed[0].Data);

            reader.Summary.ChunkIndexes.Clear();
            var sequential = reader.ReadLatestBefore(options);
            Assert.Single(sequential);
            Assert.Equal(new byte[] { 2 }, sequential[0].Data);
            Assert.Equal(indexed[0].SourceOffset, sequential[0].SourceOffset);
            Assert.Equal(indexed[0].SourceRecordOffset, sequential[0].SourceRecordOffset);
        }

        private static MemoryStream BuildTwoChannelMcap()
        {
            var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "review");
                writer.WriteChannel(1, 0, "/a", "json", new Dictionary<string, string>());
                writer.WriteChannel(2, 0, "/b", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("a"));
                writer.WriteMessage(2, 1, 20, 20, Encoding.UTF8.GetBytes("b"));
                writer.WriteDataEnd();
                var summary = new McapFileSummary
                {
                    Statistics = new McapStatistics
                    {
                        MessageCount = 2,
                        ChannelCount = 2,
                        MessageStartTime = 10,
                        MessageEndTime = 20,
                        ChannelMessageCounts = new Dictionary<ushort, ulong> { [1] = 1, [2] = 1 }
                    }
                };
                summary.Channels.Add(new McapChannel { Id = 1, Topic = "/a", MessageEncoding = "json" });
                summary.Channels.Add(new McapChannel { Id = 2, Topic = "/b", MessageEncoding = "json" });
                McapSummarySerializer.WriteSummaryAndFooter(writer, summary, true, true);
                writer.WriteMagic();
                writer.Flush();
            }

            stream.Position = 0;
            return stream;
        }

        private static MemoryStream BuildOrderedMessagesMcap()
        {
            var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "retention");
                writer.WriteChannel(1, 0, "/ordered", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 1, 1, 1, new byte[] { 1 });
                writer.WriteMessage(1, 2, 2, 2, new byte[] { 2 });
                writer.WriteMessage(1, 3, 3, 3, new byte[] { 3 });
                writer.WriteDataEnd();
                var summary = new McapFileSummary
                {
                    Statistics = new McapStatistics
                    {
                        MessageCount = 3,
                        ChannelCount = 1,
                        MessageStartTime = 1,
                        MessageEndTime = 3,
                        ChannelMessageCounts = new Dictionary<ushort, ulong> { [1] = 3 }
                    }
                };
                summary.Channels.Add(new McapChannel { Id = 1, Topic = "/ordered", MessageEncoding = "json" });
                McapSummarySerializer.WriteSummaryAndFooter(writer, summary, true, true);
                writer.WriteMagic();
                writer.Flush();
            }

            stream.Position = 0;
            return stream;
        }

    }
}
