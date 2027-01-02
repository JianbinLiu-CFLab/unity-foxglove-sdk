// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Simulated disk-full stream wrappers for deterministic MCAP storage fault testing.

using System.IO;

namespace Terun.Recorder.Tests
{
    internal sealed class DiskFullAfterBytesStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _limitBytes;
        private long _written;

        public DiskFullAfterBytesStream(Stream inner, long limitBytes)
        {
            _inner = inner;
            _limitBytes = limitBytes;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_written + count > _limitBytes)
                throw new IOException("No space left on device (simulated).");
            _inner.Write(buffer, offset, count);
            _written += count;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class DiskFullSingleWriteLimitStream : Stream
    {
        private readonly Stream _inner;
        private readonly int _maxSingleWriteBytes;

        public DiskFullSingleWriteLimitStream(Stream inner, int maxSingleWriteBytes)
        {
            _inner = inner;
            _maxSingleWriteBytes = maxSingleWriteBytes;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > _maxSingleWriteBytes)
                throw new IOException("No space left on device during chunk flush (simulated).");
            _inner.Write(buffer, offset, count);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
