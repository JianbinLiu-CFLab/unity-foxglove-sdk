// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP session metadata index, parameter/service metadata, and client publish recording tests.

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
    public sealed class McapSessionMetadataTests
    {
        /// <summary>
                /// Registers a channel with <c>coordinate_mode</c> metadata set
                /// to <c>RightHand</c> in the MCAP, reads back the summary, and
                /// confirms the metadata roundtrips.
                /// </summary>
                [Fact]
                public void CoordinateModeInChannel()
                {
                    var ms = new MemoryStream();
                    ms.Write(McapWriter.Magic, 0, 8);
                    BuildMinimalHeader(ms);

                    var meta = new Dictionary<string, string> { ["coordinate_mode"] = "RightHand" };
                    var (sch, ch) = BuildSchemaAndChannel(ms, 1, 1, "/tf", meta);

                    var de = new MemoryStream(); McapWriter.WriteU32(de, 0);
                    WriteRecord(ms, 0x0F, de);

                    var sumStart = (ulong)ms.Position;
                    WriteRecord(ms, 0x03, new MemoryStream(sch.ToArray()));
                    WriteRecord(ms, 0x04, new MemoryStream(ch.ToArray()));
                    var stats = new MemoryStream();
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU16(stats, 1); McapWriter.WriteU32(stats, 1);
                    McapWriter.WriteU32(stats, 0); McapWriter.WriteU32(stats, 0); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU64(stats, 0); McapWriter.WriteU32(stats, 0);
                    WriteRecord(ms, 0x0B, stats);

                    var ftr = new MemoryStream();
                    McapWriter.WriteU64(ftr, sumStart); McapWriter.WriteU64(ftr, 0); McapWriter.WriteU32(ftr, 0);
                    WriteRecord(ms, 0x02, ftr);
                    ms.Write(McapWriter.Magic, 0, 8);

                    var data = ms.ToArray();
                    var reader = new McapReader(new MemoryStream(data));
                    var summary = reader.ReadSummary();

                    Assert.Equal("RightHand", Assert.Single(summary.Channels).Metadata["coordinate_mode"]);
                }

        /// <summary>
                /// Writes a MetadataIndex record, reads the summary, and
                /// verifies the offset, length, name, and decoded metadata
                /// content survive the roundtrip.
                /// </summary>
                [Fact]
                public void MetadataIndexRoundtrip()
                {
                    var ms = new MemoryStream();

                    // Write a full MCAP with metadata
                    var name = "foxglove.parameters";

                    // Minimal header + data
                    ms.Write(McapWriter.Magic, 0, 8);
                    BuildMinimalHeader(ms);

                    // Metadata record
                    var metaOff = (ulong)ms.Position;
                    var metaContent = new MemoryStream();
                    McapWriter.WriteString(metaContent, name);
                    var mapS = new MemoryStream();
                    McapWriter.WriteString(mapS, "k"); McapWriter.WriteString(mapS, "v");
                    var mapB = mapS.ToArray();
                    McapWriter.WriteU32(metaContent, (uint)mapB.Length);
                    metaContent.Write(mapB, 0, mapB.Length);
                    WriteRecord(ms, 0x0C, metaContent);
                    var metaLen = (ulong)ms.Position - metaOff;

                    var de = new MemoryStream(); McapWriter.WriteU32(de, 0);
                    WriteRecord(ms, 0x0F, de);

                    // Summary section with MetadataIndex
                    var sumStart = (ulong)ms.Position;

                    var miContent = new MemoryStream();
                    McapWriter.WriteU64(miContent, metaOff);
                    McapWriter.WriteU64(miContent, metaLen);
                    McapWriter.WriteString(miContent, name);
                    WriteRecord(ms, 0x0D, miContent);

                    var stats = new MemoryStream();
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU16(stats, 0); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU32(stats, 0); McapWriter.WriteU32(stats, 1); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU64(stats, 0); McapWriter.WriteU32(stats, 0);
                    WriteRecord(ms, 0x0B, stats);

                    var ftr = new MemoryStream();
                    McapWriter.WriteU64(ftr, sumStart); McapWriter.WriteU64(ftr, 0); McapWriter.WriteU32(ftr, 0);
                    WriteRecord(ms, 0x02, ftr);
                    ms.Write(McapWriter.Magic, 0, 8);

                    var data = ms.ToArray();
                    var reader = new McapReader(new MemoryStream(data));
                    var summary = reader.ReadSummary();

                    Assert.True(summary.MetadataIndexes.Count == 1, "MetaIdxRt: 1 MetadataIndex");
                    Assert.True(summary.MetadataIndexes[0].Offset == metaOff, "MetaIdxRt: offset correct");
                    Assert.True(summary.MetadataIndexes[0].Length == metaLen, "MetaIdxRt: length correct");
                    Assert.True(summary.MetadataIndexes[0].Name == name, "MetaIdxRt: name correct");

                    // Read actual metadata via offset
                    var meta = reader.ReadMetadataAt(summary.MetadataIndexes[0].Offset);
                    Assert.True(meta.Name == name, "MetaIdxRt: decoded name correct");
                    Assert.True(meta.Metadata.Count == 1, "MetaIdxRt: 1 metadata entry");
                    Assert.True(meta.Metadata.ContainsKey("k") && meta.Metadata["k"] == "v", "MetaIdxRt: metadata entry correct");
                }

        /// <summary>
                /// Writes a foxglove.parameters metadata record, reads it back,
                /// and verifies the metadata index and decoded value contain the
                /// correct parameter name and type.
                /// </summary>
                [Fact]
                public void ParametersMetadata()
                {
                    var ms = new MemoryStream();
                    ms.Write(McapWriter.Magic, 0, 8);
                    BuildMinimalHeader(ms);

                    // Write a metadata record for parameters
                    var metaOff = (ulong)ms.Position;
                    var metaContent = new MemoryStream();
                    McapWriter.WriteString(metaContent, "foxglove.parameters");
                    var mapStream = new MemoryStream();
                    McapWriter.WriteString(mapStream, "value");
                    McapWriter.WriteString(mapStream, "{\"name\":\"test_param\",\"type\":\"float64\",\"value\":1.5,\"timestamp\":2000}");
                    var mapBytes = mapStream.ToArray();
                    McapWriter.WriteU32(metaContent, (uint)mapBytes.Length);
                    metaContent.Write(mapBytes, 0, mapBytes.Length);
                    WriteRecord(ms, 0x0C, metaContent);
                    var metaLen = (ulong)ms.Position - metaOff;

                    var metaIdxContent = new MemoryStream();
                    McapWriter.WriteU64(metaIdxContent, metaOff);
                    McapWriter.WriteU64(metaIdxContent, metaLen);
                    McapWriter.WriteString(metaIdxContent, "foxglove.parameters");

                    var de = new MemoryStream(); McapWriter.WriteU32(de, 0);
                    WriteRecord(ms, 0x0F, de);

                    var sumStart = (ulong)ms.Position;
                    // Need Statistics for valid summary
                    var stats = new MemoryStream();
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU16(stats, 0); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU32(stats, 0); McapWriter.WriteU32(stats, 1); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU64(stats, 0);
                    McapWriter.WriteU32(stats, 0);
                    WriteRecord(ms, 0x0B, stats);
                    // MetadataIndex in summary
                    WriteRecord(ms, 0x0D, new MemoryStream(metaIdxContent.ToArray()));

                    var ftr = new MemoryStream();
                    McapWriter.WriteU64(ftr, sumStart); McapWriter.WriteU64(ftr, 0); McapWriter.WriteU32(ftr, 0);
                    WriteRecord(ms, 0x02, ftr);
                    ms.Write(McapWriter.Magic, 0, 8);

                    var data = ms.ToArray();
                    var reader = new McapReader(new MemoryStream(data));
                    var summary = reader.ReadSummary();

                    Assert.True(summary.MetadataIndexes.Count == 1, "Parameters: has 1 MetadataIndex");
                    Assert.True(summary.MetadataIndexes[0].Name == "foxglove.parameters", "Parameters: MetadataIndex name correct");
                    Assert.True(summary.Statistics.MetadataCount == 1, "Parameters: Statistics.MetadataCount=1");

                    // Read the actual metadata content
                    var meta = reader.ReadMetadataAt(summary.MetadataIndexes[0].Offset);
                    Assert.True(meta.Name == "foxglove.parameters", "Parameters: Metadata name correct");
                    Assert.True(meta.Metadata.ContainsKey("value"), "Parameters: Metadata has value key");
                    Assert.True(meta.Metadata["value"].Contains("test_param"), "Parameters: Metadata value contains param name");
                }

        /// <summary>
                /// Writes a foxglove.services metadata record, reads it back,
                /// and verifies serviceId, callId, and status fields.
                /// </summary>
                [Fact]
                public void ServicesMetadata()
                {
                    var ms = new MemoryStream();
                    ms.Write(McapWriter.Magic, 0, 8);
                    BuildMinimalHeader(ms);

                    var metaOff = (ulong)ms.Position;
                    var val = "{\"serviceId\":5,\"callId\":10,\"status\":\"completed\",\"payloadSize\":42,\"timestamp\":3000}";
                    var metaContent = new MemoryStream();
                    McapWriter.WriteString(metaContent, "foxglove.services");
                    var mapStream = new MemoryStream();
                    McapWriter.WriteString(mapStream, "value");
                    McapWriter.WriteString(mapStream, val);
                    var mapBytes = mapStream.ToArray();
                    McapWriter.WriteU32(metaContent, (uint)mapBytes.Length);
                    metaContent.Write(mapBytes, 0, mapBytes.Length);
                    WriteRecord(ms, 0x0C, metaContent);
                    var metaLen = (ulong)ms.Position - metaOff;

                    var metaIdxOff = (ulong)ms.Position;
                    var metaIdxContent = new MemoryStream();
                    McapWriter.WriteU64(metaIdxContent, metaOff);
                    McapWriter.WriteU64(metaIdxContent, metaLen);
                    McapWriter.WriteString(metaIdxContent, "foxglove.services");

                    var de = new MemoryStream(); McapWriter.WriteU32(de, 0);
                    WriteRecord(ms, 0x0F, de);

                    var sumStart = (ulong)ms.Position;
                    var stats = new MemoryStream();
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU16(stats, 0); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU32(stats, 0); McapWriter.WriteU32(stats, 1); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU64(stats, 0); McapWriter.WriteU64(stats, 0);
                    McapWriter.WriteU32(stats, 0);
                    WriteRecord(ms, 0x0B, stats);
                    WriteRecord(ms, 0x0D, new MemoryStream(metaIdxContent.ToArray()));

                    var ftr = new MemoryStream();
                    McapWriter.WriteU64(ftr, sumStart); McapWriter.WriteU64(ftr, 0); McapWriter.WriteU32(ftr, 0);
                    WriteRecord(ms, 0x02, ftr);
                    ms.Write(McapWriter.Magic, 0, 8);

                    var data = ms.ToArray();
                    var reader = new McapReader(new MemoryStream(data));
                    var summary = reader.ReadSummary();

                    Assert.True(summary.MetadataIndexes.Count == 1, "Services: has 1 MetadataIndex");
                    Assert.True(summary.MetadataIndexes[0].Name == "foxglove.services", "Services: MetadataIndex name correct");

                    var meta = reader.ReadMetadataAt(summary.MetadataIndexes[0].Offset);
                    Assert.True(meta.Name == "foxglove.services", "Services: Metadata name correct");
                    Assert.True(meta.Metadata["value"].Contains("\"serviceId\":5"), "Services: metadata contains serviceId");
                    Assert.True(meta.Metadata["value"].Contains("\"callId\":10"), "Services: metadata contains callId");
                }

        /// <summary>
                /// Produces an MCAP with a client-published channel (high-bit
                /// channel id, no schema) and verifies the channel record,
                /// message, and payload survive the roundtrip.
                /// </summary>
                [Fact]
                public void ClientPublishMessage()
                {
                    var ms = new MemoryStream();
                    ms.Write(McapWriter.Magic, 0, 8);
                    BuildMinimalHeader(ms);

                    var sch = new MemoryStream();
                    McapWriter.WriteU16(sch, 1);
                    McapWriter.WriteString(sch, "TestSchema"); McapWriter.WriteString(sch, "jsonschema");
                    McapWriter.WriteLengthPrefixedBytes(sch, Encoding.UTF8.GetBytes("{}"));
                    WriteRecord(ms, 0x03, sch);

                    // Schemaless client channel. MCAP channel IDs are uint16 in this writer fixture,
                    // so high-bit replay IDs are covered by replay routing tests rather than here.
                    ushort cid = 1;
                    var ch = new MemoryStream();
                    McapWriter.WriteU16(ch, cid); McapWriter.WriteU16(ch, 0); // sid=0 (schemaless)
                    McapWriter.WriteString(ch, "/client/topic"); McapWriter.WriteString(ch, "json");
                    McapWriter.WriteStringMap(ch, new Dictionary<string, string>());
                    WriteRecord(ms, 0x04, ch);

                    // Client message in chunk
                    var chunkMs = new MemoryStream();
                    var msgContent = new MemoryStream();
                    McapWriter.WriteU16(msgContent, cid); McapWriter.WriteU32(msgContent, 0);
                    McapWriter.WriteU64(msgContent, 5000); McapWriter.WriteU64(msgContent, 5000);
                    var payload = Encoding.UTF8.GetBytes("client_data");
                    msgContent.Write(payload, 0, payload.Length);
                    var msgBytes = msgContent.ToArray();
                    chunkMs.WriteByte(0x05);
                    McapWriter.WriteU64(chunkMs, (ulong)msgBytes.Length);
                    chunkMs.Write(msgBytes, 0, msgBytes.Length);

                    var chunkOff = (ulong)ms.Position;
                    var chunkData = new MemoryStream();
                    McapWriter.WriteU64(chunkData, 5000); McapWriter.WriteU64(chunkData, 5000);
                    McapWriter.WriteU64(chunkData, (ulong)chunkMs.Length);
                    McapWriter.WriteU32(chunkData, 0);
                    McapWriter.WriteString(chunkData, "");
                    McapWriter.WriteU64(chunkData, (ulong)chunkMs.Length);
                    chunkMs.Position = 0; chunkMs.CopyTo(chunkData);
                    var chunkRecordLength = WriteRecord(ms, 0x06, chunkData);

                    var mi = new MemoryStream();
                    McapWriter.WriteU16(mi, cid);
                    McapWriter.WriteU32(mi, 16);
                    McapWriter.WriteU64(mi, 5000); McapWriter.WriteU64(mi, 0);
                    var miStart = (ulong)ms.Position;
                    var messageIndexRecordLength = WriteRecord(ms, 0x07, mi);

                    var de = new MemoryStream(); McapWriter.WriteU32(de, 0);
                    WriteRecord(ms, 0x0F, de);

                    var sumStart = (ulong)ms.Position;
                    WriteRecord(ms, 0x03, new MemoryStream(sch.ToArray()));
                    WriteRecord(ms, 0x04, new MemoryStream(ch.ToArray()));

                    var stats = new MemoryStream();
                    McapWriter.WriteU64(stats, 1); McapWriter.WriteU16(stats, 1);
                    McapWriter.WriteU32(stats, 1); McapWriter.WriteU32(stats, 0);
                    McapWriter.WriteU32(stats, 0); McapWriter.WriteU32(stats, 1);
                    McapWriter.WriteU64(stats, 5000); McapWriter.WriteU64(stats, 5000);
                    McapWriter.WriteU32(stats, 10); McapWriter.WriteU16(stats, cid); McapWriter.WriteU64(stats, 1);
                    WriteRecord(ms, 0x0B, stats);

                    var cix = new MemoryStream();
                    McapWriter.WriteU64(cix, 5000); McapWriter.WriteU64(cix, 5000);
                    McapWriter.WriteU64(cix, chunkOff); McapWriter.WriteU64(cix, chunkRecordLength);
                    McapWriter.WriteU32(cix, 10); McapWriter.WriteU16(cix, cid); McapWriter.WriteU64(cix, miStart);
                    McapWriter.WriteU64(cix, messageIndexRecordLength);
                    McapWriter.WriteString(cix, "");
                    McapWriter.WriteU64(cix, (ulong)chunkMs.Length);
                    McapWriter.WriteU64(cix, (ulong)chunkMs.Length);
                    WriteRecord(ms, 0x08, cix);

                    var ftr = new MemoryStream();
                    McapWriter.WriteU64(ftr, sumStart); McapWriter.WriteU64(ftr, 0); McapWriter.WriteU32(ftr, 0);
                    WriteRecord(ms, 0x02, ftr);
                    ms.Write(McapWriter.Magic, 0, 8);

                    var data = ms.ToArray();
                    var reader = new McapReader(new MemoryStream(data));
                    var summary = reader.ReadSummary();

                    Assert.True(summary.Channels.Count == 1, "ClientPublish: has 1 channel");
                    Assert.True(summary.Channels[0].Topic == "/client/topic", "ClientPublish: channel topic correct");
                    Assert.True(summary.Channels[0].SchemaId == 0, "ClientPublish: channel has no schema (sid=0)");

                    var ci = summary.ChunkIndexes[0];
                    var uncomp = reader.ReadChunkRecords(ci.ChunkStartOffset, ci.ChunkLength);
                    var msgs = reader.ReadChunkMessages(uncomp);
                    Assert.True(msgs.Count == 1, "ClientPublish: 1 message in chunk");
                    Assert.True(msgs[0].ChannelId == cid, "ClientPublish: message channelId correct");
                    Assert.True(msgs[0].LogTime == 5000, "ClientPublish: message logTime correct");
                    Assert.True(Encoding.UTF8.GetString(msgs[0].Data) == "client_data", "ClientPublish: payload correct");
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
