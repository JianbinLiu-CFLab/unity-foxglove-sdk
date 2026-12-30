// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Behavioral contract tests for McapRecorder channel isolation, scratch reuse, counts, and DataLoader fallback.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>
    /// Verifies McapRecorder default chunk sizing, channel metadata isolation,
    /// non-wrapping message count width, multi-channel scratch reuse, and DataLoader unindexed backfill.
    /// </summary>
    [Trait("Domain", "Mcap")]
    [Collection(nameof(McapWriterAllocationTestCollection))]
    public sealed class McapRecorderContractBehaviorTests
    {
        [Fact]
        public void RecorderDefaultChunkSizeMatchesWriterOptionsDefault()
        {
            Assert.Equal(McapWriterOptions.DefaultChunkSizeBytes, McapRecorder.DefaultChunkSizeBytes);
        }

        [Fact]
        public void RecorderChannelsWithEmptyMetadataDoNotShareMutableDictionaries()
        {
            var output = new MemoryStream();
            using var recorder = new McapRecorder(output, leaveOpen: true);

            recorder.AddChannel(1, "/mcap/empty-meta/a", "json", "SchemaA", "jsonschema", "{}");
            recorder.AddChannel(2, "/mcap/empty-meta/b", "json", "SchemaB", "jsonschema", "{}");
            recorder.WriteMessage(1, 10UL, new byte[] { 1 });
            recorder.WriteMessage(2, 20UL, new byte[] { 2 });

            var channelsField = typeof(McapRecorder).GetField(
                "_channels",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(channelsField);
            var channelsList = channelsField.GetValue(recorder);
            Assert.NotNull(channelsList);

            var metadataDictionaries = new List<Dictionary<string, string>>();
            foreach (var entry in (System.Collections.IEnumerable)channelsList)
            {
                var metadataField = entry.GetType().GetField("Metadata", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (metadataField?.GetValue(entry) is Dictionary<string, string> metadata)
                    metadataDictionaries.Add(metadata);
            }

            Assert.Equal(2, metadataDictionaries.Count);
            Assert.NotSame(metadataDictionaries[0], metadataDictionaries[1]);

            metadataDictionaries[0]["mutated"] = "only-channel-1";
            Assert.False(metadataDictionaries[1].ContainsKey("mutated"));

            var chunkBufField = typeof(McapRecorder).GetField(
                "_chunkBuf",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(chunkBufField);
            Assert.True(chunkBufField.IsInitOnly);

            recorder.Close();
        }

        [Fact]
        public void RecorderStatisticsTrackUlongCountsPerChannelAcrossMultipleChannels()
        {
            var msgCountField = typeof(McapRecorder).GetField("_msgCount", BindingFlags.Instance | BindingFlags.NonPublic);
            var serverStatesField = typeof(McapRecorder).GetField("_serverChannelWriteStates", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(msgCountField);
            Assert.NotNull(serverStatesField);
            Assert.Equal(typeof(ulong), msgCountField.FieldType);

            var output = new MemoryStream();
            using (var recorder = new McapRecorder(output, leaveOpen: true))
            {
                recorder.AddChannel(1, "/mcap/counts/a", "json", "Counts", "jsonschema", "{}");
                recorder.AddChannel(2, "/mcap/counts/b", "json", "Counts", "jsonschema", "{}");
                var payload = Encoding.UTF8.GetBytes("{}");

                recorder.WriteMessage(1, 10UL, payload);
                recorder.WriteMessage(2, 15UL, payload);

                var serverStates = (System.Collections.IDictionary)serverStatesField.GetValue(recorder);
                Assert.NotNull(serverStates);
                var channel1State = serverStates[1U];
                Assert.NotNull(channel1State);

                var seqField = channel1State.GetType().GetField("Seq", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var channelMsgCountField = channel1State.GetType().GetField("MsgCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.NotNull(seqField);
                Assert.NotNull(channelMsgCountField);
                Assert.Equal(typeof(uint), seqField.FieldType);
                Assert.Equal(typeof(ulong), channelMsgCountField.FieldType);

                // Position channel 1 right at the 32-bit boundary so the next writes wrap uint Seq
                // while proving internal per-channel and total statistics counters advance as ulong.
                seqField.SetValue(channel1State, uint.MaxValue);
                channelMsgCountField.SetValue(channel1State, (ulong)uint.MaxValue);
                msgCountField.SetValue(recorder, (ulong)uint.MaxValue + 1UL);

                recorder.WriteMessage(1, 20UL, payload);
                recorder.WriteMessage(1, 30UL, payload);
                recorder.Close();
            }

            output.Position = 0;
            using var reader = new McapIndexedReader(output, leaveOpen: true);
            Assert.NotNull(reader.Summary.Statistics);
            Assert.Equal((ulong)uint.MaxValue + 3UL, reader.Summary.Statistics.MessageCount);
            Assert.Equal(2U, reader.Summary.Statistics.ChannelCount);
            Assert.Equal(typeof(ulong), typeof(McapStatistics).GetField("MessageCount")?.FieldType
                ?? typeof(McapStatistics).GetProperty("MessageCount")?.PropertyType);
            Assert.Equal((ulong)uint.MaxValue + 2UL, reader.Summary.Statistics.ChannelMessageCounts[1]);
            Assert.Equal(1UL, reader.Summary.Statistics.ChannelMessageCounts[2]);

            var channel1Sequences = reader.ReadMessages()
                .Where(m => m.ChannelId == 1)
                .OrderBy(m => m.LogTime)
                .Select(m => m.Sequence)
                .ToArray();
            Assert.Equal(new uint[] { 0u, uint.MaxValue, 0u }, channel1Sequences);
        }

        [Fact]
        public void MultiChannelChunkFlushesDeduplicateChannelsAndReuseScratchWithoutPerMessageAllocations()
        {
            var output = new MemoryStream(4 << 20);
            var payload = new byte[512];
            using var recorder = new McapRecorder(
                output,
                null,
                new McapWriterOptions { ChunkSizeBytes = 16 * 1024, Compression = "" },
                leaveOpen: true);
            recorder.AddChannel(1, "/mcap/multi/a", "json", "Multi", "jsonschema", "{}");
            recorder.AddChannel(2, "/mcap/multi/b", "json", "Multi", "jsonschema", "{}");
            recorder.AddChannel(3, "/mcap/multi/c", "json", "Multi", "jsonschema", "{}");

            ulong timestamp = 1;
            for (var warmup = 0; warmup < 400; warmup++)
                recorder.WriteMessage((uint)((warmup % 3) + 1), timestamp++, payload);

            var inChunkAllocations = new List<long>(300);
            var flushAllocations = new List<long>();
            Assert.True(GC.TryStartNoGCRegion(8 << 20), "Steady-state multi-channel sampling requires a GC-free window.");
            try
            {
                for (var index = 0; index < 300; index++)
                {
                    var beforePos = output.Position;
                    var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                    recorder.WriteMessage((uint)((index % 3) + 1), timestamp++, payload);
                    var delta = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
                    if (output.Position == beforePos)
                        inChunkAllocations.Add(delta);
                    else
                        flushAllocations.Add(delta);
                }
            }
            finally
            {
                GC.EndNoGCRegion();
            }

            recorder.Close();
            output.Position = 0;
            using var reader = new McapIndexedReader(output, leaveOpen: true);

            Assert.NotEmpty(inChunkAllocations);
            Assert.NotEmpty(flushAllocations);
            Assert.Equal(0L, inChunkAllocations.Max());
            Assert.True(flushAllocations.Max() < 8192L, $"Multi-channel flush allocated {flushAllocations.Max()} bytes (expected well below 16 KiB raw chunk copy).");
            Assert.Equal(3, reader.Summary.Channels.Count);
        }

        [Fact]
        public void DataLoaderReportsUnindexedSequentialFallbackAndSupportsLatestBeforeBackfill()
        {
            using var direct = BuildUnindexedMcapFixture();
            using var loader = new McapDataLoader(direct, leaveOpen: true);

            var init = loader.Initialize();
            Assert.Contains(init.Problems, problem => problem.Code == "UnindexedSequentialFallback");

            var backfill = loader.GetBackfill(new McapDataLoaderBackfillQuery
            {
                TimeNs = 45UL,
                ChannelIds = new List<ushort> { 1, 2 }
            }).ToList();

            Assert.Equal(2, backfill.Count);
            Assert.Contains(backfill, msg => msg.ChannelId == 1 && msg.LogTime == 40UL);
            Assert.Contains(backfill, msg => msg.ChannelId == 2 && msg.LogTime == 15UL);
        }

        private static MemoryStream BuildUnindexedMcapFixture()
        {
            var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "mcap-contract-unindexed");
                writer.WriteSchema(1, "contract.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                writer.WriteChannel(1, 1, "/mcap/fallback/a", "json", new Dictionary<string, string>());
                writer.WriteChannel(2, 1, "/mcap/fallback/b", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 1, 10UL, 10UL, Encoding.UTF8.GetBytes("a10"));
                writer.WriteMessage(2, 1, 15UL, 15UL, Encoding.UTF8.GetBytes("b15"));
                writer.WriteMessage(1, 2, 40UL, 40UL, Encoding.UTF8.GetBytes("a40"));
                writer.WriteMessage(2, 2, 50UL, 50UL, Encoding.UTF8.GetBytes("b50"));
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }

            stream.Position = 0;
            return stream;
        }
    }
}
