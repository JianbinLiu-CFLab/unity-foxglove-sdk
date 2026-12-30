// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Converts concrete Terun Foxglove encodings to protocol spelling.

using System;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Pure helpers for concrete Foxglove encoding values.</summary>
    public static class TerunEncodingResolver
    {
        /// <summary>
        /// Resolves the internal zero omission sentinel against one concrete
        /// directional profile default.
        /// </summary>
        public static TerunEncoding Resolve(
            TerunEncoding declaredEncoding,
            TerunEncoding profileDefault)
        {
            if (declaredEncoding == 0)
                return ValidateProfileDefault(profileDefault);
            return ValidateProfileDefault(declaredEncoding);
        }

        /// <summary>
        /// Resolves the internal zero omission sentinel for one flow. A
        /// full-duplex caller must resolve its two directions independently.
        /// </summary>
        public static TerunEncoding Resolve(
            TerunEncoding declaredEncoding,
            TerunFlow mode,
            TerunEncoding publishDefault,
            TerunEncoding subscribeDefault)
        {
            if (declaredEncoding != 0)
                return ValidateProfileDefault(declaredEncoding);

            switch (mode)
            {
                case TerunFlow.Publish:
                    return ValidateProfileDefault(publishDefault);
                case TerunFlow.Subscribe:
                    return ValidateProfileDefault(subscribeDefault);
                case TerunFlow.PublishAndSubscribe:
                    throw new System.ArgumentException(
                        "Full-duplex omitted Encoding must be resolved per direction.",
                        nameof(declaredEncoding));
                default:
                    throw new System.ArgumentOutOfRangeException(nameof(mode));
            }
        }

        /// <summary>Validates a concrete directional profile default.</summary>
        public static TerunEncoding ValidateProfileDefault(TerunEncoding encoding)
        {
            if (encoding == TerunEncoding.Protobuf
                || encoding == TerunEncoding.JSON
                || encoding == TerunEncoding.MessagePack)
                return encoding;

            throw new ArgumentOutOfRangeException(
                nameof(encoding),
                "Terun profile encoding must be Protobuf, JSON, or MessagePack.");
        }

        /// <summary>Returns the Foxglove protocol spelling.</summary>
        public static string ToProtocolEncoding(TerunEncoding encoding)
        {
            switch (encoding)
            {
                case TerunEncoding.Protobuf: return "protobuf";
                case TerunEncoding.JSON: return "json";
                case TerunEncoding.MessagePack: return "msgpack";
                default: throw new ArgumentOutOfRangeException(nameof(encoding));
            }
        }

        /// <summary>Parses a concrete Foxglove protocol encoding.</summary>
        public static TerunEncoding FromProtocolEncoding(string encoding)
        {
            if (string.Equals(encoding, "protobuf", StringComparison.OrdinalIgnoreCase))
                return TerunEncoding.Protobuf;
            if (string.Equals(encoding, "json", StringComparison.OrdinalIgnoreCase))
                return TerunEncoding.JSON;
            if (string.Equals(encoding, "msgpack", StringComparison.OrdinalIgnoreCase))
                return TerunEncoding.MessagePack;

            throw new ArgumentException(
                "Unsupported Terun encoding: " + (encoding ?? string.Empty),
                nameof(encoding));
        }
    }
}
