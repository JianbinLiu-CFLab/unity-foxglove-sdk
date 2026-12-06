// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>Runtime options for the optional Unity replay cursor endpoint.</summary>
    public readonly partial struct UnityReplayCursorEndpointOptions
    {
        /// <summary>Whether the endpoint should listen.</summary>
        public bool Enabled { get; }

        /// <summary>Host to bind. Defaults to loopback.</summary>
        public string Host { get; }

        /// <summary>TCP port to bind.</summary>
        public int Port { get; }

        /// <summary>HTTP path accepted by the endpoint.</summary>
        public string Path { get; }

        /// <summary>Optional bearer token. Empty disables token checks.</summary>
        public string BearerToken { get; }

        /// <summary>Maximum accepted request body size in bytes.</summary>
        public int MaxBodyBytes { get; }

        /// <summary>Browser origins allowed to call the loopback endpoint.</summary>
        public IReadOnlyList<string> AllowedCorsOrigins { get; }

        /// <summary>Create endpoint options.</summary>
        public UnityReplayCursorEndpointOptions(
            bool enabled,
            string host,
            int port,
            string path,
            string bearerToken,
            int maxBodyBytes)
            : this(enabled, host, port, path, bearerToken, maxBodyBytes, DefaultAllowedCorsOrigins)
        {
        }

        /// <summary>Create endpoint options with an explicit browser-origin allow-list.</summary>
        public UnityReplayCursorEndpointOptions(
            bool enabled,
            string host,
            int port,
            string path,
            string bearerToken,
            int maxBodyBytes,
            IEnumerable<string> allowedCorsOrigins)
        {
            Enabled = enabled;
            Host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
            Port = port;
            Path = NormalizePath(path);
            BearerToken = bearerToken ?? string.Empty;
            MaxBodyBytes = maxBodyBytes > 0 ? maxBodyBytes : Default.MaxBodyBytes;
            AllowedCorsOrigins = NormalizeAllowedCorsOrigins(allowedCorsOrigins);
        }

        /// <summary>Return true when this host is safe for the default loopback-only endpoint.</summary>
        public bool IsLoopbackAllowedHost(string host)
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return "/v1/replay-cursor";
            }

            return path.StartsWith("/", StringComparison.Ordinal) ? path : "/" + path;
        }

        private static IReadOnlyList<string> NormalizeAllowedCorsOrigins(IEnumerable<string> origins)
        {
            var result = new List<string>();
            if (origins != null)
            {
                foreach (var origin in origins)
                {
                    if (string.IsNullOrWhiteSpace(origin))
                    {
                        continue;
                    }

                    result.Add(origin.Trim().TrimEnd('/'));
                }
            }

            return result.Count == 0 ? DefaultAllowedCorsOrigins : result;
        }
    }

    /// <summary>Result returned by the runtime queue handler used by the endpoint.</summary>
    public readonly struct UnityReplayCursorEndpointQueueResult
    {
        /// <summary>Whether the cursor was accepted or intentionally ignored as a duplicate.</summary>
        public bool Success { get; }

        /// <summary>Human-readable status message.</summary>
        public string Message { get; }

        /// <summary>Create a queue result.</summary>
        public UnityReplayCursorEndpointQueueResult(bool success, string message)
        {
            Success = success;
            Message = message ?? string.Empty;
        }
    }

    public sealed partial class UnityReplayCursorEndpoint
    {
        private readonly Func<long> _readProgressTimestamp;
        private readonly long _progressTimestampFrequency;

        /// <summary>Create an endpoint with an optional logger.</summary>
        public UnityReplayCursorEndpoint(IFoxgloveLogger logger = null)
            : this(logger, null, 0)
        {
        }

        internal UnityReplayCursorEndpoint(
            IFoxgloveLogger logger, Func<long> readProgressTimestamp, long progressTimestampFrequency)
        {
            _logger = logger;
            _readProgressTimestamp = readProgressTimestamp;
            _progressTimestampFrequency = progressTimestampFrequency;
        }

        /// <summary>Start listening if options are enabled.</summary>
        public void Start(
            UnityReplayCursorEndpointOptions options,
            Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult> queue,
            Func<ReplayCursorState> stateProvider = null)
        {
            lock (_lifecycleGate)
            {
                ReapRetiredGenerationsNoLock();
                if (!options.Enabled)
                {
                    StopNoLock();
                    return;
                }

                if (!options.IsLoopbackAllowedHost(options.Host))
                {
                    throw new InvalidOperationException("Replay cursor endpoint only supports loopback hosts by default.");
                }

                if (queue == null)
                {
                    throw new ArgumentNullException(nameof(queue));
                }

                var currentGeneration = _generation;
                if (currentGeneration?.Worker != null
                    && currentGeneration.Worker != Thread.CurrentThread
                    && currentGeneration.Worker.IsAlive
                    && _retiringGenerations.Count >= MaxRetiringGenerations)
                {
                    throw new InvalidOperationException(
                        RetirementCapacityExceededMessage);
                }

                StopNoLock();

                var listener = new HttpListener();
                listener.Prefixes.Add($"http://{options.Host}:{options.Port}/");
                try
                {
                    listener.Start();
                    var generation = new WorkerGeneration(
                        listener, options, queue, stateProvider, _readProgressTimestamp, _progressTimestampFrequency);
                    generation.Worker = new Thread(() => ListenLoop(generation))
                    {
                        IsBackground = true,
                        Name = "Unity replay cursor endpoint"
                    };

                    _generation = generation;
                    _running = true;
                    try
                    {
                        generation.Worker.Start();
                        SpinWait.SpinUntil(() => generation.Started);
                    }
                    catch
                    {
                        _running = false;
                        _generation = null;
                        generation.RequestStop();
                        generation.GenerationLease.Revoke();
                        throw;
                    }
                }
                catch
                {
                    try
                    {
                        listener.Close();
                    }
                    catch
                    {
                        // Preserve the original startup failure.
                    }
                    throw;
                }
            }
        }
    }
}
