// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Utilities
// Purpose: Provides low-level utility code used by managed Rerun encoding.

// Minimal xxHash32 matching Rust's xxhash_rust::xxh32.
// CRC seed 7850921 = "RERUN" in base-26 (A=0..Z=25).

using System;

namespace Unity.RerunSDK.Util
{
    /// <summary>
    /// Implements the xxHash32 checksum used by Rerun footer and manifest validation.
    /// </summary>
    public static class XxHash32
    {
        // xxHash32 prime constants from the canonical algorithm definition.
        private const uint Prime1 = 2654435761u;
        private const uint Prime2 = 2246822519u;
        private const uint Prime3 = 3266489917u;
        private const uint Prime4 = 668265263u;
        private const uint Prime5 = 374761393u;
        /// <summary>
        /// Computes the xxHash32 checksum for the provided byte buffer.
        /// </summary>
        public static uint Compute(byte[] data, uint seed)
        {
            var hash = new Running(seed);
            hash.Append(data, 0, data.Length);
            return hash.Result;
        }

        /// <summary>Computes the checksum of data that arrives in parts.</summary>
        internal sealed class Running
        {
            private readonly uint _seed;
            private readonly byte[] _block = new byte[16];
            private uint _v1, _v2, _v3, _v4;
            private long _length;

            internal Running(uint seed)
            {
                _seed = seed;
                _v1 = seed + Prime1 + Prime2;
                _v2 = seed + Prime2;
                _v3 = seed;
                _v4 = seed - Prime1;
            }

            internal void Append(byte[] data, int offset, int count)
            {
                var end = offset + count;
                var waiting = (int)(_length % 16);
                _length += count;
                if (waiting > 0)
                {
                    var added = Math.Min(16 - waiting, count);
                    Buffer.BlockCopy(data, offset, _block, waiting, added);
                    offset += added;
                    if (waiting + added < 16) return;
                    AddBlock(_block, 0);
                }
                for (; end - offset >= 16; offset += 16) AddBlock(data, offset);
                Buffer.BlockCopy(data, offset, _block, 0, end - offset);
            }

            private void AddBlock(byte[] data, int pos)
            {
                _v1 = Round(_v1, ReadU32(data, pos));
                _v2 = Round(_v2, ReadU32(data, pos + 4));
                _v3 = Round(_v3, ReadU32(data, pos + 8));
                _v4 = Round(_v4, ReadU32(data, pos + 12));
            }

            internal uint Result
            {
                get
                {
                    var h32 = _length >= 16
                        ? RotateLeft(_v1, 1) + RotateLeft(_v2, 7) + RotateLeft(_v3, 12) + RotateLeft(_v4, 18)
                        : _seed + Prime5;
                    h32 += (uint)_length;

                    var pos = 0;
                    var remaining = (int)(_length % 16);
                    while (remaining >= 4) { h32 = RotateLeft(h32 + ReadU32(_block, pos) * Prime3, 17) * Prime4; pos += 4; remaining -= 4; }
                    while (remaining > 0) { h32 = RotateLeft(h32 + _block[pos++] * Prime5, 11) * Prime1; remaining--; }

                    h32 ^= h32 >> 15;
                    h32 *= Prime2;
                    h32 ^= h32 >> 13;
                    h32 *= Prime3;
                    h32 ^= h32 >> 16;
                    return h32;
                }
            }
        }

        private static uint Round(uint acc, uint input)
        {
            acc += input * Prime2;
            acc = RotateLeft(acc, 13);
            acc *= Prime1;
            return acc;
        }

        private static uint ReadU32(byte[] data, int pos)
        {
            return (uint)(data[pos] | (data[pos + 1] << 8) | (data[pos + 2] << 16) | (data[pos + 3] << 24));
        }

        private static uint RotateLeft(uint value, int count)
        {
            return (value << count) | (value >> (32 - count));
        }
    }
}
