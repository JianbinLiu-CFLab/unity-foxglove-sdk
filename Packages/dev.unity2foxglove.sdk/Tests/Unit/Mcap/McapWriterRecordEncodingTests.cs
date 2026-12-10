// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Record encoding, channel identity, compression ownership and CRC contracts of the MCAP writer.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;
using ZstdSharp;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Encodes MCAP records, channels and compressed chunks with stable, owned results.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapWriterRecordEncodingTests
    {
        /// <summary>Output and input channels each keep their own direction in the durable summary.</summary>
        [Fact]
        public void DirectionalChannelMetadataRoundtripsForOutputAndInputChannels()
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, leaveOpen: true))
            {
                recorder.AddChannel(1, "/encoding/output", "json", "", "", "");
                recorder.WriteClientMessage(7, 1, 10, new byte[] { 1 }, "/encoding/input");
                recorder.Close();
            }

            stream.Position = 0;
            using var reader = new McapReader(stream);
            var channels = reader.ReadSummary().Channels;
            var output = channels.Single(channel => channel.Topic == "/encoding/output");
            var input = channels.Single(channel => channel.Topic == "/encoding/input");
            Assert.Equal("output", output.Metadata[McapRecorder.DataDirectionMetadataKey]);
            Assert.Equal("input", input.Metadata[McapRecorder.DataDirectionMetadataKey]);
        }

        /// <summary>A channel written with null metadata encodes an empty map.</summary>
        [Fact]
        public void ChannelWithNullMetadataEncodesAnEmptyMap()
        {
            var content = EncodeSingleRecord(writer => writer.WriteChannel(3, 0, "/encoding/null-meta", "json", null));

            var channel = McapRecordDecoder.DecodeChannel(content);

            Assert.Equal("/encoding/null-meta", channel.Topic);
            Assert.Empty(channel.Metadata);
            Assert.Equal(new byte[4], content.Skip(content.Length - 4).ToArray());
        }

        /// <summary>String maps are encoded in ordinal key order whatever the insertion order.</summary>
        [Fact]
        public void StringMapsAreEncodedInOrdinalKeyOrder()
        {
            var meta = new Dictionary<string, string> { ["c"] = "3", ["B"] = "2", ["a"] = "1" };

            var channel = McapRecordDecoder.DecodeChannel(
                EncodeSingleRecord(writer => writer.WriteChannel(4, 0, "/encoding/map", "json", meta)));

            Assert.Equal(new[] { "B", "a", "c" }, channel.Metadata.Keys.ToArray());
            Assert.Equal(new[] { "2", "1", "3" }, channel.Metadata.Values.ToArray());
        }

        /// <summary>A second channel with an existing server id is ignored; later messages keep the first mapping.</summary>
        [Fact]
        public void DuplicateServerChannelIdKeepsTheOriginalChannel()
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, leaveOpen: true))
            {
                recorder.AddChannel(1, "/encoding/first", "json", "Encoding.First", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"value\":\"first\"}"));
                recorder.AddChannel(1, "/encoding/second", "json", "Encoding.Second", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 20, Encoding.UTF8.GetBytes("{\"value\":\"still-first\"}"));
                recorder.Close();
            }

            stream.Position = 0;
            var summary = new McapReader(stream).ReadSummary();
            var channel = Assert.Single(summary.Channels);
            Assert.Equal("/encoding/first", channel.Topic);
            stream.Position = 0;
            using var indexed = new McapIndexedReader(stream, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests);
            var messages = indexed.ReadMessages();
            Assert.Equal(2, messages.Count);
            Assert.All(messages, message => Assert.Equal(channel.Id, message.ChannelId));
        }

        /// <summary>The raw record writer rejects reserved opcodes and accepts private ones.</summary>
        [Fact]
        public void RawRecordWriterRejectsReservedOpcodesAndAcceptsPrivateOnes()
        {
            using var stream = new MemoryStream();
            using var writer = new McapWriter(stream, leaveOpen: true);

            Assert.Throws<ArgumentOutOfRangeException>(() => writer.WriteRecord(0x10, Array.Empty<byte>()));
            Assert.Equal(0, stream.Length);
            writer.WriteRecord(0x80, new byte[] { 1, 2, 3 });
            Assert.Equal(McapWriter.RecordHeaderLength + 3, stream.Length);
        }

        /// <summary>LZ4 compression without a caller buffer returns an owned, compact segment that survives GC.</summary>
        [Fact]
        public void Lz4CompressionReturnsAnOwnedCompactSegment()
        {
            var payload = Encoding.UTF8.GetBytes(string.Join("|", Enumerable.Range(0, 256).Select(i => "encoding-" + i)));

            var compressed = McapCompression.Compress("lz4", new ArraySegment<byte>(payload));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var restored = McapCompression.Decompress("lz4", compressed, payload.Length, maxOutputBytes: payload.Length);

            Assert.NotNull(compressed.Array);
            Assert.Equal(0, compressed.Offset);
            Assert.Equal(compressed.Array.Length, compressed.Count);
            Assert.Equal(payload, restored);
        }

        /// <summary>Every codec compresses a segment that starts past the array origin without touching other bytes.</summary>
        [Theory]
        [InlineData("")]
        [InlineData("lz4")]
        [InlineData("zstd")]
        public void CompressionPreservesANonZeroOffsetSegment(string compression)
        {
            var backing = Enumerable.Range(0, 600).Select(i => (byte)(i * 7)).ToArray();
            var segment = new ArraySegment<byte>(backing, 50, 500);

            var compressed = McapCompression.Compress(compression, segment);
            var restored = McapCompression.Decompress(compression, compressed, segment.Count, maxOutputBytes: segment.Count);

            Assert.Equal(segment.ToArray(), restored);
        }

        /// <summary>Caller-owned zstd state writes into the caller's buffer when it is large enough.</summary>
        [Fact]
        public void CallerOwnedZstdStateReusesTheCallerBuffer()
        {
            var payload = Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray();
            using var compressor = new Compressor();
            byte[] output = null;

            var first = McapCompression.Compress("zstd", new ArraySegment<byte>(payload), default, null, compressor, ref output);
            var firstBuffer = output;
            var second = McapCompression.Compress("zstd", new ArraySegment<byte>(payload), default, null, compressor, ref output);

            Assert.NotNull(firstBuffer);
            Assert.Same(firstBuffer, first.Array);
            Assert.Same(firstBuffer, output);
            Assert.Same(firstBuffer, second.Array);
            Assert.Equal(payload, McapCompression.Decompress("zstd", second, payload.Length, maxOutputBytes: payload.Length));
        }

        /// <summary>Caller-owned zstd state replaces a buffer that is too small for the compression bound.</summary>
        [Fact]
        public void CallerOwnedZstdStateReplacesATooSmallBuffer()
        {
            var payload = Enumerable.Range(0, 4096).Select(i => (byte)(i % 13)).ToArray();
            using var compressor = new Compressor();
            var tooSmall = new byte[8];
            var output = tooSmall;

            var compressed = McapCompression.Compress("zstd", new ArraySegment<byte>(payload), default, null, compressor, ref output);

            Assert.NotSame(tooSmall, output);
            Assert.Same(output, compressed.Array);
            Assert.Equal(payload, McapCompression.Decompress("zstd", compressed, payload.Length, maxOutputBytes: payload.Length));
        }

        /// <summary>The byte-array little-endian helpers write the same bytes as the stream helpers.</summary>
        [Fact]
        public void ByteArrayLittleEndianHelpersMatchTheStreamEncoding()
        {
            using var stream = new MemoryStream();
            McapWriter.WriteU16(stream, 0xA1B2);
            McapWriter.WriteU32(stream, 0xC3D4E5F6u);
            McapWriter.WriteU64(stream, 0x0102030405060708UL);
            var buffer = new byte[1 + 2 + 4 + 8];

            McapWriter.WriteU16(buffer, 1, 0xA1B2);
            McapWriter.WriteU32(buffer, 3, 0xC3D4E5F6u);
            McapWriter.WriteU64(buffer, 7, 0x0102030405060708UL);

            Assert.Equal(0, buffer[0]);
            Assert.Equal(stream.ToArray(), buffer.Skip(1).ToArray());
        }

        /// <summary>CRC32 matches a bytewise reference for every length, offset and split of the input.</summary>
        [Fact]
        public void Crc32MatchesTheBytewiseReferenceForUnalignedAndSplitInput()
        {
            Assert.Equal(0xCBF43926u, Crc32Helper.Compute(Encoding.ASCII.GetBytes("123456789")));
            var data = Enumerable.Range(0, 80).Select(i => (byte)(i * 37 + 11)).ToArray();
            for (var offset = 0; offset < 8; offset++)
            {
                for (var length = 0; offset + length <= data.Length; length++)
                {
                    var span = new ReadOnlySpan<byte>(data, offset, length);
                    var expected = BitwiseCrc32Reference(span);
                    Assert.Equal(expected, Crc32Helper.Compute(span));
                    var split = length / 3;
                    var crc = Crc32Helper.Update(Crc32Helper.Initialize(), span.Slice(0, split));
                    crc = Crc32Helper.Update(crc, span.Slice(split));
                    Assert.Equal(expected, Crc32Helper.Finalize(crc));
                }
            }
        }

        private static uint BitwiseCrc32Reference(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var value in data)
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static byte[] EncodeSingleRecord(Action<McapWriter> write)
        {
            using var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
                write(writer);

            return stream.ToArray().Skip(McapWriter.RecordHeaderLength).ToArray();
        }
    }
}
