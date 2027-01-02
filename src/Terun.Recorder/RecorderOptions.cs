// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Configuration, shared file-rotation policy, security validation, and per-backend stats snapshots.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Unity.FoxgloveSDK.Transport;
using Unity.RerunSDK.Core;

namespace Terun.Recorder
{
    /// <summary>Environment variable names aligned with existing Foxglove and Rerun SDK security settings.</summary>
    public static class RecorderEnvironment
    {
        public const string SharedTokenVariable = "FOXGLOVE_SHARED_TOKEN";
        public const string TlsPasswordVariable = "FOXGLOVE_CERTIFICATE_PASSWORD";
        public const string TlsPfxPathVariable = "FOXGLOVE_TLS_PFX";
        public const string RerunAuthTokenVariable = "UNITY2RERUN_LIVE_AUTH_TOKEN";
    }

    /// <summary>Shared size- and duration-based rotation rule used identically by MCAP and RRD outputs.</summary>
    public sealed class FileRotationPolicy
    {
        internal const long MaxDurationTicks = long.MaxValue / 100L;

        public string OutputDirectory { get; set; } = Path.Combine(".", "recordings");
        public string FilePrefix { get; set; } = "terun";
        public long MaxFileBytes { get; set; }
        public TimeSpan MaxFileDuration { get; set; } = TimeSpan.Zero;

        public long MaxFileDurationNs
        {
            get
            {
                if (MaxFileDuration <= TimeSpan.Zero)
                    return 0L;
                if (MaxFileDuration.Ticks > MaxDurationTicks)
                    throw new ArgumentOutOfRangeException(nameof(MaxFileDuration), "MaxFileDuration exceeds maximum nanosecond range.");
                return checked(MaxFileDuration.Ticks * 100L);
            }
        }

        public FileRotationPolicy Clone()
            => new FileRotationPolicy
            {
                OutputDirectory = OutputDirectory,
                FilePrefix = FilePrefix,
                MaxFileBytes = MaxFileBytes,
                MaxFileDuration = MaxFileDuration,
            };

        public void Validate()
        {
            if (MaxFileBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(MaxFileBytes), "MaxFileBytes cannot be negative.");
            if (MaxFileDuration < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(MaxFileDuration), "MaxFileDuration cannot be negative.");
            if (MaxFileDuration.Ticks > MaxDurationTicks)
                throw new ArgumentOutOfRangeException(nameof(MaxFileDuration), "MaxFileDuration exceeds maximum nanosecond range.");
            ValidateFilePrefix(FilePrefix);
        }

        public bool ShouldRotate(
            long fileStartNs,
            long currentSampleNs,
            long currentEstimatedBytes,
            long currentMessageCount)
        {
            if (currentMessageCount <= 0)
                return false;
            if (MaxFileBytes > 0 && currentEstimatedBytes >= MaxFileBytes)
                return true;
            var maxDurationNs = MaxFileDurationNs;
            if (maxDurationNs > 0 && currentSampleNs >= fileStartNs)
            {
                var elapsedNs = unchecked((ulong)(currentSampleNs - fileStartNs));
                if (elapsedNs >= (ulong)maxDurationNs)
                    return true;
            }
            return false;
        }

        public string NextSegmentPath(string extension, ref int segmentIndex, DateTime utcNow)
        {
            var dir = Path.GetFullPath(string.IsNullOrWhiteSpace(OutputDirectory) ? "." : OutputDirectory);
            Directory.CreateDirectory(dir);
            var prefix = ValidateFilePrefix(FilePrefix);
            var ext = extension.StartsWith(".", StringComparison.Ordinal) ? extension : "." + extension;
            var stamp = utcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            var rootPrefix = Path.TrimEndingDirectorySeparator(dir) + Path.DirectorySeparatorChar;
            var pathComparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            while (true)
            {
                segmentIndex++;
                var candidate = Path.GetFullPath(Path.Combine(dir, $"{prefix}_{stamp}_{segmentIndex:D6}{ext}"));
                if (!candidate.StartsWith(rootPrefix, pathComparison))
                    throw new ArgumentException("FilePrefix must stay within OutputDirectory.", nameof(FilePrefix));
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    return candidate;
            }
        }

