// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Typed runtime envelope for local Terun topic dispatch.

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Typed local envelope for a Terun topic publish.</summary>
    public readonly struct TerunTopicEnvelope<T>
    {
        public TerunTopicEnvelope(TerunTopicContract contract, ulong timestampNs, T payload, string origin)
            : this(contract, timestampNs, payload, origin, sequence: 0)
        {
        }

        public TerunTopicEnvelope(
            TerunTopicContract contract,
            ulong timestampNs,
            T payload,
            string origin,
            ulong sequence)
        {
            Contract = contract;
            TimestampNs = timestampNs;
            Payload = payload;
            Origin = origin ?? string.Empty;
            Sequence = sequence;
        }

        public TerunTopicContract Contract { get; }
        public ulong TimestampNs { get; }
        public T Payload { get; }
        public string Origin { get; }
        /// <summary>Optional logical publication sequence; zero means legacy/unspecified.</summary>
        public ulong Sequence { get; }
    }
}
