// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport/Grpc
// Purpose: Streams encoded Rerun messages to a live Rerun Viewer over Grpc.

#nullable disable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace Unity.RerunSDK.Transport.Grpc
{
    /// <summary>
    /// Verifies HTTP/2 gRPC protocol readiness (and optional TLS certificate pinning) for a Rerun Viewer endpoint.
    /// </summary>
    internal static class RerunGrpcViewerProbe
    {
        // Standard RFC 7540 HTTP/2 client connection preface + empty SETTINGS frame (9 bytes).
        private static readonly byte[] Http2ClientPrefaceAndSettings = BuildPrefaceAndSettings();

        /// <summary>
        /// Probes whether an HTTP/2 gRPC endpoint (not a bare TCP listener) is responding on the target address.
        /// </summary>
        public static bool IsViewerListening(
            string grpcAddress,
            int timeoutMs = 500,
            string expectedServerCertSha256 = null)
        {
            return ProbeHttp2Endpoint(grpcAddress, Math.Max(1, timeoutMs), expectedServerCertSha256);
        }

        /// <summary>
        /// Polls a viewer readiness probe under a single wall-clock deadline so total startup wait never exceeds <paramref name="totalTimeoutMs"/>.
        /// </summary>
        internal static bool WaitForViewerReady(
            Func<int, bool> probeWithTimeoutMs,
            int totalTimeoutMs,
            Func<bool> shouldAbort = null,
            int maxProbeTimeoutMs = 500,
            int pollIntervalMs = 50)
        {
            if (probeWithTimeoutMs == null)
                throw new ArgumentNullException(nameof(probeWithTimeoutMs));

            var budgetMs = Math.Max(1, totalTimeoutMs);
            var perProbeCap = Math.Max(1, maxProbeTimeoutMs);
            var sleepCap = Math.Max(1, pollIntervalMs);
            var stopwatch = Stopwatch.StartNew();

            while (true)
            {
                var remainingMs = budgetMs - (int)stopwatch.ElapsedMilliseconds;
                if (remainingMs <= 0)
                    return false;

                var probeBudget = Math.Min(perProbeCap, remainingMs);
                if (probeWithTimeoutMs(probeBudget))
                    return true;

                if (shouldAbort != null && shouldAbort())
                    return false;

                remainingMs = budgetMs - (int)stopwatch.ElapsedMilliseconds;
                if (remainingMs <= 0)
                    return false;

                Thread.Sleep(Math.Min(sleepCap, remainingMs));
            }
        }

        /// <summary>
        /// Checks only raw TCP port openness (for port availability diagnostics, not viewer authentication).
        /// </summary>
        internal static bool IsPortOpenStatic(string grpcAddress, int timeoutMs)
        {
            return IsPortOpen(grpcAddress, Math.Max(1, timeoutMs));
        }

        /// <summary>
        /// Checks a port of this computer without the thread pool. An asynchronous connect ends there, so an
        /// open port would look closed while the pool is busy.
        /// </summary>
        internal static bool IsLocalPortOpen(IPAddress address, int port, int timeoutMs)
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { Blocking = false };
            try
            {
                socket.Connect(new IPEndPoint(address, port));
            }
            catch (SocketException error) when (error.SocketErrorCode == SocketError.WouldBlock
                || error.SocketErrorCode == SocketError.InProgress)
            {
                // The connection is being made; Poll waits for it.
            }
            catch (SocketException)
            {
                return false;
            }
            return socket.Poll(timeoutMs * 1000, SelectMode.SelectWrite)
                && (int)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error) == 0;
        }

        /// <summary>
        /// Allocates an ephemeral port that is currently unused on the loopback address a new Viewer will listen on.
        /// </summary>
        internal static int FindAvailableLoopbackPort(IPAddress address)
        {
            var listener = new TcpListener(address, 0);
            try
            {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        /// <summary>
        /// Validates an X.509 certificate against an expected hex SHA-256 fingerprint (case-insensitive, colons/spaces ignored).
        /// </summary>
        internal static bool VerifyCertificatePin(X509Certificate certificate, string expectedSha256)
        {
            if (certificate == null || string.IsNullOrWhiteSpace(expectedSha256))
                return false;

            var normalizedExpected = NormalizeHexPin(expectedSha256);
            if (normalizedExpected.Length != 64)
                return false;

            byte[] certHash;
            using (var sha = SHA256.Create())
            {
                certHash = sha.ComputeHash(certificate.GetRawCertData());
            }

            var actualHex = BitConverter.ToString(certHash).Replace("-", "").ToUpperInvariant();
            var diff = actualHex.Length ^ normalizedExpected.Length;
            for (var i = 0; i < actualHex.Length && i < normalizedExpected.Length; i++)
                diff |= actualHex[i] ^ normalizedExpected[i];
            return diff == 0;
        }

        internal static string NormalizeHexPin(string pin)
        {
            if (string.IsNullOrWhiteSpace(pin))
                return "";

            var sb = new StringBuilder(64);
            for (var i = 0; i < pin.Length; i++)
            {
                var c = pin[i];
                if (c == ':' || c == '-' || char.IsWhiteSpace(c))
                    continue;
                sb.Append(char.ToUpperInvariant(c));
            }
            return sb.ToString();
        }

        private static bool ProbeHttp2Endpoint(string grpcAddress, int timeoutMs, string expectedServerCertSha256)
        {
            if (!Uri.TryCreate(grpcAddress, UriKind.Absolute, out var uri))
                return false;

            var isTls = string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase);
            if (!isTls && !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
                return false;

            var port = uri.Port > 0 ? uri.Port : (isTls ? 443 : 80);
            var budgetMs = Math.Max(1, timeoutMs);
            var stopwatch = Stopwatch.StartNew();

            try
            {
                using var client = CreateClient(uri);
                var remaining = RemainingBudgetMs(stopwatch, budgetMs);
                if (remaining <= 0)
                    return false;

                var result = client.BeginConnect(uri.DnsSafeHost, port, null, null);
                if (!result.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(remaining)))
                    return false;

                client.EndConnect(result);

                using var networkStream = client.GetStream();
                Stream transportStream = networkStream;
                SslStream sslStream = null;
                try
                {
                    if (isTls)
                    {
                        remaining = RemainingBudgetMs(stopwatch, budgetMs);
                        if (remaining <= 0)
                            return false;

                        client.ReceiveTimeout = remaining;
                        client.SendTimeout = remaining;

                        var pin = expectedServerCertSha256;
                        sslStream = new SslStream(
                            networkStream,
                            leaveInnerStreamOpen: true,
                            (sender, cert, chain, sslErrors) =>
                            {
                                if (!string.IsNullOrWhiteSpace(pin))
                                    return VerifyCertificatePin(cert, pin);
                                return sslErrors == SslPolicyErrors.None;
                            });
                        var authOptions = new SslClientAuthenticationOptions
                        {
                            TargetHost = uri.Host,
                            ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http2 }
                        };
                        using var tlsCts = new CancellationTokenSource(remaining);
                        using var abortRegistration = tlsCts.Token.Register(() =>
                        {
                            try { client.Close(); }
                            catch { /* best-effort */ }
                        });
                        sslStream.AuthenticateAsClientAsync(authOptions, tlsCts.Token).GetAwaiter().GetResult();
                        transportStream = sslStream;
                    }

                    remaining = RemainingBudgetMs(stopwatch, budgetMs);
                    if (remaining <= 0)
                        return false;
                    client.SendTimeout = remaining;
                    if (transportStream.CanTimeout)
                        transportStream.WriteTimeout = remaining;

                    transportStream.Write(Http2ClientPrefaceAndSettings, 0, Http2ClientPrefaceAndSettings.Length);
                    transportStream.Flush();

                    // Read 9-byte HTTP/2 frame header; server MUST respond with a SETTINGS frame (type 0x04, stream 0).
                    var frameHeader = new byte[9];
                    var totalRead = 0;
                    while (totalRead < frameHeader.Length)
                    {
                        remaining = RemainingBudgetMs(stopwatch, budgetMs);
                        if (remaining <= 0)
                            return false;
                        client.ReceiveTimeout = remaining;
                        if (transportStream.CanTimeout)
                            transportStream.ReadTimeout = remaining;

                        var read = transportStream.Read(frameHeader, totalRead, frameHeader.Length - totalRead);
                        if (read <= 0)
                            return false;
                        totalRead += read;
                    }

                    var payloadLen = (frameHeader[0] << 16) | (frameHeader[1] << 8) | frameHeader[2];
                    var frameType = frameHeader[3];
                    var streamId = ((frameHeader[5] & 0x7F) << 24)
                        | (frameHeader[6] << 16)
                        | (frameHeader[7] << 8)
                        | frameHeader[8];

                    return frameType == 0x04
                        && streamId == 0
                        && payloadLen <= 16384
                        && (payloadLen % 6) == 0;
                }
                finally
                {
                    sslStream?.Dispose();
                }
            }
            catch
            {
                return false;
            }
        }

        private static int RemainingBudgetMs(Stopwatch stopwatch, int budgetMs)
        {
            return budgetMs - (int)stopwatch.ElapsedMilliseconds;
        }

        private static bool IsPortOpen(string grpcAddress, int timeoutMs)
        {
            if (!Uri.TryCreate(grpcAddress, UriKind.Absolute, out var uri))
                return false;

            var port = uri.Port;
            if (port < 0)
                port = uri.Scheme == "https" ? 443 : 80;

            try
            {
                using var client = CreateClient(uri);
                var result = client.BeginConnect(uri.DnsSafeHost, port, null, null);
                if (!result.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(timeoutMs)))
                    return false;

                client.EndConnect(result);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>In Unity, a TcpClient that is not told the address family only connects over IPv4.</summary>
        private static TcpClient CreateClient(Uri uri)
            => IPAddress.TryParse(uri.DnsSafeHost, out var address) ? new TcpClient(address.AddressFamily) : new TcpClient();

        private static byte[] BuildPrefaceAndSettings()
        {
            var preface = System.Text.Encoding.ASCII.GetBytes("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n");
            var buffer = new byte[preface.Length + 9];
            Buffer.BlockCopy(preface, 0, buffer, 0, preface.Length);
            // Empty SETTINGS frame: length=0 (3 bytes), type=0x04, flags=0x00, streamId=0 (4 bytes)
            buffer[preface.Length + 3] = 0x04;
            return buffer;
        }
    }
}
