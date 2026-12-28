// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Immutable frame object for the experimental Unity-to-ROS2 bridge.

using System;
using System.IO;
using System.Runtime.InteropServices;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>One serialized ROS 2 bridge frame before TCP encoding.</summary>
    public sealed class Ros2BridgeFrame
    {
        /// <summary>Message encoding label used for ROS2 CDR payloads in U2R2 frames.</summary>
        public const string CdrEncoding = "cdr";

        private readonly byte[] _payload;
        private readonly int _payloadOffset;
        private readonly int _payloadLength;

        public Ros2BridgeFrame(string topic, string schemaName, string encoding, ulong logTimeNs, ulong sequence, byte[] payload)
            : this(topic, schemaName, encoding, logTimeNs, sequence, payload, null)
        {
        }

        public Ros2BridgeFrame(
            string topic,
            string schemaName,
            string encoding,
            ulong logTimeNs,
            ulong sequence,
            byte[] payload,
            TerunResolvedQos? qos)
            : this(topic, schemaName, encoding, logTimeNs, sequence, payload, qos, clonePayload: true)
        {
        }

        internal static Ros2BridgeFrame CreateOwned(
            string topic,
            string schemaName,
            string encoding,
            ulong logTimeNs,
            ulong sequence,
            ReadOnlyMemory<byte> payload,
            TerunResolvedQos? qos = null,
            Ros2BridgeClockClaim clockClaim = null,
            Ros2BridgeSendBuffer sendBuffer = null)
        {
            if (!MemoryMarshal.TryGetArray(payload, out var owned))
                throw new ArgumentException("ROS 2 bridge payload must be backed by an array.", nameof(payload));

            return new Ros2BridgeFrame(topic, schemaName, encoding, logTimeNs, sequence, owned.Array, qos, clonePayload: false, validateSchema: false, owned.Offset, owned.Count)
            {
                ClockClaim = clockClaim,
                SendBuffer = sendBuffer?.MoveToFrame()
            };
        }

        internal static Ros2BridgeFrame CreateValidated(
            string topic,
            string schemaName,
            string encoding,
            ulong logTimeNs,
            ulong sequence,
            byte[] payload,
            TerunResolvedQos? qos = null)
            => new Ros2BridgeFrame(topic, schemaName, encoding, logTimeNs, sequence, payload, qos, clonePayload: true, validateSchema: false, 0, payload?.Length ?? 0);

        private Ros2BridgeFrame(
            string topic,
            string schemaName,
            string encoding,
            ulong logTimeNs,
            ulong sequence,
            byte[] payload,
            TerunResolvedQos? qos,
            bool clonePayload)
            : this(topic, schemaName, encoding, logTimeNs, sequence, payload, qos, clonePayload, validateSchema: true, 0, payload?.Length ?? 0)
        {
        }

        private Ros2BridgeFrame(
            string topic,
            string schemaName,
            string encoding,
            ulong logTimeNs,
            ulong sequence,
            byte[] payload,
            TerunResolvedQos? qos,
            bool clonePayload,
            bool validateSchema,
            int payloadOffset,
            int payloadLength)
        {
            if (string.IsNullOrWhiteSpace(topic) || !topic.StartsWith("/", StringComparison.Ordinal))
                throw new ArgumentException("ROS 2 bridge topic must be non-empty and start with '/'.", nameof(topic));
            if (topic.IndexOf('\r') >= 0 || topic.IndexOf('\n') >= 0)
                throw new ArgumentException("ROS 2 bridge topic must not contain newline characters.", nameof(topic));
            if (!Ros2BridgeTopicProfile.IsValidRos2TopicName(topic))
                throw new ArgumentException("ROS 2 bridge topic contains invalid ROS 2 characters.", nameof(topic));
            if (string.IsNullOrWhiteSpace(schemaName))
                throw new ArgumentException("ROS 2 bridge schemaName must be non-empty.", nameof(schemaName));
            if (!Ros2MessageTypeIdentity.IsValidCanonicalMessageType(schemaName))
                throw new ArgumentException(
                    "ROS 2 bridge schemaName must be an exact canonical package/msg/Message identity.",
                    nameof(schemaName));
            if (validateSchema && !FoxgloveRos2MsgSchemaCatalog.TryGet(schemaName, out _))
            {
                throw new ArgumentException(
                    "ROS 2 bridge schemaName must exist in the bundled ros2msg catalog: " + schemaName,
                    nameof(schemaName));
            }
            if (!string.Equals(encoding, CdrEncoding, StringComparison.Ordinal))
                throw new ArgumentException("ROS 2 bridge encoding must be exactly 'cdr'.", nameof(encoding));
            if (payloadLength == 0)
                throw new ArgumentException("ROS 2 bridge payload must be non-empty.", nameof(payload));
            if (qos.HasValue && !IsValidResolvedQos(qos.Value))
            {
                throw new ArgumentException(
                    "ROS 2 bridge QoS must be a fully resolved portable contract.",
                    nameof(qos));
            }

            Topic = topic;
            SchemaName = schemaName;
            Encoding = encoding;
            LogTimeNs = logTimeNs;
            Sequence = sequence;
            _payload = clonePayload ? (byte[])payload.Clone() : payload;
            _payloadOffset = payloadOffset;
            _payloadLength = payloadLength;
            Qos = qos;
        }

        internal static bool IsValidResolvedQos(TerunResolvedQos qos)
            => TerunResolvedQos.IsDefined(qos.Profile)
               && TerunResolvedQos.IsDefined(qos.Reliability)
               && TerunResolvedQos.IsDefined(qos.Durability)
               && TerunResolvedQos.IsDefined(qos.History)
               && (qos.History == TerunQosHistory.KeepLast
                   ? qos.Depth > 0
                   : qos.Depth == 0);

        public string Topic { get; }
        public string SchemaName { get; }
        public string Encoding { get; }
        public ulong LogTimeNs { get; }
        public ulong Sequence { get; }
        /// <summary>Read-only view of the serialized payload without allocating a defensive copy.</summary>
        public ReadOnlyMemory<byte> PayloadMemory =>
            SendBuffer?.IsReleased == true
                ? throw new InvalidOperationException("The ROS 2 bridge payload is no longer available after sending.")
                : new ReadOnlyMemory<byte>(
                    _payload,
                    _payloadOffset,
                    _payloadLength);
        [Obsolete("Payload returns a defensive copy on every call. Use PayloadMemory for a non-allocating read-only view, or cache Payload if a mutable copy is required.")]
        public byte[] Payload => PayloadMemory.ToArray();
        public TerunResolvedQos? Qos { get; }

        /// <summary>Set only for the <c>/clock</c> messages of a Clock Publisher.</summary>
        internal Ros2BridgeClockClaim ClockClaim { get; private set; }

        /// <summary>The reusable storage of the payload, or null if the payload has its own array.</summary>
        internal Ros2BridgeSendBuffer SendBuffer { get; private set; }

        internal int PayloadLength => _payloadLength;

        internal void WritePayloadTo(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            stream.Write(
                _payload,
                _payloadOffset,
                _payloadLength);
        }
    }
}
