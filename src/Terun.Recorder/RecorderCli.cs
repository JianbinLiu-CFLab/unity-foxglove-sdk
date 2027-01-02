// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Command-line parser for the headless dual-backend recorder.

using System;
using System.Globalization;
using Unity.FoxgloveSDK.Transport;
using Unity.RerunSDK.Core;

namespace Terun.Recorder
{
    /// <summary>Parses CLI arguments and environment variables into <see cref="RecorderOptions"/>.</summary>
    public static class RecorderCli
    {
        public static bool TryParse(
            string[] args,
            out RecorderOptions options,
            out bool showHelp,
            out string error,
            Func<string, string> getEnv = null)
        {
            getEnv ??= Environment.GetEnvironmentVariable;
            showHelp = false;
            error = null;
            options = new RecorderOptions
            {
                FoxgloveSharedToken = getEnv(RecorderEnvironment.SharedTokenVariable) ?? string.Empty,
                RerunAuthToken = getEnv(RecorderEnvironment.RerunAuthTokenVariable),
            };

            var pfxPath = getEnv(RecorderEnvironment.TlsPfxPathVariable);
            var pfxPassword = getEnv(RecorderEnvironment.TlsPasswordVariable) ?? string.Empty;

            for (var i = 0; i < (args?.Length ?? 0); i++)
            {
                var arg = args[i];
                switch (arg)
                {
                    case "-h":
                    case "--help":
                        showHelp = true;
                        return true;
                    case "--foxglove-ws":
                        options.EnableFoxgloveWs = true;
                        break;
                    case "--mcap":
                        options.EnableMcap = true;
                        break;
                    case "--rerun-live":
                        options.EnableRerunLive = true;
                        break;
                    case "--rerun-rrd":
                        options.EnableRerunRrd = true;
                        break;
                    case "--no-host-metrics":
                        options.EnableHostMetrics = false;
                        break;
                    case "--allow-insecure-remote-rerun":
                        options.AllowInsecureRemoteRerunEndpoint = true;
                        break;
                    case "--foxglove-host":
                        if (!TryNext(args, ref i, out var host, out error)) return false;
                        options.FoxgloveHost = host;
                        break;
                    case "--foxglove-port":
                        if (!TryNextInt(args, ref i, arg, out var port, out error)) return false;
                        options.FoxglovePort = port;
                        break;
                    case "--tls-pfx":
                        if (!TryNext(args, ref i, out pfxPath, out error)) return false;
                        break;
                    case "--mcap-compression":
                        if (!TryNext(args, ref i, out var mcapComp, out error)) return false;
                        try
                        {
                            options.McapCompression = RecorderOptions.NormalizeMcapCompression(mcapComp);
                        }
                        catch (ArgumentException ex)
                        {
                            error = ex.Message;
                            return false;
                        }
                        break;
                    case "--rerun-endpoint":
                        if (!TryNext(args, ref i, out var endpoint, out error)) return false;
                        options.RerunGrpcEndpoint = endpoint;
                        break;
                    case "--rerun-app-id":
                        if (!TryNext(args, ref i, out var appId, out error)) return false;
                        options.RerunApplicationId = appId;
                        break;
                    case "--rerun-compression":
                        if (!TryNext(args, ref i, out var rrdComp, out error)) return false;
                        if (string.Equals(rrdComp, "none", StringComparison.OrdinalIgnoreCase))
                            options.RerunCompression = RerunRecordingCompression.None;
                        else if (string.Equals(rrdComp, "lz4", StringComparison.OrdinalIgnoreCase))
                            options.RerunCompression = RerunRecordingCompression.Lz4;
                        else
                        {
                            error = $"Unsupported --rerun-compression value '{rrdComp}' (expected 'none' or 'lz4').";
                            return false;
                        }
                        break;
                    case "--output-dir":
                        if (!TryNext(args, ref i, out var outDir, out error)) return false;
                        options.Rotation.OutputDirectory = outDir;
                        break;
                    case "--file-prefix":
                        if (!TryNext(args, ref i, out var prefix, out error)) return false;
                        options.Rotation.FilePrefix = prefix;
                        break;
                    case "--max-file-bytes":
                        if (!TryNextLong(args, ref i, arg, out var maxBytes, out error)) return false;
                        options.Rotation.MaxFileBytes = maxBytes;
                        break;
                    case "--max-file-seconds":
                        if (!TryNextDuration(args, ref i, arg, maxNanosecondSafe: true, out var maxDuration, out error))
                            return false;
                        options.Rotation.MaxFileDuration = maxDuration;
                        break;
                    case "--metrics-interval-ms":
                        if (!TryNextInt(args, ref i, arg, out var intervalMs, out error)) return false;
                        if (intervalMs <= 0)
                        {
                            error = "--metrics-interval-ms must be positive.";
                            return false;
                        }
                        options.HostMetricsInterval = TimeSpan.FromMilliseconds(intervalMs);
                        break;
                    case "--duration-seconds":
                        if (!TryNextDuration(args, ref i, arg, maxNanosecondSafe: false, out var runDuration, out error))
                            return false;
                        options.RunDuration = runDuration;
                        break;
                    case "--subscribe":
                        if (!TryNext(args, ref i, out var topic, out error)) return false;
                        options.InboundSubscriptions.Add(topic);
                        break;
                    default:
                        error = $"Unknown option: {arg}";
                        return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(pfxPath))
            {
                options.FoxgloveTls = new FoxgloveTlsOptions
                {
                    CertificatePfxPath = pfxPath,
                    CertificatePassword = pfxPassword,
                };
            }

            return true;
        }

        public static string UsageText =>
            "Usage: Terun.Recorder [output switches] [options]\n" +
            "\nOutput switches (enable any combination; at least one required):\n" +
            "  --foxglove-ws                 Start Foxglove WebSocket server (default 127.0.0.1:8765)\n" +
            "  --mcap                        Record MCAP files\n" +
            "  --rerun-live                  Stream to live Rerun gRPC server (default rerun+http://127.0.0.1:9876/proxy)\n" +
            "  --rerun-rrd                   Record .rrd files\n" +
            "\nRotation & storage options:\n" +
            "  --output-dir <path>           Output directory for MCAP and .rrd files (default ./recordings)\n" +
            "  --file-prefix <name>          File prefix (default terun)\n" +
            "  --max-file-bytes <n>          Rotate files after <n> estimated bytes (0 = unlimited)\n" +
            "  --max-file-seconds <s>        Rotate files after <s> seconds (0 = unlimited)\n" +
            "  --mcap-compression <mode>     MCAP compression: none, lz4, or zstd (default zstd)\n" +
            "  --rerun-compression <mode>    RRD compression: none or lz4 (default lz4)\n" +
            "\nInput & runtime options:\n" +
            "  --metrics-interval-ms <ms>    Host metrics polling interval (default 1000)\n" +
            "  --no-host-metrics             Disable built-in CPU/memory/disk input\n" +
            "  --subscribe <topic>           Filter inbound client topics (requires --foxglove-ws)\n" +
            "  --duration-seconds <s>        Exit gracefully after <s> seconds (0 = run until Ctrl+C/SIGTERM)\n" +
            "\nSecurity options & environment:\n" +
            "  --foxglove-host <host>        Non-loopback requires WSS cert and shared token\n" +
            "  --foxglove-port <port>        Listening port (0 = ephemeral)\n" +
            "  --tls-pfx <path>              PFX cert path (or FOXGLOVE_TLS_PFX)\n" +
            "  --rerun-endpoint <url>        Rerun gRPC URL (remote requires TLS)\n" +
            "  --allow-insecure-remote-rerun Explicitly permit remote non-TLS Rerun gRPC\n" +
            "  Env: FOXGLOVE_SHARED_TOKEN, FOXGLOVE_TLS_PFX, FOXGLOVE_CERTIFICATE_PASSWORD, UNITY2RERUN_LIVE_AUTH_TOKEN\n";

        private static bool TryNext(string[] args, ref int i, out string value, out string error)
        {
            if (i + 1 >= args.Length)
            {
                value = null;
                error = $"Missing value for {args[i]}.";
                return false;
            }
            value = args[++i];
            error = null;
            return true;
        }

        private static bool TryNextInt(string[] args, ref int i, string flag, out int value, out string error)
        {
            value = 0;
            if (!TryNext(args, ref i, out var raw, out error))
                return false;
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                error = $"Invalid integer for {flag}: '{raw}'.";
                return false;
            }
            return true;
        }

