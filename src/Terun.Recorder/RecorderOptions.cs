// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Configuration, shared file-rotation policy, security validation, and per-backend stats snapshots.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using Unity.FoxgloveSDK.Transport;
using Unity.RerunSDK.Core;

namespace Terun.Recorder
{
    /// <summary>Environment variable names read by default security checks.</summary>
    public static class RecorderEnvironment
    {
        public const string SharedTokenVariable = "TERUN_RECORDER_TOKEN";
        public const string TlsPfxPathVariable = "TERUN_RECORDER_TLS_PFX";
        public const string TlsPasswordVariable = "TERUN_RECORDER_TLS_PASSWORD";
        public const string RerunAuthTokenVariable = "UNITY2RERUN_LIVE_AUTH_TOKEN";
    }

    /// <summary>Shared size- and duration-based rotation rule used identically by MCAP and RRD outputs.</summary>
    public sealed class FileRotationPolicy
    {
        public string OutputDirectory { get; set; } = Path.Combine(".", "recordings");
        public string FilePrefix { get; set; } = "terun";
        public long MaxFileBytes { get; set; }
        public TimeSpan MaxFileDuration { get; set; } = TimeSpan.Zero;

        public long MaxFileDurationNs => MaxFileDuration > TimeSpan.Zero
            ? checked((long)MaxFileDuration.TotalMilliseconds * 1_000_000L)
            : 0L;

        public void Validate()
        {
            if (MaxFileBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(MaxFileBytes), "MaxFileBytes cannot be negative.");
            if (MaxFileDuration < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(MaxFileDuration), "MaxFileDuration cannot be negative.");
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
            if (maxDurationNs > 0 && currentSampleNs >= fileStartNs && (currentSampleNs - fileStartNs) >= maxDurationNs)
                return true;
            return false;
        }

        public string NextSegmentPath(string extension, ref int segmentIndex, DateTime utcNow)
        {
            var dir = Path.GetFullPath(string.IsNullOrWhiteSpace(OutputDirectory) ? "." : OutputDirectory);
            Directory.CreateDirectory(dir);
            var prefix = string.IsNullOrWhiteSpace(FilePrefix) ? "terun" : FilePrefix.Trim();
            var ext = extension.StartsWith(".", StringComparison.Ordinal) ? extension : "." + extension;
            var stamp = utcNow.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);

            while (true)
            {
                segmentIndex++;
                var candidate = Path.Combine(dir, $"{prefix}_{stamp}_{segmentIndex:D6}{ext}");
                if (!File.Exists(candidate))
                    return candidate;
            }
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

            Rotation ??= new FileRotationPolicy();
            Rotation.Validate();

            if (!EnableFoxgloveWs && InboundSubscriptions != null && InboundSubscriptions.Count > 0)
            {
                throw new InvalidOperationException(
                    "Inbound subscriptions require Foxglove WebSocket output (--foxglove-ws). Rerun does not support inbound data.");
            }

            RecorderSecurityPolicy.Validate(this);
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
            if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
                trimmed = trimmed.Substring(1, trimmed.Length - 2);
            if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;
            return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
        }

        public static void Validate(RecorderOptions options)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            if (options.EnableFoxgloveWs)
            {
                var host = string.IsNullOrWhiteSpace(options.FoxgloveHost) ? "127.0.0.1" : options.FoxgloveHost.Trim();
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
            {
                ValidateRerunEndpoint(options.RerunGrpcEndpoint, options.AllowInsecureRemoteRerunEndpoint);
            }
        }

        private static void ValidateRerunEndpoint(string uri, bool allowInsecureRemote)
        {
            if (string.IsNullOrWhiteSpace(uri))
                throw new ArgumentException("Rerun gRPC endpoint URI cannot be empty.", nameof(uri));

            var isSecure = uri.StartsWith("rerun+https://", StringComparison.Ordinal);
            var prefix = isSecure ? "rerun+https://" : "rerun+http://";
            if (!uri.StartsWith(prefix, StringComparison.Ordinal))
                throw new ArgumentException($"Unsupported Rerun gRPC endpoint scheme: {uri}");

            var rest = uri.Substring(prefix.Length);
            var pathIdx = rest.IndexOf('/');
            var hostPort = pathIdx >= 0 ? rest.Substring(0, pathIdx) : rest;
            var colonIdx = hostPort.LastIndexOf(':');
            if (colonIdx < 0)
                throw new ArgumentException($"Missing port in Rerun gRPC endpoint: {uri}");

            var host = hostPort.Substring(0, colonIdx);
            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException($"Missing host in Rerun gRPC endpoint: {uri}");

            if (!int.TryParse(hostPort.Substring(colonIdx + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var port))
                throw new ArgumentException($"Invalid port in Rerun gRPC endpoint: {uri}");
            if (port <= 0 || port > 65535)
                throw new ArgumentOutOfRangeException(nameof(uri), $"Invalid port in Rerun gRPC endpoint: {uri}");

            if (!isSecure && !IsLoopbackHost(host) && !allowInsecureRemote)
            {
                throw new InvalidOperationException(
                    $"Plaintext live transport to non-loopback Rerun host '{host}' is rejected by default. Use rerun+https:// or explicitly allow insecure remote endpoints.");
            }
        }
    }
}
