// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport/WebSocket
// Purpose: RFC 6455 HTTP upgrade handshake handling for managed WebSocket
// transports, including subprotocol, token, and browser Origin checks.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;

namespace Unity.FoxgloveSDK.Transport
{
    /// <summary>Handles the HTTP upgrade handshake before a connection enters WebSocket framing.</summary>
    internal sealed class WsHandshakeHandler
    {
        private const int MaxHandshakeLineBytes = 8192;
        private const int MaxHandshakeHeaders = 100;
        private static readonly byte[] UpgradeRequiredResponse =
            Encoding.ASCII.GetBytes("HTTP/1.1 426 Upgrade Required\r\nSec-WebSocket-Version: 13\r\n\r\n");
        private static readonly byte[] ForbiddenResponse =
            Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\n\r\n");
        private static readonly byte[] UnauthorizedResponse =
            Encoding.ASCII.GetBytes("HTTP/1.1 401 Unauthorized\r\n\r\n");
        private static readonly byte[] BadRequestResponse =
            Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\n\r\n");
        private static readonly byte[] ServiceUnavailableResponse =
            Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\n\r\n");
        private static readonly ThreadLocal<SHA1> AcceptKeySha1 = new(SHA1.Create);

        private readonly ManagedWebSocketOptions _options;
        private readonly IFoxgloveLogger _logger;
        private readonly HashSet<string> _allowedOrigins;
        private readonly object _allowedOriginsLock;

        public WsHandshakeHandler(
            ManagedWebSocketOptions options,
            HashSet<string> allowedOrigins,
            object allowedOriginsLock,
            IFoxgloveLogger logger)
        {
            _options = options ?? new ManagedWebSocketOptions();
            _allowedOrigins = allowedOrigins ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _allowedOriginsLock = allowedOriginsLock ?? _allowedOrigins;
            _logger = logger ?? new ConsoleLogger();
        }

        /// <summary>Parse and complete the opening handshake per RFC 6455.</summary>
        public (bool accepted, string subprotocol) Handshake(Stream stream, Func<bool> canAcceptClient = null)
        {
            string requestLine;
            try { requestLine = HttpRequestSyntax.ReadLine(stream, MaxHandshakeLineBytes); }
            catch (InvalidDataException) { return (false, null); }
            if (string.IsNullOrEmpty(requestLine))
                return (false, null);

            var parts = requestLine.Split(' ');
            if (parts.Length != 3 || parts[0] != "GET" || !string.Equals(parts[2], "HTTP/1.1", StringComparison.Ordinal))
                return (false, null);
            var requestTarget = parts[1];

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string line;
            var headerCount = 0;
            while (true)
            {
                try { line = HttpRequestSyntax.ReadLine(stream, MaxHandshakeLineBytes); }
                catch (InvalidDataException) { return (false, null); }
                if (string.IsNullOrEmpty(line))
                    break;
                headerCount++;
                if (headerCount > MaxHandshakeHeaders)
                    return (false, null);

                var colon = HttpRequestSyntax.FieldSeparator(line);
                if (colon < 0)
                    return (false, null);
                var headerName = line.Substring(0, colon);
                if (headers.ContainsKey(headerName))
                    return (false, null);
                headers.Add(headerName, line.Substring(colon + 1).Trim(' ', '\t'));
            }

            if (!headers.ContainsKey("Host"))
            {
                WriteResponse(stream, BadRequestResponse);
                return (false, null);
            }

            if (!headers.TryGetValue("Connection", out var conn) ||
                !ContainsUpgradeToken(conn))
            {
                WriteResponse(stream, BadRequestResponse);
                return (false, null);
            }

            if (!headers.TryGetValue("Upgrade", out var upgrade) ||
                !upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase))
            {
                WriteResponse(stream, BadRequestResponse);
                return (false, null);
            }

            if (!headers.TryGetValue("Sec-WebSocket-Key", out var wsKey))
            {
                WriteResponse(stream, BadRequestResponse);
                return (false, null);
            }

            if (!IsValidWebSocketKey(wsKey))
            {
                WriteResponse(stream, BadRequestResponse);
                return (false, null);
            }

            if (!headers.TryGetValue("Sec-WebSocket-Version", out var version)
                || !version.Equals("13", StringComparison.Ordinal))
            {
                WriteResponse(stream, UpgradeRequiredResponse);
                return (false, null);
            }

            // file:// and the opaque "null" origin come from local file contexts
            // such as Foxglove Desktop and saved local HTML tools.
            if (headers.TryGetValue("Origin", out var origin) && !string.IsNullOrEmpty(origin)
                && !IsAllowedFileOrigin(origin)
                && !(string.Equals(origin, "null", StringComparison.Ordinal)
                    && _options.AllowOpaqueOrigin
                    && _options.RequireToken)
                && !IsOriginAllowed(origin))
            {
                _logger.LogWarning(
                    $"Rejected WebSocket Origin '{origin}'. Add it to allowed origins to permit browser clients.");
                WriteResponse(stream, ForbiddenResponse);
                return (false, null);
            }

            if (_options.RequireToken)
            {
                var token = ManagedWebSocketOptions.GetQueryParameter(requestTarget, "token");
                if (!_options.IsTokenAccepted(token))
                {
                    _logger.LogWarning(token == null
                        ? "Rejected WebSocket client with missing token."
                        : "Rejected WebSocket client with invalid token.");
                    WriteResponse(stream, UnauthorizedResponse);
                    return (false, null);
                }
            }

