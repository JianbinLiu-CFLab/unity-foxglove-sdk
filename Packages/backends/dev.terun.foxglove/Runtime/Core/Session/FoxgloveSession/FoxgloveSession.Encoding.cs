// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Session
// Purpose: Foxglove WebSocket session — owns channel/advertise/subscribe
// lifecycle, client messaging dispatch, connection graph, and MCAP recording
// integration. Split into partial classes for readability (Connection,
// Parameters, Services).

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.Core
{
    public partial class FoxgloveSession : IDisposable
    {
        /// <summary>
        /// Enable protobuf encoding support. Repeating an already enabled value
        /// after the session starts is an idempotent no-op.
        /// </summary>
        public void EnableProtobuf()
        {
            lock (_encodingConfigurationLock)
            {
                if (_protobufEnabled)
                    return;
                ThrowIfEncodingConfigurationFrozen();
                _protobufEnabled = true;
            }
        }

        /// <summary>Whether protobuf encoding support is enabled.</summary>
        public bool IsProtobufEnabled => _protobufEnabled;

        /// <summary>
        /// Enables one Provider-owned message encoding for future serverInfo
        /// snapshots. The value is copied into the session and contains no
        /// Provider instance or callback.
        /// </summary>
        public void EnableMessageEncoding(string encoding)
        {
            if (string.IsNullOrWhiteSpace(encoding))
                throw new ArgumentException("Message encoding cannot be empty.", nameof(encoding));

            var normalizedEncoding = encoding.Trim().ToLowerInvariant();
            if (string.Equals(normalizedEncoding, "protobuf", StringComparison.Ordinal))
            {
                EnableProtobuf();
                return;
            }

            lock (_encodingConfigurationLock)
            {
                if (string.Equals(normalizedEncoding, "json", StringComparison.Ordinal)
                    || _additionalMessageEncodings.Contains(normalizedEncoding))
                    return;
                ThrowIfEncodingConfigurationFrozen();
                _additionalMessageEncodings.Add(normalizedEncoding);
            }
        }

        private void ThrowIfEncodingConfigurationFrozen()
        {
            if (_encodingConfigurationFrozen)
                throw new InvalidOperationException(
                    "Message encodings must be configured before the session starts.");
        }

        public bool IsMessageEncodingEnabled(string encoding)
        {
            if (string.IsNullOrWhiteSpace(encoding))
                return false;

            var normalizedEncoding = encoding.Trim().ToLowerInvariant();
            lock (_encodingConfigurationLock)
            {
                if (string.Equals(normalizedEncoding, "json", StringComparison.Ordinal))
                    return true;

                if (string.Equals(normalizedEncoding, "protobuf", StringComparison.Ordinal))
                    return _protobufEnabled;

                return _additionalMessageEncodings.Contains(normalizedEncoding);
            }
        }

        private bool IsClientPublishEncodingSupported(string encoding)
        {
            if (string.IsNullOrWhiteSpace(encoding))
                return false;

            foreach (var supportedEncoding in GetSupportedEncodings())
            {
                if (string.Equals(supportedEncoding, encoding.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

    }
}
