// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Runtime behavior tests for McapWriter defensive magic, low-allocation record writes, and McapDataLoader queries.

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
    public sealed class McapWriterBehaviorTests
    {
        [Fact]
        public void McapWriterMagicReturnsDefensiveCopyAndRecordsWriteWithoutTempStreams()
        {
            Assert.Null(typeof(McapWriter).GetField(
                "Magic",
                BindingFlags.Public | BindingFlags.Static));

            var copy = McapWriter.Magic;
            Assert.Equal(8, copy.Length);
            Assert.Equal(0x89, copy[0]);
            copy[0] = 0x00;

            var fresh = McapWriter.Magic;
            Assert.Equal(0x89, fresh[0]);

            var payload = new byte[4096];
            Array.Fill(payload, (byte)'x');
            var schemaData = Encoding.UTF8.GetBytes("{}");
            var emptyMeta = new Dictionary<string, string>();
            using var stream = new MemoryStream(128 * 1024);
            using var writer = new McapWriter(stream, leaveOpen: true);

            // Warm up internal reusable record buffer.
            writer.WriteMagic();
            writer.WriteHeader("foxglove", "test");
            writer.WriteSchema(1, "demo.Msg", "jsonschema", schemaData);
            writer.WriteChannel(1, 1, "/demo", "json", emptyMeta);
            writer.WriteMessage(1, 1, 100UL, 100UL, payload);
            writer.WriteMetadata("m", emptyMeta);
            writer.WriteDataEnd(0U);
            writer.WriteSummaryOffset(McapWriter.OpcodeSchema, 0UL, 0UL);
            writer.WriteFooter(0UL, 0UL, 0U);

            stream.SetLength(0);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (uint seq = 2; seq <= 17; seq++)
                writer.WriteMessage(1, seq, seq * 100UL, seq * 100UL, payload);
            writer.WriteDataEnd(0U);
            writer.WriteSummaryOffset(McapWriter.OpcodeSchema, 0UL, 0UL);
            writer.WriteFooter(0UL, 0UL, 0U);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // 16 x 4 KiB payloads (64 KiB) would allocate > 64 KiB if temporary MemoryStreams or ToArray() buffers were used.
            Assert.True(allocated < 4096L, $"Expected reusable record buffer allocation < 4096 B, got {allocated} B.");
            Assert.True(stream.Length > 64 * 1024);
        }

        [Fact]
        public void McapDataLoaderBackfillDefaultsToMaxTimeAndExposesIteratorsAndTrailerOffset()
        {
            var trailer = new McapTrailerInfo { FooterOffset = 512UL };
            Assert.Equal(512UL, trailer.FooterOffset);

            var mcapBytes = BuildSampleMcap();
            using var stream = new MemoryStream(mcapBytes, writable: false);
            using var loader = new McapDataLoader(stream, leaveOpen: true);

            var init = loader.Initialize();
            Assert.Single(init.Channels);
            Assert.Single(init.Schemas);

            var lazyMessages = loader.CreateLazyIterator(new McapDataLoaderQuery()).ToList();
            Assert.Equal(2, lazyMessages.Count);

            var decodedMessages = loader.CreateDecodedIterator(new McapDataLoaderQuery()).ToList();
            Assert.Equal(2, decodedMessages.Count);
            Assert.True(loader.TryDecodeMessage(lazyMessages[0], null, out var singleDecoded));
            Assert.NotNull(singleDecoded);

            var backfillAll = loader.GetBackfill(null);
            var latest = Assert.Single(backfillAll);
            Assert.Equal(2000UL, latest.LogTime);

            var backfillEarly = loader.GetBackfill(new McapDataLoaderBackfillQuery { TimeNs = 1500UL });
            var earlier = Assert.Single(backfillEarly);
            Assert.Equal(1000UL, earlier.LogTime);
        }

        private static byte[] BuildSampleMcap()
        {
            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms, leaveOpen: true))
            {
                recorder.AddChannel(1U, "/tick", "json", "demo.Tick", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1U, 1000UL, Encoding.UTF8.GetBytes("{\"n\":1}"));
                recorder.WriteMessage(1U, 2000UL, Encoding.UTF8.GetBytes("{\"n\":2}"));
                recorder.Close();
            }

            return ms.ToArray();
        }
    }
}