            var selected = SelectSubprotocol(headers);
            if (selected == null)
            {
                _logger.LogError("Client connected without accepted subprotocol, closing.");
                WriteResponse(stream, BadRequestResponse);
                return (false, null);
            }

            if (canAcceptClient != null && !canAcceptClient())
            {
                WriteResponse(stream, ServiceUnavailableResponse);
                return (false, null);
            }

            var acceptKey = ComputeAcceptKey(wsKey);
            var response = new StringBuilder();
            response.Append("HTTP/1.1 101 Switching Protocols\r\n");
            response.Append("Upgrade: websocket\r\n");
            response.Append("Connection: Upgrade\r\n");
            response.Append($"Sec-WebSocket-Accept: {acceptKey}\r\n");
            response.Append($"Sec-WebSocket-Protocol: {selected}\r\n");
            response.Append("\r\n");

            WriteResponse(stream, response.ToString());
            return (true, selected);
        }

        private static string SelectSubprotocol(IReadOnlyDictionary<string, string> headers)
        {
            if (!headers.TryGetValue("Sec-WebSocket-Protocol", out var clientProtocols))
                return null;

            string selected = null;
            var start = 0;
            while (start <= clientProtocols.Length)
            {
                var comma = clientProtocols.IndexOf(',', start);
                var end = comma >= 0 ? comma : clientProtocols.Length;
                while (start < end && char.IsWhiteSpace(clientProtocols[start]))
                    start++;
                while (end > start && char.IsWhiteSpace(clientProtocols[end - 1]))
                    end--;

                var length = end - start;
                foreach (var accepted in Subprotocol.Accepted)
                {
                    if (length == accepted.Length
                        && string.Compare(clientProtocols, start, accepted, 0, length, StringComparison.Ordinal) == 0)
                    {
                        // The newest protocol wins; the others keep the client's order.
                        if (accepted == Subprotocol.SdkV1_1)
                            return accepted;
                        selected ??= accepted;
                    }
                }

                if (comma < 0)
                    break;
                start = comma + 1;
            }

            return selected;
        }

        private bool IsOriginAllowed(string origin)
        {
            lock (_allowedOriginsLock) return _allowedOrigins.Contains(origin);
        }

        private static bool IsAllowedFileOrigin(string origin)
        {
            return string.Equals(origin, "file://", StringComparison.OrdinalIgnoreCase)
                ;
        }

        /// <summary>Compute the Sec-WebSocket-Accept response value per RFC 6455 section 4.2.2.</summary>
        private static string ComputeAcceptKey(string wsKey)
        {
            const string magic = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
            var sha1 = AcceptKeySha1.Value;
            var hash = sha1.ComputeHash(Encoding.ASCII.GetBytes(wsKey + magic));
            return Convert.ToBase64String(hash);
        }

        /// <summary>
        /// Return true only when the HTTP Connection field contains the exact
        /// case-insensitive token <c>Upgrade</c>.  A substring such as
        /// <c>NotUpgrade</c> is not an upgrade directive.
        /// </summary>
        private static bool ContainsUpgradeToken(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            var start = 0;
            while (start <= value.Length)
            {
                var comma = value.IndexOf(',', start);
                var end = comma >= 0 ? comma : value.Length;
                var token = value.Substring(start, end - start).Trim();
                if (token.Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (comma < 0)
                    break;
                start = comma + 1;
            }

            return false;
        }

        /// <summary>Validate the RFC 6455 16-byte nonce and its canonical Base64 form.</summary>
        private static bool IsValidWebSocketKey(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 24)
                return false;

            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsWhiteSpace(value[i]))
                    return false;
            }

            try
            {
                var decoded = Convert.FromBase64String(value);
                return decoded.Length == 16
                    && string.Equals(Convert.ToBase64String(decoded), value, StringComparison.Ordinal);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static void WriteResponse(Stream stream, string response)
        {
            var bytes = Encoding.ASCII.GetBytes(response);
            WriteResponse(stream, bytes);
        }

        private static void WriteResponse(Stream stream, byte[] bytes)
        {
            stream.Write(bytes, 0, bytes.Length);
        }

        /// <summary>
        /// Send the capacity response for a TCP client rejected before a
        /// handshake handler can be scheduled.  Keeping the response in this
        /// class ensures all admission rejection paths use the same HTTP
        /// status and connection policy.
        /// </summary>
        internal static void WriteCapacityResponse(Stream stream)
        {
            WriteResponse(stream, ServiceUnavailableResponse);
        }
    }

    internal static class HttpRequestSyntax
    {
        internal static int FieldSeparator(string line)
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
                return -1;
            for (var i = 0; i < colon; i++)
            {
                char c = line[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
                      || "!#$%&'*+-.^_`|~".IndexOf(c) >= 0))
                    return -1;
            }
            return colon;
        }

        internal static string ReadLine(Stream stream, int maxBytes)
        {
            var line = new StringBuilder();
            for (var count = 0; count < maxBytes; count++)
            {
                var value = stream.ReadByte();
                if (value == '\r')
                {
                    if (count + 1 < maxBytes && stream.ReadByte() == '\n')
                        return line.ToString();
                    throw new InvalidDataException("HTTP request contains a bare carriage return or an overlong line.");
                }
                if ((value < 32 && value != '\t') || value == 127)
                    throw new InvalidDataException("HTTP request contains an incomplete or invalid line.");
                line.Append((char)value);
            }
            throw new InvalidDataException("HTTP request line exceeds maximum length.");
        }
    }
}
