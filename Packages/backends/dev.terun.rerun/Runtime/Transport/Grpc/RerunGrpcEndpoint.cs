// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport/Grpc
// Purpose: Streams encoded Rerun messages to a live Rerun Viewer over Grpc.

using System;
using System.Net;

namespace Unity.RerunSDK.Transport.Grpc
{
    /// Parsed Rerun Grpc endpoint: "rerun+http://host:port/proxy" or "rerun+https://host:port/proxy"
    internal readonly struct RerunGrpcEndpoint
    {
        public string Host { get; }
        public int Port { get; }
        public string GrpcAddress { get; }
        public bool IsSecure { get; }
        public bool IsLoopback { get; }
        public string Path { get; }

        public static readonly RerunGrpcEndpoint Default = Parse("rerun+http://127.0.0.1:9876/proxy");

        private RerunGrpcEndpoint(string host, int port, string grpcAddress, bool isSecure, bool isLoopback, string path)
        {
            Host = host;
            Port = port;
            GrpcAddress = grpcAddress;
            IsSecure = isSecure;
            IsLoopback = isLoopback;
            Path = path;
        }

        /// <summary>
        /// Parses the external representation into the SDK model.
        /// </summary>
        public static RerunGrpcEndpoint Parse(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri))
                throw new ArgumentException("Grpc endpoint URI cannot be empty.", nameof(uri));

            // Expect "rerun+http://host:port/proxy" or "rerun+https://host:port/proxy"
            var isSecure = uri.StartsWith("rerun+https://", StringComparison.Ordinal);
            var prefix = isSecure ? "rerun+https://" : "rerun+http://";
            if (!uri.StartsWith(prefix, StringComparison.Ordinal))
                throw new ArgumentException($"Unsupported Grpc endpoint scheme: {uri}");

            var rest = uri[prefix.Length..];
            var pathIdx = rest.IndexOf('/');
            var hostPortStr = pathIdx >= 0 ? rest[..pathIdx] : rest;
            var path = pathIdx >= 0 ? rest[pathIdx..] : "";

            var colonIdx = hostPortStr.LastIndexOf(':');
            if (colonIdx < 0)
                throw new ArgumentException($"Missing port in endpoint: {uri}");

            var host = hostPortStr[..colonIdx];
            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException($"Missing host in endpoint: {uri}");

            var port = int.Parse(hostPortStr[(colonIdx + 1)..]);
            if (port <= 0 || port > 65535)
                throw new ArgumentOutOfRangeException(nameof(uri), $"Invalid port in endpoint: {uri}");

            var grpcAddr = uri[("rerun+".Length)..];
            return new RerunGrpcEndpoint(host, port, grpcAddr, isSecure, IsLoopbackHost(host), path);
        }

        /// <summary>
        /// Returns a copy of this endpoint bound to a different port (for ephemeral owned viewers).
        /// </summary>
        public RerunGrpcEndpoint WithPort(int newPort) => WithAddress(Host, newPort);

        /// <summary>
        /// Returns a copy of this endpoint for a different host and port.
        /// </summary>
        public RerunGrpcEndpoint WithAddress(string newHost, int newPort)
        {
            if (newPort <= 0 || newPort > 65535)
                throw new ArgumentOutOfRangeException(nameof(newPort));

            var scheme = IsSecure ? "https" : "http";
            var grpcAddr = $"{scheme}://{newHost}:{newPort}{Path}";
            return new RerunGrpcEndpoint(newHost, newPort, grpcAddr, IsSecure, IsLoopbackHost(newHost), Path);
        }

        /// <summary>
        /// Enforces TLS for non-loopback endpoints unless plaintext remote transport is explicitly allowed.
        /// </summary>
        public void ValidateTransportSecurity(bool allowInsecureRemote = false)
        {
            if (!IsSecure && !IsLoopback && !allowInsecureRemote)
            {
                throw new InvalidOperationException(
                    $"Plaintext live transport to non-loopback host '{Host}' is rejected by default. Use rerun+https:// or explicitly allow insecure remote endpoints.");
            }
        }

        private static bool IsLoopbackHost(string host)
        {
            var normalized = host.Trim();
            if (normalized.StartsWith("[", StringComparison.Ordinal) && normalized.EndsWith("]", StringComparison.Ordinal))
                normalized = normalized.Substring(1, normalized.Length - 2);

            if (string.Equals(normalized, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;

            return IPAddress.TryParse(normalized, out var ip) && IPAddress.IsLoopback(ip);
        }
    }
}
