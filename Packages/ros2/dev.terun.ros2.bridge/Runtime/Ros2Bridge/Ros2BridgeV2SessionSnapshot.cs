// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Extracted from Ros2BridgeV2SessionCodec.cs (Ros2BridgeV2SessionSnapshot, Ros2BridgeV2Request, Ros2BridgeV2PublishMeasurement).

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    internal sealed class Ros2BridgeV2SessionSnapshot
    {
        private readonly IReadOnlyList<U2R2Capability> _capabilities;

        internal Ros2BridgeV2SessionSnapshot(
            string sessionId,
            ulong connectionGeneration,
            IEnumerable<U2R2Capability> capabilities,
            U2R2ProtocolLimits limits)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new ArgumentException(
                    "A U2R2 v2 session ID is required.",
                    nameof(sessionId));
            if (connectionGeneration == 0)
                throw new ArgumentOutOfRangeException(
                    nameof(connectionGeneration));
            Limits = limits ?? throw new ArgumentNullException(nameof(limits));

            var frozenCapabilities = (capabilities
                    ?? throw new ArgumentNullException(nameof(capabilities)))
                .Distinct()
                .OrderBy(value => value)
                .ToArray();
            if (!frozenCapabilities.Contains(U2R2Capability.Publish))
            {
                throw new U2R2ProtocolException(
                    "missing_capability",
                    "The U2R2 v2 session did not grant publish capability.");
            }

            Dialect = U2R2Dialect.V2;
            SessionId = sessionId;
            ConnectionGeneration = connectionGeneration;
            _capabilities = Array.AsReadOnly(frozenCapabilities);
        }

        internal U2R2Dialect Dialect { get; }

        internal string SessionId { get; }

        internal ulong ConnectionGeneration { get; }

        internal IReadOnlyList<U2R2Capability> Capabilities => _capabilities;

        internal U2R2ProtocolLimits Limits { get; }

        internal bool HasCapability(U2R2Capability capability)
            => _capabilities.Contains(capability);
    }

    internal sealed class Ros2BridgeV2Request
    {
        internal Ros2BridgeV2Request(
            byte[] wireBytes,
            U2R2ResponseExpectation expectation,
            IReadOnlyCollection<U2R2Capability> offeredCapabilities = null,
            ReadOnlyMemory<byte> payload = default)
        {
            WireBytes = wireBytes
                ?? throw new ArgumentNullException(nameof(wireBytes));
            Expectation = expectation
                ?? throw new ArgumentNullException(nameof(expectation));
            OfferedCapabilities = Array.AsReadOnly(
                (offeredCapabilities ?? Array.Empty<U2R2Capability>())
                .Distinct()
                .OrderBy(value => value)
                .ToArray());

            if (wireBytes.Length < 16)
                throw new ArgumentException(
                    "A U2R2 request must contain a complete fixed header.",
                    nameof(wireBytes));
            var headerBytes = ReadUInt32LE(wireBytes, 8);
            var payloadBytes = ReadUInt32LE(wireBytes, 12);
            if (16UL + headerBytes != (ulong)wireBytes.Length
                || payloadBytes != (ulong)payload.Length)
            {
                throw new ArgumentException(
                    "A U2R2 request has inconsistent wire lengths.",
                    nameof(wireBytes));
            }
            Payload = payload;
        }

        /// <summary>The fixed header and the JSON header. <see cref="Payload"/> follows them on the wire.</summary>
        internal byte[] WireBytes { get; }

        /// <summary>The payload of the published frame, not a copy.</summary>
        internal ReadOnlyMemory<byte> Payload { get; }

        /// <summary>The whole frame in one new array.</summary>
        internal byte[] ToArray()
        {
            var frame = new byte[WireBytes.Length + Payload.Length];
            WireBytes.CopyTo(frame, 0);
            Payload.Span.CopyTo(frame.AsSpan(WireBytes.Length));
            return frame;
        }

        internal U2R2ResponseExpectation Expectation { get; }

        internal IReadOnlyList<U2R2Capability> OfferedCapabilities { get; }

        private static ulong ReadUInt32LE(byte[] buffer, int offset)
            => (ulong)buffer[offset]
               | ((ulong)buffer[offset + 1] << 8)
               | ((ulong)buffer[offset + 2] << 16)
               | ((ulong)buffer[offset + 3] << 24);
    }

    internal readonly struct Ros2BridgeV2PublishMeasurement
    {
        internal Ros2BridgeV2PublishMeasurement(
            Ros2BridgeFrame frame,
            Ros2BridgeV2SessionSnapshot snapshot,
            ulong requestId,
            ulong messageId,
            string headerJson,
            int headerBytes,
            int totalWireBytes)
        {
            Frame = frame ?? throw new ArgumentNullException(nameof(frame));
            Snapshot = snapshot
                ?? throw new ArgumentNullException(nameof(snapshot));
            RequestId = requestId;
            MessageId = messageId;
            HeaderJson = headerJson
                ?? throw new ArgumentNullException(nameof(headerJson));
            HeaderBytes = headerBytes;
            TotalWireBytes = totalWireBytes;
        }

        internal Ros2BridgeFrame Frame { get; }
        internal Ros2BridgeV2SessionSnapshot Snapshot { get; }
        internal ulong RequestId { get; }
        internal ulong MessageId { get; }
        internal string HeaderJson { get; }
        internal int HeaderBytes { get; }
        internal int TotalWireBytes { get; }

        /// <summary>Bytes of the request plus the largest possible response.</summary>
        internal ulong TransientBytes => checked(
            (ulong)TotalWireBytes
            + U2R2FrameSize.Create(Snapshot.Limits, Snapshot.Limits.MaxHeaderBytes, payloadBytes: 0).TotalBytes);
    }
}
