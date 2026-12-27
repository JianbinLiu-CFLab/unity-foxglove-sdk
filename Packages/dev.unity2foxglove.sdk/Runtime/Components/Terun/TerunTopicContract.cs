// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Runtime contract metadata for Terun topic routing.

using System;
using System.Threading;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    public enum TerunTopicVisibility
    {
        LocalOnly = 0,
        Exported = 1
    }

    public enum TerunTopicWriterPolicy
    {
        SingleWriter = 0,
        MultiWriter = 1
    }

    /// <summary>Stable metadata for one Terun-authored topic.</summary>
    public sealed class TerunTopicContract
    {
        private readonly TerunTopicContract _logicalContract;
        private readonly string _protobufSchemaName;
        private TerunTopicContract _protobufWireContract;
        private TerunTopicContract _jsonWireContract;
        private TerunTopicContract _messagePackWireContract;

        public TerunTopicContract(
            string topic,
            string schemaName,
            string encoding,
            string canonicalType,
            string stableFingerprint,
            TerunTopicVisibility visibility,
            TerunTopicWriterPolicy writerPolicy)
            : this(
                topic,
                schemaName,
                encoding,
                canonicalType,
                stableFingerprint,
                visibility,
                writerPolicy,
                null)
        {
        }

        public TerunTopicContract(
            string topic,
            string schemaName,
            string encoding,
            string canonicalType,
            string stableFingerprint,
            TerunTopicVisibility visibility,
            TerunTopicWriterPolicy writerPolicy,
            string protobufSchemaName)
            : this(
                topic,
                schemaName,
                encoding,
                canonicalType,
                stableFingerprint,
                visibility,
                writerPolicy,
                protobufSchemaName,
                logicalContract: null)
        {
        }

        private TerunTopicContract(
            string topic,
            string schemaName,
            string encoding,
            string canonicalType,
            string stableFingerprint,
            TerunTopicVisibility visibility,
            TerunTopicWriterPolicy writerPolicy,
            string protobufSchemaName,
            TerunTopicContract logicalContract)
        {
            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException("Topic is required.", nameof(topic));

            _logicalContract = logicalContract ?? this;
            _protobufSchemaName = protobufSchemaName ?? string.Empty;
            Topic = topic;
            SchemaName = schemaName ?? string.Empty;
            Encoding = string.IsNullOrWhiteSpace(encoding) ? "json" : encoding;
            CanonicalType = canonicalType ?? string.Empty;
            StableFingerprint = stableFingerprint ?? string.Empty;
            Visibility = visibility;
            WriterPolicy = writerPolicy;
        }

        public string Topic { get; }
        public string SchemaName { get; }
        public string Encoding { get; }
        public string CanonicalType { get; }
        public string StableFingerprint { get; }
        public TerunTopicVisibility Visibility { get; }
        public TerunTopicWriterPolicy WriterPolicy { get; }

        /// <summary>
        /// Returns one stable contract view for the concrete serialized wire
        /// encoding. Repeated hot-path calls reuse the same immutable instance.
        /// </summary>
        public TerunTopicContract ForWireEncoding(TerunEncoding wireEncoding)
        {
            if (!ReferenceEquals(_logicalContract, this))
                return _logicalContract.ForWireEncoding(wireEncoding);

            var protocolEncoding =
                TerunEncodingResolver.ToProtocolEncoding(wireEncoding);
            var schemaName = wireEncoding == TerunEncoding.MessagePack
                ? string.Empty
                : wireEncoding == TerunEncoding.Protobuf
                    && !string.IsNullOrEmpty(_protobufSchemaName)
                    ? _protobufSchemaName
                    : SchemaName;
            if (string.Equals(Encoding, protocolEncoding, StringComparison.Ordinal)
                && string.Equals(SchemaName, schemaName, StringComparison.Ordinal))
            {
                return this;
            }

            ref var cached = ref WireContractSlot(wireEncoding);
            var existing = Volatile.Read(ref cached);
            if (existing != null)
                return existing;

            var created = new TerunTopicContract(
                Topic,
                schemaName,
                protocolEncoding,
                CanonicalType,
                StableFingerprint,
                Visibility,
                WriterPolicy,
                _protobufSchemaName,
                this);
            return Interlocked.CompareExchange(ref cached, created, null)
                   ?? created;
        }

        private ref TerunTopicContract WireContractSlot(
            TerunEncoding wireEncoding)
        {
            switch (wireEncoding)
            {
                case TerunEncoding.Protobuf:
                    return ref _protobufWireContract;
                case TerunEncoding.JSON:
                    return ref _jsonWireContract;
                case TerunEncoding.MessagePack:
                    return ref _messagePackWireContract;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(wireEncoding));
            }
        }
    }
}