        internal static string ValidateFilePrefix(string rawPrefix)
        {
            if (string.IsNullOrWhiteSpace(rawPrefix))
                return "terun";

            var trimmed = rawPrefix.Trim();
            if (trimmed == "." || trimmed == ".."
                || trimmed.Contains("..", StringComparison.Ordinal)
                || trimmed.IndexOf('/') >= 0
                || trimmed.IndexOf('\\') >= 0
                || trimmed.IndexOf(':') >= 0
                || trimmed.IndexOf('\0') >= 0)
            {
                throw new ArgumentException($"Invalid FilePrefix '{trimmed}': path separators, drive specifiers, and '..' are not allowed.", nameof(FilePrefix));
            }

            var invalidChars = Path.GetInvalidFileNameChars();
            if (trimmed.IndexOfAny(invalidChars) >= 0)
                throw new ArgumentException($"Invalid FilePrefix '{trimmed}': contains unsupported filename characters.", nameof(FilePrefix));

            return trimmed;
        }
    }

    /// <summary>Independent health and counter snapshot for one output backend.</summary>
    public sealed class RecorderBackendStats
    {
        public string Name { get; set; }
        public bool Enabled { get; set; }
        public bool IsRunning { get; set; }
        public bool IsFaulted { get; set; }
        public long Queued { get; set; }
        public long Written { get; set; }
        public long Dropped { get; set; }
        public long Errors { get; set; }
        public long FilesCompleted { get; set; }
        public string ActiveFilePath { get; set; }
        public string LastError { get; set; }

        public override string ToString()
        {
            var state = !Enabled ? "disabled" : IsFaulted ? "faulted" : IsRunning ? "running" : "stopped";
            var suffix = string.IsNullOrEmpty(LastError) ? string.Empty : $" lastError=\"{LastError}\"";
            return $"{Name}: state={state} queued={Queued} written={Written} dropped={Dropped} errors={Errors} files={FilesCompleted}{suffix}";
        }
    }

    /// <summary>Configuration for <see cref="RecorderHost"/> and CLI execution.</summary>
    public sealed class RecorderOptions
    {
        public bool EnableFoxgloveWs { get; set; }
        public bool EnableMcap { get; set; }
        public bool EnableRerunLive { get; set; }
        public bool EnableRerunRrd { get; set; }

        public string FoxgloveHost { get; set; } = "127.0.0.1";
        public int FoxglovePort { get; set; } = 8765;
        public string FoxgloveServerName { get; set; } = "TerunRecorder";
        public string FoxgloveSharedToken { get; set; } = string.Empty;
        public FoxgloveTlsOptions FoxgloveTls { get; set; }

        public string McapCompression { get; set; } = "zstd";
        public int McapChunkSizeBytes { get; set; } = 1024 * 1024;
        public Func<string, Stream> McapStreamFactory { get; set; }

        public string RerunApplicationId { get; set; } = "terun_recorder";
        public string RerunGrpcEndpoint { get; set; } = "rerun+http://127.0.0.1:9876/proxy";
        public string RerunAuthToken { get; set; }
        public string RerunExpectedServerCertSha256 { get; set; }
        public bool AllowInsecureRemoteRerunEndpoint { get; set; }
        public RerunRecordingCompression RerunCompression { get; set; } = RerunRecordingCompression.Lz4;
        public bool RerunWriteViewCoordinates { get; set; } = true;

        public FileRotationPolicy Rotation { get; set; } = new FileRotationPolicy();

        public bool EnableHostMetrics { get; set; } = true;
        public TimeSpan HostMetricsInterval { get; set; } = TimeSpan.FromSeconds(1);
        public List<string> InboundSubscriptions { get; set; } = new List<string>();