        private static bool TryNextLong(string[] args, ref int i, string flag, out long value, out string error)
        {
            value = 0;
            if (!TryNext(args, ref i, out var raw, out error))
                return false;
            if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                error = $"Invalid integer for {flag}: '{raw}'.";
                return false;
            }
            return true;
        }

        private static bool TryNextDuration(
            string[] args,
            ref int i,
            string flag,
            bool maxNanosecondSafe,
            out TimeSpan value,
            out string error)
        {
            value = TimeSpan.Zero;
            if (!TryNext(args, ref i, out var raw, out error))
                return false;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                || double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                error = $"Invalid number for {flag}: '{raw}'.";
                return false;
            }
            if (seconds < 0)
            {
                error = $"{flag} cannot be negative.";
                return false;
            }

            var maxSeconds = maxNanosecondSafe
                ? FileRotationPolicy.MaxDurationTicks / (double)TimeSpan.TicksPerSecond
                : TimeSpan.MaxValue.TotalSeconds;
            if (seconds > maxSeconds)
            {
                error = $"{flag} exceeds supported duration range.";
                return false;
            }

            try
            {
                value = TimeSpan.FromSeconds(seconds);
                if (maxNanosecondSafe && value.Ticks > FileRotationPolicy.MaxDurationTicks)
                {
                    error = $"{flag} exceeds supported duration range.";
                    return false;
                }
                return true;
            }
            catch (OverflowException)
            {
                error = $"{flag} exceeds supported duration range.";
                return false;
            }
        }
    }
}
