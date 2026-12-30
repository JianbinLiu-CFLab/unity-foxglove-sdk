// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP compression, binary reader helpers, summary reading, and replay engine load/tick.

using System.Collections.Generic;
using System.IO;
using System.Text;
using System;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>MCAP read path from compression and summary parsing to replay engine load, tick and channel mapping.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapReaderAndReplayLoadTests
    {
        static byte[] GenerateMinimalMcap()
        {
            var ms = new MemoryStream();
            ms.Write(McapWriter.Magic, 0, 8);
            // Header
            var hdr = new MemoryStream();
            McapWriter.WriteString(hdr, ""); McapWriter.WriteString(hdr, "test");
            WriteRecord(ms, 0x01, hdr);
            // Schema id=1
            var sch = new MemoryStream();
            McapWriter.WriteU16(sch, 1);
            McapWriter.WriteString(sch, "TestSchema"); McapWriter.WriteString(sch, "jsonschema");
            McapWriter.WriteLengthPrefixedBytes(sch, Encoding.UTF8.GetBytes("{}"));
            WriteRecord(ms, 0x03, sch);
            // Channel id=1, sid=1
            var ch = new MemoryStream();
            McapWriter.WriteU16(ch, 1); McapWriter.WriteU16(ch, 1);
            McapWriter.WriteString(ch, "/test"); McapWriter.WriteString(ch, "json");
            McapWriter.WriteStringMap(ch, new Dictionary<string, string>());
            WriteRecord(ms, 0x04, ch);
            // Chunk with 2 messages
            var chunkMs = new MemoryStream();
            WriteMcapMessage(chunkMs, 1, 0, 1000, 1000, new byte[] { 1 });
            var secondMessageOffset = (ulong)chunkMs.Position;
            WriteMcapMessage(chunkMs, 1, 1, 2000, 2000, new byte[] { 2 });
            // MessageIndex
            var miMs = new MemoryStream();
            McapWriter.WriteU16(miMs, 1);
            McapWriter.WriteU32(miMs, 2 * 16); // 2 entries * 16 bytes
            McapWriter.WriteU64(miMs, 1000); McapWriter.WriteU64(miMs, 0);
            McapWriter.WriteU64(miMs, 2000); McapWriter.WriteU64(miMs, secondMessageOffset);
            // Write chunk
            var chunkOff = (ulong)ms.Position;
            var chunkData = new MemoryStream();
            McapWriter.WriteU64(chunkData, 1000); McapWriter.WriteU64(chunkData, 2000); // st/et
            McapWriter.WriteU64(chunkData, (ulong)chunkMs.Length); // uncompSize
            McapWriter.WriteU32(chunkData, 0); // crc
            McapWriter.WriteString(chunkData, ""); // compression
            McapWriter.WriteU64(chunkData, (ulong)chunkMs.Length); // compSize
            chunkMs.Position = 0; chunkMs.CopyTo(chunkData);
            var chunkRecordLength = WriteRecord(ms, 0x06, chunkData);
            // MessageIndex after chunk
            var miStart = (ulong)ms.Position;
            var messageIndexRecordLength = WriteRecord(ms, 0x07, miMs);
            // DataEnd
            var de = new MemoryStream();
            McapWriter.WriteU32(de, 0);
            WriteRecord(ms, 0x0F, de);
            // Summary
            var sumStart = (ulong)ms.Position;
            // Schema copy
            var schemaGroupStart = (ulong)ms.Position;
            var schContent = sch.ToArray();
            WriteRecord(ms, 0x03, new MemoryStream(schContent));
            var schemaGroupLength = (ulong)ms.Position - schemaGroupStart;
            // Channel copy
            var channelGroupStart = (ulong)ms.Position;
            var chContent = ch.ToArray();
            WriteRecord(ms, 0x04, new MemoryStream(chContent));
            var channelGroupLength = (ulong)ms.Position - channelGroupStart;
            // Statistics
            var statisticsGroupStart = (ulong)ms.Position;
            var stats = new MemoryStream();
            McapWriter.WriteU64(stats, 2); // msgCount
            McapWriter.WriteU16(stats, 1); // schemaCount
            McapWriter.WriteU32(stats, 1); // chCount
            McapWriter.WriteU32(stats, 0); // att
            McapWriter.WriteU32(stats, 0); // meta
            McapWriter.WriteU32(stats, 1); // chunkCount
            McapWriter.WriteU64(stats, 1000); // st
            McapWriter.WriteU64(stats, 2000); // et
            McapWriter.WriteU32(stats, 10); // cms 1*10
            McapWriter.WriteU16(stats, 1); McapWriter.WriteU64(stats, 2);
            WriteRecord(ms, 0x0B, stats);
            var statisticsGroupLength = (ulong)ms.Position - statisticsGroupStart;
            // ChunkIndex
            var chunkIndexGroupStart = (ulong)ms.Position;
            var cix = new MemoryStream();
            McapWriter.WriteU64(cix, 1000); McapWriter.WriteU64(cix, 2000);
            McapWriter.WriteU64(cix, chunkOff);
            McapWriter.WriteU64(cix, chunkRecordLength);
            McapWriter.WriteU32(cix, 10); // 1 * 10
            McapWriter.WriteU16(cix, 1); McapWriter.WriteU64(cix, miStart);
            McapWriter.WriteU64(cix, messageIndexRecordLength);
            McapWriter.WriteString(cix, "");
            McapWriter.WriteU64(cix, (ulong)chunkMs.Length);
            McapWriter.WriteU64(cix, (ulong)chunkMs.Length);
            WriteRecord(ms, 0x08, cix);
            var chunkIndexGroupLength = (ulong)ms.Position - chunkIndexGroupStart;
            // SummaryOffset
            var sumOffStart = (ulong)ms.Position;
            WriteSummaryOffset(ms, 0x03, schemaGroupStart, schemaGroupLength);
            WriteSummaryOffset(ms, 0x04, channelGroupStart, channelGroupLength);
            WriteSummaryOffset(ms, 0x0B, statisticsGroupStart, statisticsGroupLength);
            WriteSummaryOffset(ms, 0x08, chunkIndexGroupStart, chunkIndexGroupLength);
            // Footer
            var ftr = new MemoryStream();
            McapWriter.WriteU64(ftr, sumStart); McapWriter.WriteU64(ftr, sumOffStart); McapWriter.WriteU32(ftr, 0);
            WriteRecord(ms, 0x02, ftr);
            // Trailing magic
            ms.Write(McapWriter.Magic, 0, 8);
            return ms.ToArray();
        }

        static void WriteSummaryOffset(Stream stream, byte groupOpcode, ulong groupStart, ulong groupLength)
        {
            var content = new MemoryStream();
            content.WriteByte(groupOpcode);
            McapWriter.WriteU64(content, groupStart);
            McapWriter.WriteU64(content, groupLength);
            WriteRecord(stream, 0x0E, content);
        }

        static ulong WriteRecord(Stream s, byte opcode, MemoryStream content)
        {
            s.WriteByte(opcode);
            var length = (int)content.Length;
            McapWriter.WriteU64(s, (ulong)length);
            if (content.TryGetBuffer(out var segment))
            {
                s.Write(segment.Array, segment.Offset, length);
            }
            else
            {
                var data = content.ToArray();
                s.Write(data, 0, data.Length);
            }

            return 1UL + 8UL + (ulong)length;
        }

        static void WriteMcapMessage(Stream s, ushort ch, uint seq, ulong log, ulong pub, byte[] d)
        {
            var m = new MemoryStream();
            McapWriter.WriteU16(m, ch); McapWriter.WriteU32(m, seq);
            McapWriter.WriteU64(m, log); McapWriter.WriteU64(m, pub);
            if (d != null) m.Write(d, 0, d.Length);
            var c = m.ToArray();
            s.WriteByte(0x05);
            McapWriter.WriteU64(s, (ulong)c.Length);
            s.Write(c, 0, c.Length);
        }

        /// <summary>
        /// No-op decompress (empty compression) must return original
        /// data unchanged.
        /// </summary>
        [Fact]
        public void CompressionRoundtrip()
        {
            var original = Encoding.UTF8.GetBytes("Hello MCAP compression test!");

            // No compression — data unchanged
            var result = McapCompression.Decompress("", original, original.Length);
            Assert.True(Encoding.UTF8.GetString(result) == "Hello MCAP compression test!", "No-op decompress returns original");
        }

        /// <summary>
        /// Verifies <c>ReadU16LE</c> and <c>ReadU32LE</c> correctly
        /// parse little-endian values from a byte buffer.
        /// </summary>
        [Fact]
        public void BinaryReaderHelpers()
        {
            var buf = new byte[] { 0x01, 0x00, 0x02, 0x00, 0x00, 0x00 };
            var off = 0;
            var v16 = McapBinaryReader.ReadU16LE(buf, ref off);
            Assert.True(v16 == 1, "ReadU16LE ok");
            var v32 = McapBinaryReader.ReadU32LE(buf, ref off);
            Assert.True(v32 == 2, "ReadU32LE ok");
        }

        /// <summary>
        /// Generates a minimal MCAP file, reads the summary, and
        /// verifies schema, channel, chunk index, and statistics counts.
        /// </summary>
        [Fact]
        public void McapReaderSummary()
        {
            var data = GenerateMinimalMcap();
            var reader = new McapReader(new MemoryStream(data));
            var summary = reader.ReadSummary();
            Assert.True(summary.Schemas.Count == 1, "Has 1 schema");
            Assert.True(summary.Schemas[0].Name == "TestSchema", "Schema name");
            Assert.True(summary.Channels.Count == 1, "Has 1 channel");
            Assert.True(summary.Channels[0].Topic == "/test", "Channel topic");
            Assert.True(summary.ChunkIndexes.Count == 1, "Has 1 ChunkIndex");
            Assert.True(summary.Statistics.MessageCount == 2, "Statistics messageCount=2");
            Assert.True(summary.Statistics.ChunkCount == 1, "Statistics chunkCount=1");
        }

        /// <summary>
        /// Loads a minimal MCAP file into the replay engine and verifies
        /// load state, seek capability, time range, and channel count.
        /// </summary>
        [Fact]
        public void ReplayEngineLoad()
        {
            var data = GenerateMinimalMcap();
            var path = Path.Combine(Path.GetTempPath(), $"test_replay_load_{Guid.NewGuid()}.mcap");
            File.WriteAllBytes(path, data);
            try
            {
                using var engine = new McapReplayEngine();
                engine.Load(path);
                Assert.True(engine.IsLoaded, "Replay engine loaded");
                Assert.True(engine.CanSeek, "CanSeek true");
                Assert.True(engine.StartTimeNs == 1000, "StartTime correct");
                Assert.True(engine.EndTimeNs == 2000, "EndTime correct");
                Assert.True(engine.Channels.Count == 1, "Has 1 channel");
            }
            finally { File.Delete(path); }
        }

        /// <summary>
        /// Seeking to the first message's timestamp includes that message. Ticking through the
        /// last message preserves the order, timestamps and payloads of both messages.
        /// </summary>
        [Fact]
        public void ReplayEngineTick()
        {
            var data = GenerateMinimalMcap();
            var path = Path.Combine(Path.GetTempPath(), $"test_replay_tick_{Guid.NewGuid()}.mcap");
            File.WriteAllBytes(path, data);
            try
            {
                using var engine = new McapReplayEngine();
                engine.Load(path);
                engine.Seek(engine.StartTimeNs);
                engine.Play();

                var batch = engine.Tick(engine.EndTimeNs);

                using var other = new McapReplayEngine();
                other.Load(path);
                other.Seek(other.StartTimeNs);
                other.Play();
                var otherBatch = other.Tick(other.StartTimeNs);
                Assert.NotSame(batch, otherBatch);
                Assert.Equal(other.StartTimeNs, Assert.Single(otherBatch).LogTime);
                Assert.Collection(batch,
                    first =>
                    {
                        Assert.Equal(engine.StartTimeNs, first.LogTime);
                        Assert.Equal(1000UL, first.PublishTime);
                        Assert.Equal(new byte[] { 1 }, first.Data);
                    },
                    second =>
                    {
                        Assert.Equal(engine.EndTimeNs, second.LogTime);
                        Assert.Equal(2000UL, second.PublishTime);
                        Assert.Equal(new byte[] { 2 }, second.Data);
                    });
                Assert.True(engine.IsLoaded, "Engine still loaded after Tick");

                var callerBuffer = new List<McapMessage>(batch);
                engine.Seek(engine.StartTimeNs);
                engine.Play();
                Assert.Same(callerBuffer, engine.Tick(engine.StartTimeNs, callerBuffer));
                Assert.Equal(engine.StartTimeNs, Assert.Single(callerBuffer).LogTime);
                Assert.Same(batch, engine.Tick(engine.EndTimeNs));
                Assert.Equal(engine.EndTimeNs, Assert.Single(batch).LogTime);
                Assert.Equal(engine.StartTimeNs, Assert.Single(callerBuffer).LogTime);
                Assert.Same(batch, engine.Tick(engine.EndTimeNs));
                Assert.Empty(batch);
                Assert.Same(callerBuffer, engine.Tick(engine.EndTimeNs, callerBuffer));
                Assert.Empty(callerBuffer);
            }
            finally { File.Delete(path); }
        }

        /// <summary>
        /// Verifies the replay channel ID constant has the high bit set
        /// (<c>0x80000001</c>) to distinguish replay channels from live.
        /// </summary>
        [Fact]
        public void ChannelIdMapping()
        {
            var replayId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
            Assert.True(replayId == 0x80000001, "Replay channel ID base | 1 = 0x80000001");
            Assert.True((replayId & 0x80000000) != 0, "Replay channel ID has high bit set");
        }
    }
}
