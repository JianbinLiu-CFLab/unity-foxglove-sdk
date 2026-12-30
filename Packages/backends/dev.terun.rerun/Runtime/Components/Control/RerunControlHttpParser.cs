// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Control
// Purpose: Provides bounded, deadline-enforced HTTP parsing and request validation for the loopback control server.

#nullable disable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Unity.RerunSDK.Unity.Control
{
    /// <summary>
    /// Parsed loopback control HTTP request after framing and size validation.
    /// </summary>
    internal readonly struct RerunControlHttpRequest
    {
        public string Method { get; }
        public string RawTarget { get; }
        public string Path { get; }
        public string Query { get; }
        public Dictionary<string, string> Headers { get; }
        public string Body { get; }

        public RerunControlHttpRequest(
            string method,
            string rawTarget,
            string path,
            string query,
            Dictionary<string, string> headers,
            string body)
        {
            Method = method;
            RawTarget = rawTarget;
            Path = path;
            Query = query;
            Headers = headers;
            Body = body;
        }
    }

    /// <summary>
    /// Outcome of parsing one bounded control HTTP request.
    /// </summary>
    internal readonly struct RerunControlHttpParseResult
    {
        public bool IsSuccess { get; }
        public int ErrorStatus { get; }
        public string ErrorReason { get; }
        public string ErrorMessage { get; }
        public bool IsTimeout { get; }
        public bool IsOversized { get; }
        public RerunControlHttpRequest Request { get; }

        private RerunControlHttpParseResult(
            bool isSuccess,
            int errorStatus,
            string errorReason,
            string errorMessage,
            bool isTimeout,
            bool isOversized,
            RerunControlHttpRequest request)
        {
            IsSuccess = isSuccess;
            ErrorStatus = errorStatus;
            ErrorReason = errorReason;
            ErrorMessage = errorMessage;
            IsTimeout = isTimeout;
            IsOversized = isOversized;
            Request = request;
        }

        public static RerunControlHttpParseResult Success(RerunControlHttpRequest request) =>
            new(true, 200, "OK", "", false, false, request);

        public static RerunControlHttpParseResult Failure(
            int status,
            string reason,
            string message,
            bool isTimeout = false,
            bool isOversized = false) =>
            new(false, status, reason, message, isTimeout, isOversized, default);
    }

    /// <summary>
    /// Reads and validates HTTP/1.x control requests using strict byte caps and wall-clock deadlines.
    /// </summary>
    internal static class RerunControlHttpParser
    {
        public const int MaxRequestLineBytes = 2048;
        public const int MaxHeaderCount = 32;
        public const int MaxTotalHeaderBytes = 8192;
        public const int MaxBodyBytes = 16384;

        /// <summary>
        /// Reads a single HTTP request from the stream while enforcing line, header, body, and total time limits.
        /// </summary>
        public static RerunControlHttpParseResult ReadRequest(
            Stream stream,
            int totalDeadlineMs,
            int maxBodyBytes = MaxBodyBytes)
        {
            var bodyLimit = Math.Max(1, Math.Min(maxBodyBytes, MaxBodyBytes));
            var stopwatch = Stopwatch.StartNew();
            var buffered = new BufferedSocketReader(stream, stopwatch, Math.Max(50, totalDeadlineMs));

            if (!buffered.TryReadLine(MaxRequestLineBytes, out var requestLine, out var lineTooLong, out var timedOut))
            {
                if (timedOut)
                    return RerunControlHttpParseResult.Failure(408, "Request Timeout", "Request line timed out.", isTimeout: true);
                if (lineTooLong)
                    return RerunControlHttpParseResult.Failure(414, "URI Too Long", "Request line exceeds limit.", isOversized: true);
                return RerunControlHttpParseResult.Failure(400, "Bad Request", "Missing request line.");
            }

            if (string.IsNullOrWhiteSpace(requestLine))
                return RerunControlHttpParseResult.Failure(400, "Bad Request", "Missing request line.");

            var parts = requestLine.Split(' ');
            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
                return RerunControlHttpParseResult.Failure(400, "Bad Request", "Malformed request line.");

            var method = parts[0];
            var rawTarget = parts[1];
            var queryIndex = rawTarget.IndexOf('?');
            var path = queryIndex >= 0 ? rawTarget.Substring(0, queryIndex) : rawTarget;
            var query = queryIndex >= 0 ? rawTarget.Substring(queryIndex + 1) : "";

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var totalHeaderBytes = 0;
            var headerCount = 0;
            var hasContentLength = false;
            var contentLength = 0L;

            while (true)
            {
                var remainingHeaderBudget = MaxTotalHeaderBytes - totalHeaderBytes;
                if (remainingHeaderBudget <= 0)
                    return RerunControlHttpParseResult.Failure(431, "Request Header Fields Too Large", "Headers exceed maximum size.", isOversized: true);

                if (!buffered.TryReadLine(Math.Min(MaxRequestLineBytes, remainingHeaderBudget), out var line, out lineTooLong, out timedOut))
                {
                    if (timedOut)
                        return RerunControlHttpParseResult.Failure(408, "Request Timeout", "Request headers timed out.", isTimeout: true);
                    if (lineTooLong)
                        return RerunControlHttpParseResult.Failure(431, "Request Header Fields Too Large", "Header line exceeds limit.", isOversized: true);
                    return RerunControlHttpParseResult.Failure(400, "Bad Request", "Incomplete request headers.");
                }

                if (line.Length == 0)
                    break;

                totalHeaderBytes += line.Length + 2;
                headerCount++;
                if (headerCount > MaxHeaderCount || totalHeaderBytes > MaxTotalHeaderBytes)
                    return RerunControlHttpParseResult.Failure(431, "Request Header Fields Too Large", "Too many or oversized headers.", isOversized: true);

                var colon = line.IndexOf(':');
                if (colon <= 0)
                    return RerunControlHttpParseResult.Failure(400, "Bad Request", "Malformed request header.");

                var name = line.Substring(0, colon).Trim();
                var value = line.Substring(colon + 1).Trim();
                if (name.Length == 0)
                    return RerunControlHttpParseResult.Failure(400, "Bad Request", "Empty header name.");

                if (string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                    return RerunControlHttpParseResult.Failure(501, "Not Implemented", "Transfer-Encoding is not supported.");

                if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryParseStrictNonNegativeLong(value, out var parsedLength))
                        return RerunControlHttpParseResult.Failure(400, "Bad Request", "Invalid Content-Length header.");
                    if (hasContentLength)
                        return RerunControlHttpParseResult.Failure(400, "Bad Request", "Duplicate Content-Length header.");
                    hasContentLength = true;
                    contentLength = parsedLength;
                }
                else if (string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase) && headers.ContainsKey("Host"))
                {
                    return RerunControlHttpParseResult.Failure(400, "Bad Request", "Duplicate Host header.");
                }
                else if (!headers.ContainsKey(name))
                {
                    headers[name] = value;
                }
            }

            if (contentLength > bodyLimit)
                return RerunControlHttpParseResult.Failure(413, "Payload Too Large", "Request body exceeds maximum size.", isOversized: true);

            var body = "";
            if (contentLength > 0)
            {
                if (!buffered.TryReadExactBytes((int)contentLength, out var bodyBytes, out timedOut))
                {
                    if (timedOut)
                        return RerunControlHttpParseResult.Failure(408, "Request Timeout", "Request body timed out.", isTimeout: true);
                    return RerunControlHttpParseResult.Failure(400, "Bad Request", "Incomplete request body.");
                }

                body = System.Text.Encoding.UTF8.GetString(bodyBytes);
            }

            return RerunControlHttpParseResult.Success(
                new RerunControlHttpRequest(method, rawTarget, path, query, headers, body));
        }

        /// <summary>
        /// Validates that Host matches the bound loopback authority (defense against DNS rebinding).
        /// </summary>
        public static bool IsAllowedLoopbackHost(string hostHeader, int boundPort)
        {
            if (string.IsNullOrWhiteSpace(hostHeader))
                return false;

            var trimmed = hostHeader.Trim();
            return string.Equals(trimmed, $"127.0.0.1:{boundPort}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, $"localhost:{boundPort}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, $"[::1]:{boundPort}", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Validates that an optional Origin header matches the exact loopback origin.
        /// </summary>
        public static bool IsAllowedLoopbackOrigin(string originHeader, int boundPort)
        {
            if (string.IsNullOrEmpty(originHeader))
                return true;

            var trimmed = originHeader.Trim();
            return string.Equals(trimmed, $"http://127.0.0.1:{boundPort}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, $"http://localhost:{boundPort}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, $"http://[::1]:{boundPort}", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Validates that Content-Type specifies application/json.
        /// </summary>
        public static bool IsJsonContentType(string contentTypeHeader)
        {
            if (string.IsNullOrWhiteSpace(contentTypeHeader))
                return false;

            var mediaType = contentTypeHeader.Split(';')[0].Trim();
            return string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Extracts a query parameter value without external URI helpers.
        /// </summary>
        public static string TryGetQueryParam(string query, string key)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(key))
                return null;

            foreach (var pair in query.Split('&'))
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0)
                    continue;
                var name = Uri.UnescapeDataString(pair.Substring(0, eq));
                if (!string.Equals(name, key, StringComparison.Ordinal))
                    continue;
                return Uri.UnescapeDataString(pair.Substring(eq + 1));
            }

            return null;
        }

        /// <summary>
        /// Constant-time UTF-8 comparison for per-session capability tokens.
        /// </summary>
        public static bool FixedTimeTokenEquals(string expected, string provided)
        {
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(provided))
                return false;

            var expectedBytes = System.Text.Encoding.UTF8.GetBytes(expected);
            var providedBytes = System.Text.Encoding.UTF8.GetBytes(provided);
            var diff = expectedBytes.Length ^ providedBytes.Length;
            var maxLen = Math.Max(expectedBytes.Length, providedBytes.Length);
            for (var i = 0; i < maxLen; i++)
            {
                var a = i < expectedBytes.Length ? expectedBytes[i] : (byte)0;
                var b = i < providedBytes.Length ? providedBytes[i] : (byte)0;
                diff |= a ^ b;
            }

            return diff == 0;
        }

        /// <summary>
        /// Generates a 256-bit cryptographically random URL-safe hex session token.
        /// </summary>
        public static string GenerateSessionToken()
        {
            var bytes = new byte[32];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(bytes);
            var chars = new char[bytes.Length * 2];
            const string hex = "0123456789abcdef";
            for (var i = 0; i < bytes.Length; i++)
            {
                chars[i * 2] = hex[bytes[i] >> 4];
                chars[i * 2 + 1] = hex[bytes[i] & 0x0F];
            }

            return new string(chars);
        }

        private static bool TryParseStrictNonNegativeLong(string text, out long value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text))
                return false;

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9')
                    return false;
            }

            return long.TryParse(text, out value) && value >= 0;
        }

        private sealed class BufferedSocketReader
        {
            private readonly Stream _stream;
            private readonly Stopwatch _stopwatch;
            private readonly int _deadlineMs;
            private readonly byte[] _chunk = new byte[1024];
            private int _offset;
            private int _count;

            public BufferedSocketReader(Stream stream, Stopwatch stopwatch, int deadlineMs)
            {
                _stream = stream;
                _stopwatch = stopwatch;
                _deadlineMs = deadlineMs;
            }

            public bool TryReadLine(int maxBytes, out string line, out bool tooLong, out bool timedOut)
            {
                line = null;
                tooLong = false;
                timedOut = false;

                using var ms = new MemoryStream(128);
                while (true)
                {
                    if (!TryReadByte(out var b, out var eof, out timedOut))
                    {
                        if (timedOut)
                            return false;
                        if (eof && ms.Length > 0)
                            break;
                        return false;
                    }

                    if (b == (byte)'\n')
                        break;

                    if (ms.Length >= maxBytes)
                    {
                        tooLong = true;
                        return false;
                    }

                    ms.WriteByte(b);
                }

                var raw = ms.ToArray();
                var len = raw.Length;
                if (len > 0 && raw[len - 1] == (byte)'\r')
                    len--;

                line = System.Text.Encoding.ASCII.GetString(raw, 0, len);
                return true;
            }

            public bool TryReadExactBytes(int length, out byte[] buffer, out bool timedOut)
            {
                buffer = new byte[length];
                timedOut = false;
                var total = 0;

                while (total < length)
                {
                    if (_offset < _count)
                    {
                        var copy = Math.Min(length - total, _count - _offset);
                        Buffer.BlockCopy(_chunk, _offset, buffer, total, copy);
                        _offset += copy;
                        total += copy;
                        continue;
                    }

                    if (!Refill(out var eof, out timedOut))
                        return false;
                    if (eof)
                        return false;
                }

                return true;
            }

            private bool TryReadByte(out byte value, out bool eof, out bool timedOut)
            {
                value = 0;
                eof = false;
                timedOut = false;

                if (_offset >= _count)
                {
                    if (!Refill(out eof, out timedOut))
                        return false;
                }

                value = _chunk[_offset++];
                return true;
            }

            private bool Refill(out bool eof, out bool timedOut)
            {
                eof = false;
                timedOut = false;

                var remaining = _deadlineMs - (int)_stopwatch.ElapsedMilliseconds;
                if (remaining <= 0)
                {
                    timedOut = true;
                    return false;
                }

                try
                {
                    if (_stream.CanTimeout)
                        _stream.ReadTimeout = remaining;

                    var read = _stream.Read(_chunk, 0, _chunk.Length);
                    if (read <= 0)
                    {
                        eof = true;
                        return false;
                    }

                    _offset = 0;
                    _count = read;
                    return true;
                }
                catch (IOException ex) when (ex.InnerException is System.Net.Sockets.SocketException sock
                    && sock.SocketErrorCode == System.Net.Sockets.SocketError.TimedOut)
                {
                    timedOut = true;
                    return false;
                }
                catch (System.Net.Sockets.SocketException sock)
                    when (sock.SocketErrorCode == System.Net.Sockets.SocketError.TimedOut)
                {
                    timedOut = true;
                    return false;
                }
            }
        }
    }
}