        public int MaxQueueMessagesPerOutput { get; set; } = 1024;
        public int ShutdownTimeoutMilliseconds { get; set; } = 10_000;
        public TimeSpan RunDuration { get; set; } = TimeSpan.Zero;
        public Func<long> ClockNs { get; set; }
        internal Func<string, string> RrdSegmentPathOverride { get; set; }
        internal Action<string> BeforeMcapFileOpen { get; set; }

        public RecorderOptions Clone()
        {
            return new RecorderOptions
            {
                EnableFoxgloveWs = EnableFoxgloveWs,
                EnableMcap = EnableMcap,
                EnableRerunLive = EnableRerunLive,
                EnableRerunRrd = EnableRerunRrd,
                FoxgloveHost = FoxgloveHost,
                FoxglovePort = FoxglovePort,
                FoxgloveServerName = FoxgloveServerName,
                FoxgloveSharedToken = FoxgloveSharedToken,
                FoxgloveTls = FoxgloveTls == null
                    ? null
                    : new FoxgloveTlsOptions
                    {
                        CertificatePfxPath = FoxgloveTls.CertificatePfxPath,
                        CertificatePassword = FoxgloveTls.CertificatePassword,
                    },
                McapCompression = McapCompression,
                McapChunkSizeBytes = McapChunkSizeBytes,
                McapStreamFactory = McapStreamFactory,
                RerunApplicationId = RerunApplicationId,
                RerunGrpcEndpoint = RerunGrpcEndpoint,
                RerunAuthToken = RerunAuthToken,
                RerunExpectedServerCertSha256 = RerunExpectedServerCertSha256,
                AllowInsecureRemoteRerunEndpoint = AllowInsecureRemoteRerunEndpoint,
                RerunCompression = RerunCompression,
                RerunWriteViewCoordinates = RerunWriteViewCoordinates,
                Rotation = (Rotation ?? new FileRotationPolicy()).Clone(),
                EnableHostMetrics = EnableHostMetrics,
                HostMetricsInterval = HostMetricsInterval,
                InboundSubscriptions = InboundSubscriptions == null
                    ? new List<string>()
                    : new List<string>(InboundSubscriptions),
                MaxQueueMessagesPerOutput = MaxQueueMessagesPerOutput,
                ShutdownTimeoutMilliseconds = ShutdownTimeoutMilliseconds,
                RunDuration = RunDuration,
                ClockNs = ClockNs,
                RrdSegmentPathOverride = RrdSegmentPathOverride,
                BeforeMcapFileOpen = BeforeMcapFileOpen,
            };
        }

        public void Validate()
        {
            if (!EnableFoxgloveWs && !EnableMcap && !EnableRerunLive && !EnableRerunRrd)
                throw new InvalidOperationException("At least one output must be enabled (foxglove-ws, mcap, rerun-live, or rerun-rrd).");

            if (MaxQueueMessagesPerOutput <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaxQueueMessagesPerOutput));
            if (ShutdownTimeoutMilliseconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(ShutdownTimeoutMilliseconds));
            if (HostMetricsInterval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(HostMetricsInterval));
            if (RunDuration < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(RunDuration));

            if (EnableFoxgloveWs && (FoxglovePort < 0 || FoxglovePort > 65535))
                throw new ArgumentOutOfRangeException(nameof(FoxglovePort), "FoxglovePort must be between 0 and 65535.");

            if (EnableMcap)
                McapCompression = NormalizeMcapCompression(McapCompression);

            if ((EnableRerunLive || EnableRerunRrd) && string.IsNullOrWhiteSpace(RerunApplicationId))
                throw new ArgumentException("RerunApplicationId cannot be empty when Rerun output is enabled.", nameof(RerunApplicationId));

            Rotation ??= new FileRotationPolicy();
            Rotation.Validate();

