// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Reusable storage of one outgoing payload.

using System.Buffers;
using System.Threading;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>
    /// The storage of one outgoing payload. A new array for every message of several MiB
    /// stops Unity's main thread for hundreds of milliseconds, so the storage is used again.
    /// </summary>
    internal sealed class Ros2BridgeSendBuffer
    {
        private readonly ArrayPool<byte> _pool;
        private byte[] _storage;
        private int _released;

        internal Ros2BridgeSendBuffer(ArrayPool<byte> pool) => _pool = pool;

        internal bool IsReleased => Volatile.Read(ref _released) != 0;

        /// <summary>
        /// Creates a pool for all payloads that the queue can hold. It only keeps what was in use at
        /// the same time. In Unity, <c>ArrayPool.Shared</c> does not keep arrays of several MiB.
        /// </summary>
        internal static ArrayPool<byte> CreatePool()
            => ArrayPool<byte>.Create(
                checked((int)U2R2ProtocolLimits.Default.MaxPayloadBytes),
                checked((int)U2R2ProtocolLimits.Default.MaxTotalQueueDepth));

        /// <summary>Returns at least <paramref name="size"/> bytes with old content.</summary>
        internal byte[] Rent(int size) => _storage = _pool.Rent(size);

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
}
