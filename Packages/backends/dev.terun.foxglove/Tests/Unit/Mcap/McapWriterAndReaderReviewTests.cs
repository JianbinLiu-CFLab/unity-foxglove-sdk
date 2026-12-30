// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Behavioral tests for MCAP writer/reader review fixes (non-header start, footer/index nulls,
//          no-op decompression ownership, lazy fallback, single-pass retry, flush/header failure paths,
//          offset overflow, non-seekable guidance, and compressed chunk segment roundtrip).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Covers MCAP reader parsing, writer flush/dispose recovery, compression segments, and streaming dedup.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapWriterAndReaderReviewTests
    {
        /// <summary>Streaming reader rejects non-Header start, decoders reject null/trailing bytes, no-op decompress clones, lazy fallback and single-pass retry hold.</summary>
        [Fact]
        public void ReaderParsingDecompressionOwnershipLazyFallbackAndSinglePassRetryHold()
        {
            using (var badFirst = new MemoryStream())
            {
                using (var writer = new McapWriter(badFirst, leaveOpen: true))
                {
                    writer.WriteMagic();
                    writer.WriteSchema(1, "Bad.First", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                    writer.WriteDataEnd();
                    writer.WriteFooter(0, 0, 0);
                    writer.WriteMagic();
                }
                badFirst.Position = 0;
                using var streaming = new McapStreamingReader(badFirst, leaveOpen: true);
                Assert.Throws<InvalidDataException>(() => streaming.Read());
            }

            Assert.Throws<InvalidDataException>(() => McapRecordDecoder.DecodeFooter(new byte[McapWriter.FooterContentLength + 1]));
            Assert.Throws<ArgumentNullException>(() => McapRecordDecoder.DecodeFooter(null));
            Assert.Throws<ArgumentNullException>(() => McapRecordDecoder.DecodeChunkIndex(null));
            Assert.Throws<ArgumentNullException>(() => McapRecordDecoder.DecodeStatistics(null));
            Assert.Throws<ArgumentNullException>(() => McapRecordDecoder.DecodeMetadataIndex(null));
            Assert.Throws<ArgumentNullException>(() => McapRecordDecoder.DecodeAttachmentIndex(null));

            var original = new byte[] { 1, 2, 3, 4 };
            var decompressed = McapCompression.Decompress(string.Empty, original, original.Length);
            decompressed[0] = 99;
            Assert.NotSame(original, decompressed);
            Assert.Equal((byte)1, original[0]);

            using (var summaryless = CreateSummarylessMessageFile())
            {
                using (var reader = new McapIndexedReader(summaryless, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests))
                {
                    var msg = Assert.Single(reader.EnumerateMessages(new McapReadOptions { AllowLinearFallback = true, Order = McapReadOrder.FileOrder }));
                    Assert.Equal((ushort)1, msg.ChannelId);
                    Assert.Equal("{\"v\":1}", Encoding.UTF8.GetString(msg.Data));
                }
                summaryless.Position = 0;
                using (var strict = new McapIndexedReader(summaryless, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests))
                    Assert.Throws<InvalidOperationException>(() => strict.EnumerateMessages(new McapReadOptions { AllowLinearFallback = false, Order = McapReadOrder.FileOrder }).ToList());
            }

            var attempts = 0;
            var enumerable = new McapSinglePassEnumerable<int>("retryable", () =>
            {
                attempts++;
                if (attempts == 1) throw new IOException("first attempt failed");
                return ((IEnumerable<int>)new[] { 42 }).GetEnumerator();
            });
            Assert.Throws<IOException>(() => enumerable.GetEnumerator());
            using (var enumerator = enumerable.GetEnumerator())
                Assert.True(enumerator.MoveNext() && enumerator.Current == 42);
        }

        /// <summary>Writer recovers from non-public chunk buffer flush failure, surfaces partial write failure, retries dispose flush, and cleans up header failures.</summary>
        [Fact]
        public void WriterFlushFailureRecoveryDisposeRetryHeaderFailureAndSegmentCompressionHold()
        {
            Assert.Equal(McapWriterOptions.DefaultChunkSizeBytes, McapRecorder.DefaultChunkSizeBytes);

            using (var stream = new MemoryStream())
            {
                var recorder = new McapRecorder(stream, null, new McapWriterOptions { UseChunking = true, ChunkSizeBytes = 1024 }, leaveOpen: true);
                recorder.AddChannel(1, "/flush/rec", "json", "", "", "");
                recorder.WriteMessage(1, 100UL, new byte[] { 1, 2, 3 });
                var field = typeof(McapRecorder).GetField("_chunkBuf", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(field);
                var nonPublic = new MemoryStream(new byte[] { 1, 2, 3 }, 0, 3, writable: true, publiclyVisible: false);
                nonPublic.Position = nonPublic.Length;
                field.SetValue(recorder, nonPublic);
                recorder.Close();

                var parsed = McapRecordReader.Parse(stream.ToArray());
                Assert.True(parsed.hasLeadingMagic && parsed.hasTrailingMagic);
                Assert.Contains(parsed.records, r => r.Opcode == McapWriter.OpcodeDataEnd);
                Assert.Contains(parsed.records, r => r.Opcode == McapWriter.OpcodeFooter);
                Assert.DoesNotContain(parsed.records, r => r.Opcode == McapWriter.OpcodeChunk);
            }

            {
                var stream = new FailingStream();
                var recorder = new McapRecorder(stream, null, new McapWriterOptions { UseChunking = true, ChunkSizeBytes = 1024 }, leaveOpen: true);
                recorder.AddChannel(1, "/flush/fail", "json", "", "", "");
                recorder.WriteMessage(1, 100UL, new byte[] { 4, 5, 6 });
                stream.FailWritesAtPosition = stream.Position + 1;
                Assert.Throws<IOException>(recorder.Close);
                Assert.False(HasTrailingMagic(stream.ToArray()));
            }

            {
                var stream = new FailingStream { ThrowOnFlush = true };
                var writer = new McapWriter(stream, leaveOpen: true);
                writer.Dispose();
                writer.Dispose();
                Assert.Equal(2, stream.FlushAttempts);
                Assert.False(stream.Disposed);
            }

            {
                var stream = new FailingStream { ThrowOnWrite = true };
                Assert.Throws<IOException>(() => new McapRecorder(stream, null, new McapWriterOptions { UseChunking = true }, leaveOpen: false));
                Assert.True(stream.Disposed);
            }

            var source = Enumerable.Range(0, 1024).Select(i => (byte)(i * 17)).ToArray();
            var segment = new ArraySegment<byte>(source, 73, 811);
            foreach (var compression in new[] { "lz4", "zstd" })
            {
                var compressed = McapCompression.Compress(compression, segment);
                var compact = new byte[compressed.Count];
                Buffer.BlockCopy(compressed.Array, compressed.Offset, compact, 0, compressed.Count);
                Assert.Equal(source.Skip(segment.Offset).Take(segment.Count), McapCompression.Decompress(compression, compact, segment.Count));
            }
        }

        /// <summary>Reader reevaluates chunk size limits, deduplicates body/summary indexes, rejects overflow offsets, guides non-seekable callers, and reads lz4/zstd.</summary>
        [Fact]
        public void ReaderLimitsStreamingDedupOffsetBoundsNonSeekableGuidanceAndCompressionHold()
        {
            var unindexed = CreateFixture(new McapWriterOptions { UseChunking = true, IndexTypes = McapIndexTypes.None, RepeatSchemas = false, RepeatChannels = false, UseStatistics = false, UseSummaryOffsets = false });
            using (var indexed = new McapIndexedReader(new MemoryStream(unindexed), leaveOpen: false))
            {
                Assert.Equal(3, indexed.ReadMessages(new McapReadOptions { ChunkUncompressedSizeLimit = 0 }).Count);
                Assert.Contains("exceeds limit", Assert.Throws<InvalidDataException>(() => indexed.ReadMessages(new McapReadOptions { ChunkUncompressedSizeLimit = 1 })).Message, StringComparison.OrdinalIgnoreCase);
            }

            var indexedBytes = CreateFixture(
                new McapWriterOptions { UseChunking = false, IndexTypes = McapIndexTypes.All, RepeatSchemas = true, RepeatChannels = true, UseStatistics = true, UseSummaryOffsets = true },
                rec => { rec.WriteMetadata("dedup.meta", "{\"ok\":true}"); rec.AddAttachment("dedup.bin", "application/octet-stream", new byte[] { 1, 2, 3, 4 }, 50); });
            using (var streaming = new McapStreamingReader(new MemoryStream(indexedBytes), leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests))
            {
                var res = streaming.Read();
                Assert.Single(res.Summary.MetadataIndexes);
                Assert.Single(res.Summary.AttachmentIndexes);
                Assert.Single(res.Metadata);
                Assert.Single(res.Attachments);
            }

            using (var stream = new MemoryStream(CreateFixture(new McapWriterOptions { UseChunking = false })))
            {
                var reader = new McapReader(stream);
                Assert.Contains("exceeds seekable range", Assert.Throws<InvalidDataException>(() => reader.ReadChunkRecords(ulong.MaxValue, 0, out _)).Message, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("exceeds seekable range", Assert.Throws<InvalidDataException>(() => reader.ReadAttachmentAt(ulong.MaxValue)).Message, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("exceeds seekable range", Assert.Throws<InvalidDataException>(() => reader.ReadMetadataAt(ulong.MaxValue)).Message, StringComparison.OrdinalIgnoreCase);
            }

            using (var nonSeekable = new NonSeekableReadStream(new MemoryStream(CreateFixture(new McapWriterOptions { UseChunking = false }))))
                Assert.Contains("McapStreamingReader", Assert.Throws<NotSupportedException>(() => new McapReader(nonSeekable).ReadSummary()).Message, StringComparison.OrdinalIgnoreCase);

            foreach (var compression in new[] { "lz4", "zstd" })
            {
                var bytes = CreateFixture(new McapWriterOptions { Compression = compression });
                using var indexed = new McapIndexedReader(new MemoryStream(bytes), leaveOpen: false);
                Assert.Equal(new ulong[] { 10, 20, 30 }, indexed.ReadMessages().Select(m => m.LogTime));
                using var streaming = new McapStreamingReader(new MemoryStream(bytes), leaveOpen: false, McapSequentialReadLimits.UnlimitedForTests);
                Assert.Equal(new ulong[] { 10, 20, 30 }, streaming.Read().Messages.Select(m => m.LogTime));
            }
        }

        private static MemoryStream CreateSummarylessMessageFile()
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "summaryless");
                writer.WriteChannel(1, 0, "/sum/msg", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 0, 1, 1, Encoding.UTF8.GetBytes("{\"v\":1}"));
                writer.WriteDataEnd();
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }
            ms.Position = 0;
            return ms;
        }

        private static byte[] CreateFixture(McapWriterOptions options, Action<McapRecorder> extra = null)
        {
            using var ms = new MemoryStream();
            using (var rec = new McapRecorder(ms, null, options, leaveOpen: true))
            {
                rec.AddChannel(1, "/rev/topic", "json", "Rev.Sample", "jsonschema", "{\"type\":\"object\"}");
                rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"n\":10}"));
                rec.WriteMessage(1, 20, Encoding.UTF8.GetBytes("{\"n\":20}"));
                rec.WriteMessage(1, 30, Encoding.UTF8.GetBytes("{\"n\":30}"));
                extra?.Invoke(rec);
            }
            return ms.ToArray();
        }

        private static bool HasTrailingMagic(byte[] bytes)
        {
            var magic = McapWriter.Magic;
            if (bytes == null || bytes.Length < magic.Length) return false;
            for (var i = 0; i < magic.Length; i++)
                if (bytes[bytes.Length - magic.Length + i] != magic[i]) return false;
            return true;
        }

        private sealed class FailingStream : Stream
        {
            private readonly MemoryStream _inner = new();
            public bool ThrowOnWrite { get; set; }
            public bool ThrowOnFlush { get; set; }
            public long? FailWritesAtPosition { get; set; }
            public bool Disposed { get; private set; }
            public int FlushAttempts { get; private set; }
            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => true;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => _inner.Position = value; }
            public byte[] ToArray() => _inner.ToArray();
            public override void Flush() { FlushAttempts++; if (ThrowOnFlush) throw new IOException("flush fail"); _inner.Flush(); }
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void SetLength(long value) => _inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count)
            {
                if (ThrowOnWrite) throw new IOException("write fail");
                if (FailWritesAtPosition.HasValue && _inner.Position + count > FailWritesAtPosition.Value)
                {
                    var allowed = (int)Math.Max(0, FailWritesAtPosition.Value - _inner.Position);
                    if (allowed > 0) _inner.Write(buffer, offset, allowed);
                    throw new IOException("partial write fail");
                }
                _inner.Write(buffer, offset, count);
            }
            public override void WriteByte(byte value)
            {
                if (ThrowOnWrite) throw new IOException("write fail");
                if (FailWritesAtPosition.HasValue && _inner.Position >= FailWritesAtPosition.Value) throw new IOException("partial write fail");
                _inner.WriteByte(value);
            }
            protected override void Dispose(bool disposing) { Disposed = true; if (disposing) _inner.Dispose(); base.Dispose(disposing); }
        }

        private sealed class NonSeekableReadStream : Stream
        {
            private readonly Stream _inner;
            public NonSeekableReadStream(Stream inner) => _inner = inner;
            public override bool CanRead => true;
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