            if (InboundSubscriptions != null && InboundSubscriptions.Count > 0)
            {
                if (!EnableFoxgloveWs)
                {
                    throw new InvalidOperationException(
                        "Inbound subscriptions require Foxglove WebSocket output (--foxglove-ws). Rerun does not support inbound data.");
                }

                for (var i = 0; i < InboundSubscriptions.Count; i++)
                    InboundSubscriptions[i] = RecorderSample.NormalizeTopic(InboundSubscriptions[i]);
            }

            RecorderSecurityPolicy.Validate(this);
        }

        internal static string NormalizeMcapCompression(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;
            var trimmed = raw.Trim();
            if (string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            if (string.Equals(trimmed, "lz4", StringComparison.OrdinalIgnoreCase))
                return "lz4";
            if (string.Equals(trimmed, "zstd", StringComparison.OrdinalIgnoreCase))
                return "zstd";
            throw new ArgumentException($"Unsupported MCAP compression '{trimmed}' (expected 'none', '', 'lz4', or 'zstd').", nameof(McapCompression));
        }
    }

    /// <summary>Fail-closed security checks matching Plan 247 defaults for Foxglove WSS/token and Rerun TLS.</summary>
    public static class RecorderSecurityPolicy
    {
        public static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
                return false;
            var trimmed = host.Trim();
            if (ContainsWhitespace(trimmed))
                return false;

            if (trimmed.IndexOf('[') >= 0 || trimmed.IndexOf(']') >= 0)
            {
                if (!TryParseBracketedIpv6(trimmed, out var v6))
                    return false;
                return IPAddress.IsLoopback(v6);
            }

            if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;

            return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
        }

        public static string NormalizeFoxgloveBindHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
                return "127.0.0.1";

            var trimmed = host.Trim();
            if (ContainsWhitespace(trimmed))
                throw new ArgumentException("Foxglove bind host must not contain whitespace.", nameof(host));

            if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
                return "localhost";
            if (trimmed == "*")
                return "*";

            if (trimmed.IndexOf('[') >= 0 || trimmed.IndexOf(']') >= 0)
            {
                if (!TryParseBracketedIpv6(trimmed, out _))
                    throw new ArgumentException($"Unsupported Foxglove bind host '{trimmed}'.", nameof(host));
                return trimmed.Substring(1, trimmed.Length - 2);
            }

            if (!IPAddress.TryParse(trimmed, out _))
                throw new ArgumentException($"Unsupported Foxglove bind host '{trimmed}'. Use an IP address, localhost, 0.0.0.0, *, or ::.", nameof(host));

