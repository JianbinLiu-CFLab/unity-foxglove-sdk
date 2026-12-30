// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Bounded temporary file spool for compressed MCAP history chunks.

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Temporarily spools decompressed chunk bytes on disk so bounded history queries
    /// can materialize winning payloads without retaining multiple chunks in RAM or
    /// decompressing the same chunk twice.
    /// </summary>
    internal sealed class McapHistoryChunkSpool : IDisposable
    {
        private readonly long _maxBytes;
        private readonly Dictionary<int, SpoolChunk> _chunks = new Dictionary<int, SpoolChunk>();
        private string _path;
        private FileStream _stream;
        private long _storedBytes;
        private bool _flushed;
        private bool _disposed;

        internal McapHistoryChunkSpool(long maxBytes)
        {
            _maxBytes = maxBytes;
        }

        internal bool Store(int chunkNumber, byte[] uncompressed)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(McapHistoryChunkSpool));
            if (uncompressed == null)
                throw new ArgumentNullException(nameof(uncompressed));
            if (uncompressed.LongLength > _maxBytes - _storedBytes)
                return false;

            if (_stream == null)
            {
                _path = Path.Combine(
                    Path.GetTempPath(),
                    "foxglove-history-" + Guid.NewGuid().ToString("N") + ".tmp");
                _stream = new FileStream(
                    _path,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.Read,
                    64 * 1024,
                    FileOptions.SequentialScan);
            }

            var offset = _stream.Length;
            _stream.Seek(offset, SeekOrigin.Begin);
            _stream.Write(uncompressed, 0, uncompressed.Length);
            _chunks[chunkNumber] = new SpoolChunk(offset, uncompressed.Length);
            _storedBytes += uncompressed.LongLength;
            _flushed = false;
            return true;
        }

        internal bool TryCopyPayload(
            int chunkNumber,
            int dataOffset,
            int dataLength,
            out byte[] payload)
        {
            payload = null;
            if (_disposed
                || _stream == null
                || dataOffset < 0
                || dataLength < 0
                || !_chunks.TryGetValue(chunkNumber, out var chunk)
                || dataOffset > chunk.Length
                || dataLength > chunk.Length - dataOffset)
                return false;

            if (!_flushed)
            {
                _stream.Flush();
                _flushed = true;
            }

            payload = new byte[dataLength];
            _stream.Seek(chunk.Offset + dataOffset, SeekOrigin.Begin);
            var read = 0;
            while (read < dataLength)
            {
                var count = _stream.Read(payload, read, dataLength - read);
                if (count <= 0)
                {
                    payload = null;
                    return false;
                }
                read += count;
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _stream?.Dispose();
            if (_path == null)
                return;
            try
            {
                File.Delete(_path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private readonly struct SpoolChunk
        {
            internal SpoolChunk(long offset, int length)
            {
                Offset = offset;
                Length = length;
            }

            internal long Offset { get; }
            internal int Length { get; }
        }
    }
}
