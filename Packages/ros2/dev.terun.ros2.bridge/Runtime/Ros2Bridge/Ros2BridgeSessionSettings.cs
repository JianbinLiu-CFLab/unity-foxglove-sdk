// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Extracted from Ros2BridgeSessionState.cs (Ros2BridgeSessionSettings, Ros2BridgeReconnectSnapshot).

using System;
using System.Net;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    internal sealed class Ros2BridgeSessionSettings
    {
        internal Ros2BridgeSessionSettings(
            string host,
            int port,
            ulong generation,
            U2R2ProtocolLimits limits)
        {
            Ros2BridgeTcpClient.ValidateLoopbackHost(host);
            if (port <= 0 || port > 65535)
                throw new ArgumentOutOfRangeException(nameof(port));
            if (generation == 0)
                throw new ArgumentOutOfRangeException(nameof(generation));

            Host = NormalizeHost(host);
            Port = port;
            Generation = generation;
            Limits = limits
                ?? throw new ArgumentNullException(nameof(limits));
        }

        internal string Host { get; }

        internal int Port { get; }

        internal ulong Generation { get; }

        internal U2R2ProtocolLimits Limits { get; }

        private static string NormalizeHost(string host)
        {
            if (string.Equals(
                    host,
                    "localhost",
                    StringComparison.OrdinalIgnoreCase))
            {
                return "127.0.0.1";
            }
            return IPAddress.TryParse(host, out var address)
                ? address.ToString()
                : host.Trim();
        }
    }

    internal sealed class Ros2BridgeReconnectSnapshot
    {
        internal Ros2BridgeReconnectSnapshot(
            Ros2BridgeSessionSettings settings,
            ulong attemptGeneration,
            Ros2BridgeSessionContractSnapshot contracts)
        {
            Settings = settings
                ?? throw new ArgumentNullException(nameof(settings));
            if (attemptGeneration == 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(attemptGeneration));
            }
            Contracts = contracts
                ?? throw new ArgumentNullException(nameof(contracts));
            AttemptGeneration = attemptGeneration;
        }

        internal Ros2BridgeSessionSettings Settings { get; }

        internal ulong AttemptGeneration { get; }

        internal Ros2BridgeSessionContractSnapshot Contracts { get; }
    }
}
