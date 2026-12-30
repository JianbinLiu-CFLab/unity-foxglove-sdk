// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Reusable storage of one outgoing payload.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>
    /// The storage of one outgoing payload. A new array for every message of several MiB
    /// stops Unity's main thread for hundreds of milliseconds, so the storage is used again.
    /// </summary>
    internal sealed class Ros2BridgeSendBuffer : IDisposable
    {
        private readonly ArrayPool<byte> _pool;
        private byte[] _storage;
        private int _released;
        private bool _isInFrame;

        internal Ros2BridgeSendBuffer(ArrayPool<byte> pool) => _pool = pool;

        internal bool IsReleased => Volatile.Read(ref _released) != 0;

        /// <summary>
        /// Creates a pool that keeps at most as many bytes as the queue can hold. In Unity,
        /// <c>ArrayPool.Shared</c> does not keep arrays of several MiB. <c>ArrayPool.Create</c> limits
        /// the number of arrays of each size, but not the memory of all sizes together.
        /// </summary>
        internal static ArrayPool<byte> CreatePool()
            => new Ros2BridgeSendBufferPool(
                checked((int)U2R2ProtocolLimits.Default.MaxPayloadBytes),
                checked((long)U2R2ProtocolLimits.Default.MaxQueuedBytes));

        /// <summary>Returns at least <paramref name="size"/> bytes with old content.</summary>
        internal byte[] Rent(int size) => _storage = _pool.Rent(size);

        /// <summary>Leaves the release to the holder of a frame with this payload.</summary>
        internal Ros2BridgeSendBuffer MoveToFrame()
        {
            _isInFrame = true;
            return this;
        }

        /// <summary>Gives the storage back if no frame has it.</summary>
        public void Dispose()
        {
            if (!_isInFrame)
                Release();
        }

        /// <summary>
        /// Gives the storage back. Only call this if nobody can still read the payload;
        /// without the call the garbage collector takes it. Later calls do nothing.
        /// </summary>
        internal void Release()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0 && _storage != null)
                _pool.Return(_storage);
        }
    }

    /// <summary>
    /// Keeps returned arrays, with their content, up to a number of bytes. Above it, the arrays that
    /// were not used for the longest time go first, so the pool follows messages that change their size.
    /// </summary>
    internal sealed class Ros2BridgeSendBufferPool : ArrayPool<byte>
    {
        private readonly List<byte[]> _idle = new List<byte[]>();
        private readonly int _maximumArrayBytes;
        private readonly long _maximumIdleBytes;
        private long _idleBytes;

        internal Ros2BridgeSendBufferPool(int maximumArrayBytes, long maximumIdleBytes)
        {
            _maximumArrayBytes = maximumArrayBytes;
            _maximumIdleBytes = maximumIdleBytes;
        }

        public override byte[] Rent(int minimumLength)
        {
            if (minimumLength > _maximumArrayBytes)
                return new byte[minimumLength];

            var length = 1;
            while (length < minimumLength)
                length *= 2;
            lock (_idle)
            {
                for (var i = _idle.Count - 1; i >= 0; i--)
                {
                    var array = _idle[i];
                    if (array.Length != length)
                        continue;
                    _idle.RemoveAt(i);
                    _idleBytes -= length;
                    return array;
                }
            }
            return new byte[length];
        }

        public override void Return(byte[] array, bool clearArray = false)
        {
            if (array.Length > _maximumArrayBytes)
                return;

            lock (_idle)
            {
                _idle.Add(array);
                _idleBytes += array.Length;
                var removed = 0;
                while (_idleBytes > _maximumIdleBytes)
                    _idleBytes -= _idle[removed++].Length;
                _idle.RemoveRange(0, removed);
            }
        }
    }
}
