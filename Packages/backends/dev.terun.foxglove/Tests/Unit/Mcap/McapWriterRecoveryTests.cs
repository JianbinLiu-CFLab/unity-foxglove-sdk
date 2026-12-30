// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: McapWriter flush failure recovery, dispose retry, and segment compression tests.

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
    public sealed class McapWriterRecoveryTests
    {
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
    }
}
