// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class MsgPackRawChannelTests
    {
        /// <summary>MsgPack encoding enums, policy fallback, schemaless MCAP channel round-trip, and advertise JSON shape stay stable.</summary>
        [Fact]
        public void MsgPackRawChannelPolicyMcapRoundTripAndAdvertiseShapeHold()
        {
            Assert.Equal(0, (int)GlobalEncoding.Json);
            Assert.Equal(1, (int)GlobalEncoding.Protobuf);
            Assert.Equal(3, (int)GlobalEncoding.MsgPack);
            Assert.Equal(4, (int)PublisherEncodingOverride.MsgPack);
            Assert.Equal(4, (int)PublisherEffectiveEncoding.MsgPack);
            Assert.Equal("MsgPack", PublisherEncodingPolicy.ToDisplayEncoding(PublisherEffectiveEncoding.MsgPack));
            Assert.Equal("msgpack", PublisherEncodingPolicy.ToProtocolEncoding(PublisherEffectiveEncoding.MsgPack));
            Assert.Equal("", PublisherEncodingPolicy.ToSchemaEncoding(PublisherEffectiveEncoding.MsgPack));

            var fallback = PublisherEncodingPolicy.Resolve(GlobalEncoding.Protobuf, allowPublisherOverride: false, PublisherEncodingOverride.UseManager, supportsJson: true, supportsProtobuf: false, supportsMsgPack: true);
            Assert.Equal(PublisherEffectiveEncoding.MsgPack, fallback.Effective);
            Assert.True(fallback.FellBack);

            var payload = new byte[] { 0x81, 0xa1, 0x78, 0x2a };
            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms))
            {
                recorder.AddChannel(1, "/custom/msgpack", "msgpack", "", "", "");
                recorder.WriteMessage(1, 1000, payload);
                recorder.Close();
            }
            ms.Position = 0;
            var reader = new McapReader(ms);
            var summary = reader.ReadSummary();
            Assert.Empty(summary.Schemas);
            Assert.Equal((ushort)0, Assert.Single(summary.Channels).SchemaId);
            Assert.Equal("msgpack", summary.Channels[0].MessageEncoding);
            var chunk = summary.ChunkIndexes[0];
            var records = reader.ReadChunkRecords(chunk.ChunkStartOffset, chunk.ChunkLength, out var crcValid);
            Assert.True(crcValid);
            Assert.Equal(payload, Assert.Single(reader.ReadChunkMessages(records)).Data);

            var advertise = new Advertise();
            advertise.Channels.Add(new AdvertiseChannel { Id = 1, Topic = "/custom/msgpack", Encoding = "msgpack", SchemaName = "", Schema = "" });
            var json = JsonConvert.SerializeObject(advertise);
            Assert.Contains("\"encoding\":\"msgpack\"", json, StringComparison.Ordinal);
            Assert.Contains("\"schemaName\":\"\"", json, StringComparison.Ordinal);
            Assert.Contains("\"schema\":\"\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("schemaEncoding", json, StringComparison.Ordinal);
        }
    }
}
