// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport
// Purpose: Shared host binding normalization for managed WebSocket listeners.

using System;
using System.Net;

namespace Unity.FoxgloveSDK.Transport
{
    /// <summary>Resolve configured bind hosts consistently across local transport listeners.</summary>
    internal static class TransportHostResolver
    {
        public static IPAddress ResolveBindAddress(string host)
        {
            if (TryResolveBindAddress(host, out var address))
                return address;

            throw new FormatException($"Unsupported bind host '{host}'. Use an IP address, localhost, 0.0.0.0, *, or ::.");
        }

        internal static bool TryResolveBindAddress(string host, out IPAddress address)
        {
            if (string.IsNullOrWhiteSpace(host)
                || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                address = IPAddress.Loopback;
                return true;
            }
            if (host == "*")
            {
                address = IPAddress.Any;
                return true;
            }
            return IPAddress.TryParse(host, out address);
        }
    }
}
