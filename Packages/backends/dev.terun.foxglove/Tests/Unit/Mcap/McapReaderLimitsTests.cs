// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: McapReader decompression ownership, streaming dedup, and offset limit tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapReaderLimitsTests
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
