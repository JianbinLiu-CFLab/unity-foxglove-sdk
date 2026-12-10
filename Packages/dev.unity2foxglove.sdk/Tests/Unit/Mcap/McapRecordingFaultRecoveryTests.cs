// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Recorder behavior when chunk flush or finalization writes fail.

using System;
using System.IO;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Leaves recoverable files after partial writes and stays closed after failed finalization.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapRecordingFaultRecoveryTests
    {
        /// <summary>
        /// A partial write of the final chunk is truncated on a seekable stream and replaced by a
        /// trailer that keeps prior channel indexes without misleading statistics.
        /// </summary>
        [Fact]
        public void PartialFinalChunkWriteLeavesARecoverableFileWithoutStatistics()
        {
            using var stream = new McapRecordingFaultStream();
            using (var recorder = new McapRecorder(stream, null, new McapWriterOptions { ChunkSizeBytes = 4096 }, leaveOpen: true))
            {
                recorder.AddChannel(1, "/fault/final-chunk", "json", "Fault.FinalChunk", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"value\":10}"));
                stream.FailOnceAfterWrittenBytes(3);
                recorder.Close();
            }

            Assert.Equal(1, stream.FailureCount);
            var bytes = stream.WrittenBytes();
            Assert.True(StartsAndEndsWithMagic(bytes), "Recovered file must keep the leading and trailing MCAP magic.");
            using var recovered = new MemoryStream(bytes);
            var summary = new McapReader(recovered).ReadSummary();
            var channel = Assert.Single(summary.Channels);
            Assert.Equal("/fault/final-chunk", channel.Topic);
            Assert.Null(summary.Statistics);
            recovered.Position = 0;
            McapStrictValidator.Validate(recovered);
        }

        /// <summary>
        /// When every write past the failed chunk keeps failing, the recorder cannot write a trailer,
        /// surfaces the failure and does not append a trailing magic.
        /// </summary>
        [Fact]
        public void PersistentWriteFailureDuringChunkFlushIsSurfacedWithoutATrailingMagic()
        {
            using var stream = new McapRecordingFaultStream();
            var recorder = new McapRecorder(stream, null, new McapWriterOptions { ChunkSizeBytes = 1024 }, leaveOpen: true);
            recorder.AddChannel(1, "/fault/persistent", "json", "", "", "");
            recorder.WriteMessage(1, 100UL, new byte[] { 4, 5, 6 });

            stream.FailWritesBeyond = stream.Position + 1;

            Assert.ThrowsAny<IOException>(() => recorder.Close());
            Assert.False(EndsWithMagic(stream.WrittenBytes()), "An unrecoverable partial chunk must not look like a finished file.");
        }

        /// <summary>
        /// Partial-chunk recovery truncates only streams that can still seek; once the output stops
        /// seeking, the failure is surfaced and no trailer is written after the partial chunk.
        /// </summary>
        [Fact]
        public void PartialChunkRecoveryIsSkippedWhenTheStreamCanNoLongerSeek()
        {
            using var stream = new McapRecordingFaultStream();
            var recorder = new McapRecorder(stream, null, new McapWriterOptions { ChunkSizeBytes = 1024 }, leaveOpen: true);
            recorder.AddChannel(1, "/fault/unseekable", "json", "", "", "");
            recorder.WriteMessage(1, 100UL, new byte[] { 4, 5, 6 });
            var chunkStart = stream.Position;

            stream.FailOnceAfterWrittenBytes(1);
            stream.Seekable = false;

            Assert.ThrowsAny<IOException>(() => recorder.Close());
            Assert.Equal(chunkStart + 1, stream.Length);
            Assert.False(EndsWithMagic(stream.WrittenBytes()), "A partial chunk on a non-seekable stream must not get a trailer.");
        }

        /// <summary>A close whose finalization writes fail still leaves the recorder terminally closed.</summary>
        [Fact]
        public void FailedFinalizationLeavesTheRecorderTerminallyClosed()
        {
            using var stream = new McapRecordingFaultStream();
            var recorder = new McapRecorder(stream, null, new McapWriterOptions { UseChunking = false }, leaveOpen: true);
            recorder.AddChannel(1, "/fault/finalize", "json", "", "", "");
            recorder.WriteMessage(1, 10UL, new byte[] { 1 });

            stream.FailEveryWrite = true;
            var closeError = Record.Exception(() => recorder.Close());
            stream.FailEveryWrite = false;
            var lengthAfterFailedClose = stream.Length;

            Assert.IsAssignableFrom<IOException>(closeError);
            recorder.WriteMessage(1, 20UL, new byte[] { 2 });
            recorder.Close();
            recorder.Dispose();
            Assert.Equal(lengthAfterFailedClose, stream.Length);
        }

        private static bool StartsAndEndsWithMagic(byte[] bytes)
        {
            var magic = McapWriter.Magic;
            if (bytes.Length < magic.Length * 2)
                return false;
            for (var index = 0; index < magic.Length; index++)
            {
                if (bytes[index] != magic[index])
                    return false;
            }

            return EndsWithMagic(bytes);
        }

        private static bool EndsWithMagic(byte[] bytes)
        {
            var magic = McapWriter.Magic;
            if (bytes.Length < magic.Length)
                return false;
            for (var index = 0; index < magic.Length; index++)
            {
                if (bytes[bytes.Length - magic.Length + index] != magic[index])
                    return false;
            }

            return true;
        }
    }

    /// <summary>In-memory output that fails one write after a byte budget, every write past a position, or every write while armed.</summary>
    internal sealed class McapRecordingFaultStream : Stream
    {
        private readonly MemoryStream _inner = new MemoryStream();
        private long _remainingBeforeFailure = -1;

        public int FailureCount { get; private set; }

        public bool FailEveryWrite { get; set; }

        public long? FailWritesBeyond { get; set; }

        public bool Seekable { get; set; } = true;

        public override bool CanRead => Seekable;
        public override bool CanSeek => Seekable;
        public override bool CanWrite => true;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set
            {
                if (!Seekable)
                    throw new NotSupportedException();
                _inner.Position = value;
            }
        }

        public void FailOnceAfterWrittenBytes(long byteCount)
        {
            _remainingBeforeFailure = byteCount;
        }

        public byte[] WrittenBytes() => _inner.ToArray();

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!Seekable)
                throw new NotSupportedException();
            return _inner.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            if (!Seekable)
                throw new NotSupportedException();
            return _inner.Seek(offset, origin);
        }

        public override void SetLength(long value)
        {
            if (!Seekable)
                throw new NotSupportedException();
            _inner.SetLength(value);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (FailEveryWrite)
            {
                FailureCount++;
                throw new IOException("Injected MCAP write failure.");
            }

            if (FailWritesBeyond.HasValue && _inner.Position + count > FailWritesBeyond.Value)
            {
                var allowed = (int)Math.Max(0, FailWritesBeyond.Value - _inner.Position);
                if (allowed > 0)
                    _inner.Write(buffer, offset, allowed);
                FailureCount++;
                throw new IOException("Injected persistent MCAP write failure.");
            }

            if (_remainingBeforeFailure >= 0 && count > _remainingBeforeFailure)
            {
                var writable = (int)_remainingBeforeFailure;
                if (writable > 0)
                    _inner.Write(buffer, offset, writable);
                _remainingBeforeFailure = -1;
                FailureCount++;
                throw new IOException("Injected partial MCAP write failure.");
            }

            if (_remainingBeforeFailure >= 0)
                _remainingBeforeFailure -= count;
            _inner.Write(buffer, offset, count);
        }

        public override void WriteByte(byte value) => Write(new[] { value }, 0, 1);
    }
}
