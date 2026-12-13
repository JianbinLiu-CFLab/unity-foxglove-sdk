// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Replay
// Purpose: Pre-parse wire-format byte and structural element limits for untrusted protobuf payloads.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Enforces payload-byte and wire-format element budgets before generated protobuf
    /// parsers allocate managed object graphs.
    /// </summary>
    internal static class ProtobufPayloadGuard
    {
        internal const int DefaultMaxPayloadBytes = 16 * 1024 * 1024;
        internal const int DefaultMaxElements = 262144;
        internal const int DefaultMaxNestingDepth = 64;
        internal const int DefaultMaxDescriptorBytes = 4 * 1024 * 1024;
        internal const int DefaultMaxDescriptorFiles = 512;
        internal const int DefaultMaxJsonChars = 8 * 1024 * 1024;

        /// <summary>
        /// Validates that <paramref name="payload"/> fits within byte, field-element, and nesting budgets.
        /// </summary>
        internal static void ValidatePayload(
            byte[] payload,
            int maxBytes = DefaultMaxPayloadBytes,
            int maxElements = DefaultMaxElements,
            int maxDepth = DefaultMaxNestingDepth)
        {
            if (payload == null)
                return;

            if (maxBytes > 0 && payload.Length > maxBytes)
            {
                throw new InvalidDataException(
                    $"Protobuf payload size {payload.Length} exceeds limit {maxBytes}.");
            }

            if (maxElements <= 0 || payload.Length == 0)
                return;

            var remainingElements = maxElements;
            ScanMessage(payload, 0, payload.Length, 0, maxDepth, ref remainingElements);
        }

        private static void ScanMessage(
            byte[] data,
            int offset,
            int end,
            int depth,
            int maxDepth,
            ref int remainingElements)
        {
            if (depth > maxDepth)
                throw new InvalidDataException($"Protobuf nesting depth exceeds limit {maxDepth}.");

            var pos = offset;
            while (pos < end)
            {
                if (!TryReadVarint(data, ref pos, end, out var tag))
                    return;

                var fieldNumber = tag >> 3;
                if (fieldNumber == 0)
                    return;

                if (--remainingElements < 0)
                    throw new InvalidDataException("Protobuf payload exceeds structural element limit.");

                var wireType = (int)(tag & 0x07UL);
                switch (wireType)
                {
                    case 0: // Varint
                        if (!TryReadVarint(data, ref pos, end, out _))
                            return;
                        break;
                    case 1: // 64-bit
                        if (end - pos < 8)
                            return;
                        pos += 8;
                        break;
                    case 2: // Length-delimited
                        if (!TryReadVarint(data, ref pos, end, out var length) || length > (ulong)(end - pos))
                            return;
                        var subEnd = pos + (int)length;
                        if (length > 0 && depth < maxDepth)
                            ScanEmbeddedIfValid(data, pos, subEnd, depth + 1, maxDepth, ref remainingElements);
                        pos = subEnd;
                        break;
                    case 5: // 32-bit
                        if (end - pos < 4)
                            return;
                        pos += 4;
                        break;
                    default:
                        return;
                }
            }
        }

        private static void ScanEmbeddedIfValid(
            byte[] data,
            int start,
            int end,
            int depth,
            int maxDepth,
            ref int remainingElements)
        {
            // Only charge nested elements if the length-delimited slice looks like a valid
            // sub-message; arbitrary binary/string blobs (such as image or pointcloud bytes)
            // are skipped in O(1) without false positives.
            var probe = start;
            if (!TryReadVarint(data, ref probe, end, out var firstTag))
                return;
            var firstField = firstTag >> 3;
            var firstWire = (int)(firstTag & 0x07UL);
            if (firstField == 0 || firstField > 536870911UL || (firstWire != 0 && firstWire != 1 && firstWire != 2 && firstWire != 5))
                return;

            var savedRemaining = remainingElements;
            var exceeded = false;
            var pos = start;
            while (pos < end)
            {
                if (!TryReadVarint(data, ref pos, end, out var tag))
                {
                    remainingElements = savedRemaining;
                    return;
                }

                var fieldNumber = tag >> 3;
                var wireType = (int)(tag & 0x07UL);
                if (fieldNumber == 0 || fieldNumber > 536870911UL)
                {
                    remainingElements = savedRemaining;
                    return;
                }

                if (--remainingElements < 0)
                    exceeded = true;

                switch (wireType)
                {
                    case 0:
                        if (!TryReadVarint(data, ref pos, end, out _))
                        {
                            remainingElements = savedRemaining;
                            return;
                        }
                        break;
                    case 1:
                        if (end - pos < 8)
                        {
                            remainingElements = savedRemaining;
                            return;
                        }
                        pos += 8;
                        break;
                    case 2:
                        if (!TryReadVarint(data, ref pos, end, out var length) || length > (ulong)(end - pos))
                        {
                            remainingElements = savedRemaining;
                            return;
                        }
                        pos += (int)length;
                        break;
                    case 5:
                        if (end - pos < 4)
                        {
                            remainingElements = savedRemaining;
                            return;
                        }
                        pos += 4;
                        break;
                    default:
                        remainingElements = savedRemaining;
                        return;
                }
            }

            if (exceeded)
                throw new InvalidDataException("Protobuf payload exceeds structural element limit.");
        }

        private static bool TryReadVarint(byte[] data, ref int pos, int end, out ulong value)
        {
            value = 0;
            var shift = 0;
            while (pos < end && shift < 64)
            {
                var b = data[pos++];
                value |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    return true;
                shift += 7;
            }

            return false;
        }
    }
}
