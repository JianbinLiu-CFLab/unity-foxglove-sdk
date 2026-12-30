// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP compressed chunk roundtrip and readability tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapChunkCompressionTests
    {
        /// <summary>
                /// Tests LZ4, Zstd, and no-op compression roundtrips: compress
                /// then decompress must return original data.
                /// </summary>
                [Fact]
                public void CompressedChunkRoundtrip()
                {
                    var raw = Encoding.UTF8.GetBytes("Hello MCAP compression test!");

                    var lz4Comp = McapCompression.Compress("lz4", raw);
                    var lz4Result = McapCompression.Decompress("lz4", lz4Comp, raw.Length);
                    Assert.True(raw.SequenceEqual(lz4Result), "LZ4 compress-decompress roundtrip");

                    var zstdComp = McapCompression.Compress("zstd", raw);
                    var zstdResult = McapCompression.Decompress("zstd", zstdComp, raw.Length);
                    Assert.True(raw.SequenceEqual(zstdResult), "Zstd compress-decompress roundtrip");

                    // No compression currently returns the original buffer so callers can avoid a needless copy.
                    var noneComp = McapCompression.Compress("", raw);
                    Assert.True(raw == noneComp, "No-op compress returns original array");
                }

        /// <summary>
                /// Produces an LZ4-compressed MCAP file, reads it back, and
                /// verifies the chunk index reports the correct compression and
                /// the decompressed chunk matches original size.
                /// </summary>
                [Fact]
                public void CompressedMcapReadable()
                {
                    var ms = new MemoryStream();
                    ms.Write(McapWriter.Magic, 0, 8);
                    BuildMinimalHeader(ms);

                    var sch = new MemoryStream();
                    McapWriter.WriteU16(sch, 1);
                    McapWriter.WriteString(sch, "TestSchema"); McapWriter.WriteString(sch, "jsonschema");
                    McapWriter.WriteLengthPrefixedBytes(sch, Encoding.UTF8.GetBytes("{}"));

                    var ch = new MemoryStream();
                    McapWriter.WriteU16(ch, 1); McapWriter.WriteU16(ch, 1);
                    McapWriter.WriteString(ch, "/test"); McapWriter.WriteString(ch, "json");
                    McapWriter.WriteStringMap(ch, new Dictionary<string, string>());

                    // Build chunk with one message, compress with LZ4
                    var chunkMs = new MemoryStream();
                    // Message: ch=1 seq=0 log=1000 pub=1000
                    var msgContent = new MemoryStream();
                    McapWriter.WriteU16(msgContent, 1); McapWriter.WriteU32(msgContent, 0);
                    McapWriter.WriteU64(msgContent, 1000); McapWriter.WriteU64(msgContent, 1000);
                    msgContent.WriteByte(42);
                    var msgBytes = msgContent.ToArray();
                    chunkMs.WriteByte(0x05);
                    McapWriter.WriteU64(chunkMs, (ulong)msgBytes.Length);
                    chunkMs.Write(msgBytes, 0, msgBytes.Length);

                    var raw = chunkMs.ToArray();
                    var compressed = McapCompression.Compress("lz4", raw);

                    var chunkOff = (ulong)ms.Position;
                    var chunkData = new MemoryStream();
                    McapWriter.WriteU64(chunkData, 1000); McapWriter.WriteU64(chunkData, 2000);
                    McapWriter.WriteU64(chunkData, (ulong)raw.Length);
                    McapWriter.WriteU32(chunkData, 0);
                    McapWriter.WriteString(chunkData, "lz4");
                    McapWriter.WriteU64(chunkData, (ulong)compressed.Length);
                    chunkData.Write(compressed, 0, compressed.Length);
                    var chunkRecordLength = WriteRecord(ms, 0x06, chunkData);

                    // MessageIndex
                    var mi = new MemoryStream();
                    McapWriter.WriteU16(mi, 1);
                    McapWriter.WriteU32(mi, 16); // 1 entry * 16 bytes
                    McapWriter.WriteU64(mi, 1000); McapWriter.WriteU64(mi, 0);
                    var miStart = (ulong)ms.Position;
                    var messageIndexRecordLength = WriteRecord(ms, 0x07, mi);

                    var de = new MemoryStream(); McapWriter.WriteU32(de, 0);
                    WriteRecord(ms, 0x0F, de);

                    // Summary
                    var sumStart = (ulong)ms.Position;
                    WriteRecord(ms, 0x03, new MemoryStream(sch.ToArray()));
                    WriteRecord(ms, 0x04, new MemoryStream(ch.ToArray()));

                    var stats = new MemoryStream();
                    McapWriter.WriteU64(stats, 1); McapWriter.WriteU16(stats, 1);
                    McapWriter.WriteU32(stats, 1); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU32(stats, 0); McapWriter.WriteU32(stats, 1);
                    McapWriter.WriteU64(stats, 1000); McapWriter.WriteU64(stats, 2000);
                    McapWriter.WriteU32(stats, 10); McapWriter.WriteU16(stats, 1); McapWriter.WriteU64(stats, 1);
                    WriteRecord(ms, 0x0B, stats);

                    var cix = new MemoryStream();
                    McapWriter.WriteU64(cix, 1000); McapWriter.WriteU64(cix, 2000);
                    McapWriter.WriteU64(cix, chunkOff); McapWriter.WriteU64(cix, chunkRecordLength);
                    McapWriter.WriteU32(cix, 10); McapWriter.WriteU16(cix, 1); McapWriter.WriteU64(cix, miStart);
                    McapWriter.WriteU64(cix, messageIndexRecordLength);
                    McapWriter.WriteString(cix, "lz4");
                    McapWriter.WriteU64(cix, (ulong)compressed.Length);
                    McapWriter.WriteU64(cix, (ulong)raw.Length);
                    WriteRecord(ms, 0x08, cix);

                    var ftr = new MemoryStream();
                    McapWriter.WriteU64(ftr, sumStart); McapWriter.WriteU64(ftr, 0); McapWriter.WriteU32(ftr, 0);
                    WriteRecord(ms, 0x02, ftr);
                    ms.Write(McapWriter.Magic, 0, 8);

                    var data = ms.ToArray();
                    var reader = new McapReader(new MemoryStream(data));
                    var summary = reader.ReadSummary();
                    Assert.True(summary.ChunkIndexes.Count == 1, "Compressed MCAP: has 1 ChunkIndex");
                    Assert.True(summary.ChunkIndexes[0].Compression == "lz4", "Compressed MCAP: compression is lz4");
                    Assert.True(summary.ChunkIndexes[0].CompressedSize > 0, "Compressed MCAP: compressed size > 0");

                    // Read chunk records via ReadChunkRecords (decompresses)
                    var ci = summary.ChunkIndexes[0];
                    var uncomp = reader.ReadChunkRecords(ci.ChunkStartOffset, ci.ChunkLength);
                    Assert.True(uncomp != null && uncomp.Length > 0, "Compressed MCAP: chunk decompressed");
                    Assert.Equal(raw.ToArray(), uncomp);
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

        static MemoryStream BuildMinimalHeader(Stream ms)
                {
                    var hdr = new MemoryStream();
                    McapWriter.WriteString(hdr, ""); McapWriter.WriteString(hdr, "test");
                    WriteRecord(ms, 0x01, hdr);
                    return hdr;
                }

        static (MemoryStream schema, MemoryStream channel) BuildSchemaAndChannel(Stream ms, ushort sid, ushort cid, string topic,
                    Dictionary<string, string> channelMeta = null)
                {
                    var sch = new MemoryStream();
                    McapWriter.WriteU16(sch, sid);
                    McapWriter.WriteString(sch, "TestSchema"); McapWriter.WriteString(sch, "jsonschema");
                    McapWriter.WriteLengthPrefixedBytes(sch, Encoding.UTF8.GetBytes("{}"));
                    WriteRecord(ms, 0x03, sch);

                    var ch = new MemoryStream();
                    McapWriter.WriteU16(ch, cid); McapWriter.WriteU16(ch, sid);
                    McapWriter.WriteString(ch, topic); McapWriter.WriteString(ch, "json");
                    McapWriter.WriteStringMap(ch, channelMeta ?? new Dictionary<string, string>());
                    WriteRecord(ms, 0x04, ch);

                    return (sch, ch);
                }
    }
}
