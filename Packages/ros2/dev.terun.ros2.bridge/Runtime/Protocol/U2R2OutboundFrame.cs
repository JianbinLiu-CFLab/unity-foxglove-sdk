// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Protocol
// Purpose: Contract keys, overflow/disposition enums, and outbound frame payload extracted from U2R2OutboundAuthority.cs.

using System;

namespace Unity2Foxglove.Ros2Bridge.Protocol
{
    public readonly struct U2R2ContractKey : IEquatable<U2R2ContractKey>
    {
        public U2R2ContractKey(ulong contractId, ulong generation)
        {
            if (contractId == 0 || generation == 0)
            {
                throw new U2R2ProtocolException(
                    "invalid_contract",
                    "A U2R2 contract identity must be nonzero.",
                    terminal: false);
            }
            ContractId = contractId;
            Generation = generation;
        }

        public ulong ContractId { get; }
        public ulong Generation { get; }

        public bool Equals(U2R2ContractKey other)
            => ContractId == other.ContractId
               && Generation == other.Generation;

        public override bool Equals(object obj)
            => obj is U2R2ContractKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)ContractId * 397) ^ (int)Generation;
            }
        }

        public static bool operator ==(U2R2ContractKey left, U2R2ContractKey right)
            => left.Equals(right);

        public static bool operator !=(U2R2ContractKey left, U2R2ContractKey right)
            => !left.Equals(right);
    }

    public enum U2R2QueueOverflowPolicy
    {
        Reject = 1,
        DropOldest = 2,
        ReplaceLatest = 3,
    }

    public enum U2R2EnqueueDisposition
    {
        Accepted = 1,
        Rejected = 2,
        DroppedOldest = 3,
        ReplacedLatest = 4,
    }

    public sealed class U2R2OutboundFrame
    {
        private readonly byte[] _bytes;

        private U2R2OutboundFrame(
            string token,
            bool isControl,
            U2R2ContractKey contract,
            ulong sequence,
            byte[] bytes,
            ulong? byteCount = null)
        {
            Token = token ?? throw new ArgumentNullException(nameof(token));
            IsControl = isControl;
            Contract = contract;
            Sequence = sequence;
            _bytes = (byte[])bytes?.Clone() ?? Array.Empty<byte>();
            ByteCount = byteCount ?? checked((ulong)_bytes.LongLength);
        }

        public string Token { get; }
        public bool IsControl { get; }
        public U2R2ContractKey Contract { get; }
        public ulong Sequence { get; }
        public ReadOnlyMemory<byte> Bytes => new(_bytes);
        public ulong ByteCount { get; }

        public static U2R2OutboundFrame Control(string token, byte[] bytes)
            => new U2R2OutboundFrame(
                token,
                isControl: true,
                default,
                0,
                bytes);

        public static U2R2OutboundFrame Data(
            string token,
            U2R2ContractKey contract,
            ulong sequence,
            byte[] bytes)
            => CreateData(
                token,
                contract,
                sequence,
                bytes);

        /// <summary>A data frame that only counts towards the limits; the caller keeps its content.</summary>
        internal static U2R2OutboundFrame DataSized(
            string token,
            U2R2ContractKey contract,
            ulong sequence,
            ulong byteCount)
            => CreateData(
                token,
                contract,
                sequence,
                bytes: null,
                byteCount);

        private static U2R2OutboundFrame CreateData(
            string token,
            U2R2ContractKey contract,
            ulong sequence,
            byte[] bytes,
            ulong? byteCount = null)
        {
            if (sequence == 0)
            {
                throw new U2R2ProtocolException(
                    "contract_sequence_fault",
                    "A U2R2 data sequence must be nonzero.",
                    terminal: false);
            }
            return new U2R2OutboundFrame(
                token,
                isControl: false,
                contract,
                sequence,
                bytes,
                byteCount);
        }
    }
}