            return trimmed;
        }

        public static void Validate(RecorderOptions options)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            if (options.EnableFoxgloveWs)
            {
                var host = NormalizeFoxgloveBindHost(options.FoxgloveHost);
                if (!IsLoopbackHost(host))
                {
                    var hasCert = options.FoxgloveTls != null && !string.IsNullOrWhiteSpace(options.FoxgloveTls.CertificatePfxPath);
                    var hasToken = !string.IsNullOrWhiteSpace(options.FoxgloveSharedToken);
                    if (!hasCert)
                    {
                        throw new InvalidOperationException(
                            $"Refusing to listen on non-loopback host '{host}' without WSS TLS certificate (set --tls-pfx or {RecorderEnvironment.TlsPfxPathVariable}).");
                    }
                    if (!hasToken)
                    {
                        throw new InvalidOperationException(
                            $"Refusing to listen on non-loopback host '{host}' without a shared token (set {RecorderEnvironment.SharedTokenVariable}).");
                    }
                }
            }

            if (options.EnableRerunLive)
                ValidateRerunEndpoint(options.RerunGrpcEndpoint, options.AllowInsecureRemoteRerunEndpoint);
        }

        private static void ValidateRerunEndpoint(string uri, bool allowInsecureRemote)
        {
            if (string.IsNullOrWhiteSpace(uri))
                throw new ArgumentException("Rerun gRPC endpoint URI cannot be empty.", nameof(uri));
            if (ContainsWhitespace(uri))
                throw new ArgumentException("Rerun gRPC endpoint URI must not contain whitespace.", nameof(uri));
            if (uri.IndexOf('@') >= 0 || uri.IndexOf('?') >= 0 || uri.IndexOf('#') >= 0)
                throw new ArgumentException("Rerun gRPC endpoint URI must not contain userinfo, query, or fragment.", nameof(uri));

            var isSecure = uri.StartsWith("rerun+https://", StringComparison.Ordinal);
            var prefix = isSecure ? "rerun+https://" : "rerun+http://";
            if (!uri.StartsWith(prefix, StringComparison.Ordinal))
                throw new ArgumentException("Unsupported Rerun gRPC endpoint scheme (expected rerun+http:// or rerun+https://).", nameof(uri));

            var rest = uri.Substring(prefix.Length);
            var pathIdx = rest.IndexOf('/');
            var hostPort = pathIdx >= 0 ? rest.Substring(0, pathIdx) : rest;

            string host;
            string portText;
            if (hostPort.StartsWith("[", StringComparison.Ordinal))
            {
                var closeIdx = hostPort.IndexOf(']');
                if (closeIdx <= 1 || closeIdx + 2 >= hostPort.Length || hostPort[closeIdx + 1] != ':')
                    throw new ArgumentException("Invalid bracketed IPv6 host/port in Rerun gRPC endpoint.", nameof(uri));
                host = hostPort.Substring(0, closeIdx + 1);
                if (!TryParseBracketedIpv6(host, out _))
                    throw new ArgumentException("Bracketed host in Rerun gRPC endpoint must be a valid IPv6 literal.", nameof(uri));
                portText = hostPort.Substring(closeIdx + 2);
            }
            else
            {
                if (hostPort.IndexOf('[') >= 0 || hostPort.IndexOf(']') >= 0)
                    throw new ArgumentException("Invalid bracket syntax in Rerun gRPC endpoint host.", nameof(uri));
                var colonIdx = hostPort.IndexOf(':');
                if (colonIdx <= 0 || colonIdx != hostPort.LastIndexOf(':'))
                    throw new ArgumentException("Rerun gRPC endpoint must specify host:port (bracket IPv6 literals).", nameof(uri));
                host = hostPort.Substring(0, colonIdx);
                portText = hostPort.Substring(colonIdx + 1);
            }

            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port <= 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(uri), "Invalid port in Rerun gRPC endpoint (expected 1..65535).");
            }

            var httpUrl = (isSecure ? "https://" : "http://") + rest;
            if (!Uri.TryCreate(httpUrl, UriKind.Absolute, out var parsed)
                || !string.IsNullOrEmpty(parsed.UserInfo)
                || !string.IsNullOrEmpty(parsed.Query)
                || !string.IsNullOrEmpty(parsed.Fragment)
                || parsed.Port != port)
            {
                throw new ArgumentException("Invalid Rerun gRPC endpoint URI.", nameof(uri));
            }

            if (!isSecure && !IsLoopbackHost(host) && !allowInsecureRemote)
            {
                throw new InvalidOperationException(
                    $"Plaintext live transport to non-loopback Rerun host '{host}' is rejected by default. Use rerun+https:// or explicitly allow insecure remote endpoints.");
            }
        }

        private static bool TryParseBracketedIpv6(string text, out IPAddress address)
        {
            address = null;
            if (text.Length < 4 || text[0] != '[' || text[text.Length - 1] != ']')
                return false;
            var inner = text.Substring(1, text.Length - 2);
            if (inner.IndexOf('[') >= 0 || inner.IndexOf(']') >= 0 || ContainsWhitespace(inner))
                return false;
            return IPAddress.TryParse(inner, out address)
                   && address.AddressFamily == AddressFamily.InterNetworkV6;
        }

        private static bool ContainsWhitespace(string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsWhiteSpace(value[i]))
                    return true;
            }
            return false;
        }
    }
}
