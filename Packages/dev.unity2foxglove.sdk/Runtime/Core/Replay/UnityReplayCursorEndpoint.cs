// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Replay
// Purpose: Optional loopback HTTP endpoint for Foxglove extension cursor metadata.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    public readonly partial struct UnityReplayCursorEndpointOptions
    {
        private static readonly string[] DefaultAllowedCorsOrigins =
        {
            "https://app.foxglove.dev",
            "https://studio.foxglove.dev"
        };

        /// <summary>Default disabled, loopback-only endpoint settings.</summary>
        public static readonly UnityReplayCursorEndpointOptions Default =
            new UnityReplayCursorEndpointOptions(false, "127.0.0.1", 8892, "/v1/replay-cursor", string.Empty, 2048);
    }

    /// <summary>
    /// Small loopback HTTP server for Phase139D cursor metadata. The endpoint
    /// never touches Unity objects directly; it only validates and forwards
    /// parsed requests to the runtime-owned queue handler.
    /// </summary>
    public sealed partial class UnityReplayCursorEndpoint : IDisposable
    {
        private const int WorkerJoinTimeoutMilliseconds = 500;
        private const int MaxRetiringGenerations = 1;
        private const string RetirementCapacityExceededMessage =
            "Replay cursor endpoint retirement capacity is exhausted; the current generation remains active.";

        private static readonly byte[] AcceptedCursorResponseBytes =
            Encoding.UTF8.GetBytes("{\"accepted\":true,\"message\":\"Cursor accepted.\"}");
        private static readonly byte[] DuplicateCursorResponseBytes =
            Encoding.UTF8.GetBytes("{\"accepted\":false,\"message\":\"Duplicate cursor ignored.\"}");

        private readonly struct CorsDecision
        {
            public CorsDecision(bool allowed, string responseOrigin)
            {
                Allowed = allowed;
                ResponseOrigin = responseOrigin ?? string.Empty;
            }

            public bool Allowed { get; }

            public string ResponseOrigin { get; }
        }

        private sealed class WorkerGeneration
        {
            private int _stopRequested;
            private int _started;

            public WorkerGeneration(
                HttpListener listener,
                UnityReplayCursorEndpointOptions options,
                Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult> queue,
                Func<ReplayCursorState> stateProvider,
                Func<long> readProgressTimestamp,
                long progressTimestampFrequency)
            {
                Listener = listener ?? throw new ArgumentNullException(nameof(listener));
                Options = options;
                Queue = queue ?? throw new ArgumentNullException(nameof(queue));
                StateProvider = stateProvider;
                GenerationLease = new ReplayCursorGenerationLease(
                    new ExternalReplayCursorProgress(readProgressTimestamp, progressTimestampFrequency));
            }

            public HttpListener Listener { get; }
            public UnityReplayCursorEndpointOptions Options { get; }
            public Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult> Queue { get; }
            public Func<ReplayCursorState> StateProvider { get; }
            public ReplayCursorGenerationLease GenerationLease { get; }
            public Thread Worker { get; set; }
            public bool StopRequested => Volatile.Read(ref _stopRequested) != 0;
            public bool Started => Volatile.Read(ref _started) != 0;

            public void RequestStop() => Interlocked.Exchange(ref _stopRequested, 1);

            public void MarkStarted() => Volatile.Write(ref _started, 1);
        }

        private readonly IFoxgloveLogger _logger;
        private readonly object _lifecycleGate = new object();
        private readonly List<WorkerGeneration> _retiringGenerations = new List<WorkerGeneration>();
        private volatile WorkerGeneration _generation;
        private volatile bool _running;

        /// <summary>Whether the endpoint is currently listening.</summary>
        public bool IsRunning => _running;

        /// <summary>Number of generations still being retired after a bounded stop wait.</summary>
        internal int RetiringGenerationCount
        {
            get
            {
                lock (_lifecycleGate)
                {
                    ReapRetiredGenerationsNoLock();
                    return _retiringGenerations.Count;
                }
            }
        }

        /// <summary>Stop listening and release the socket.</summary>
        public void Stop()
        {
            lock (_lifecycleGate)
            {
                StopNoLock();
            }
        }

        private void StopNoLock()
        {
            ReapRetiredGenerationsNoLock();
            _running = false;
            var generation = _generation;
            if (generation == null)
            {
                return;
            }

            generation.RequestStop();
            generation.GenerationLease.Revoke();

            try
            {
                generation.Listener.Stop();
            }
            catch
            {
                // Stop is best-effort during Unity lifecycle teardown.
            }

            try
            {
                generation.Listener.Close();
            }
            catch
            {
                // Close is best-effort during Unity lifecycle teardown.
            }

            var workerRetired = generation.Worker == null
                || generation.Worker == Thread.CurrentThread
                || !generation.Worker.IsAlive
                || generation.Worker.Join(WorkerJoinTimeoutMilliseconds);
            var movedToRetiring = false;
            if (!workerRetired && _retiringGenerations.Count < MaxRetiringGenerations)
            {
                _retiringGenerations.Add(generation);
                movedToRetiring = true;
                _logger?.LogWarning(
                    "Replay cursor endpoint worker did not retire within the bounded stop wait.");
            }
            else if (!workerRetired)
            {
                _logger?.LogWarning(RetirementCapacityExceededMessage);
            }

            if (workerRetired || movedToRetiring)
            {
                _generation = null;
            }
        }

        private void ReapRetiredGenerationsNoLock()
        {
            for (var i = _retiringGenerations.Count - 1; i >= 0; i--)
            {
                var worker = _retiringGenerations[i].Worker;
                if (worker == null || !worker.IsAlive)
                {
                    _retiringGenerations.RemoveAt(i);
                }
            }
        }

        private void ListenLoop(WorkerGeneration generation)
        {
            try
            {
                while (!generation.StopRequested)
                {
                    HttpListenerContext context = null;
                    try
                    {
                        try
                        {
                            var contextTask = generation.Listener.GetContextAsync();
                            generation.MarkStarted();
                            context = contextTask.GetAwaiter().GetResult();
                        }
                        catch (NotSupportedException)
                        {
                            generation.MarkStarted();
                            context = generation.Listener.GetContext();
                        }
                        if (context != null)
                        {
                            if (generation.StopRequested)
                            {
                                return;
                            }

                            Handle(generation, context);
                        }
                    }
                    catch (HttpListenerException)
                    {
                        return;
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        generation.MarkStarted();
                        if (generation.StopRequested)
                        {
                            return;
                        }

                        _logger?.LogWarning("Replay cursor endpoint request failed: " + ex.Message);
                        if (context != null)
                        {
                            var cors = ResolveCors(generation, context.Request);
                            TryWrite(context, 500, "{\"error\":\"internal error\"}", cors);
                        }
                    }
                }
            }
            finally
            {
                generation.MarkStarted();
                if (Interlocked.CompareExchange(
                        ref _generation,
                        null,
                        generation)
                    == generation)
                {
                    _running = false;
                }
            }
        }

        private void Handle(WorkerGeneration generation, HttpListenerContext context)
        {
            var options = generation.Options;
            var cors = ResolveCors(generation, context.Request);
            if (!IPAddress.IsLoopback(context.Request.RemoteEndPoint.Address))
            {
                TryWrite(context, 403, "{\"error\":\"loopback only\"}", cors);
                return;
            }

            if (!string.Equals(context.Request.Url.AbsolutePath, options.Path, StringComparison.Ordinal))
            {
                TryWrite(context, 404, "{\"error\":\"not found\"}", cors);
                return;
            }

            if (!cors.Allowed)
            {
                TryWrite(context, 403, "{\"error\":\"origin not allowed\"}", cors);
                return;
            }

            if (string.Equals(context.Request.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                TryWrite(context, 204, string.Empty, cors);
                return;
            }

            if (!IsAuthorized(context.Request, options))
            {
                TryWrite(context, 401, "{\"error\":\"unauthorized\"}", cors);
                return;
            }

            if (string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                if (generation.StopRequested)
                {
                    return;
                }

                var progress = generation.GenerationLease.Progress;
                var scope = progress.CaptureScope();
                var state = generation.StateProvider?.Invoke()
                            ?? ReplayCursorState.Unavailable("Replay cursor state provider is unavailable.");
                var snapshot = state.Available && scope != null
                    ? progress.ReadSnapshot(scope, state.ObservedAdmission)
                    : null;
                TryWrite(context, 200, state.ToJson(snapshot?.ToJson() ?? "null"), cors);
                return;
            }

            if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                TryWrite(context, 405, "{\"error\":\"method not allowed\"}", cors);
                return;
            }

            if (context.Request.ContentLength64 > options.MaxBodyBytes)
            {
                TryWrite(context, 413, "{\"error\":\"request body too large\"}", cors);
                return;
            }

            var body = ReadBody(generation, context.Request);
            if (body == null)
            {
                TryWrite(context, 413, "{\"error\":\"request body too large\"}", cors);
                return;
            }

            if (!ReplayCursorRequest.TryParseJson(body, out var request, out var error))
            {
                TryWrite(context, 400, "{\"error\":" + JsonEscape(error) + "}", cors);
                return;
            }

            if (generation.StopRequested)
            {
                return;
            }

            var result = generation.Queue(request.WithGenerationLease(generation.GenerationLease));
            if (result.Success && string.Equals(result.Message, "Cursor accepted.", StringComparison.Ordinal))
            {
                TryWrite(context, 202, AcceptedCursorResponseBytes, cors);
                return;
            }
            if (result.Success && string.Equals(result.Message, "Duplicate cursor ignored.", StringComparison.Ordinal))
            {
                TryWrite(context, 409, DuplicateCursorResponseBytes, cors);
                return;
            }

            TryWrite(
                context,
                result.Success ? 202 : 409,
                "{\"accepted\":" + (result.Success ? "true" : "false") + ",\"message\":" + JsonEscape(result.Message) + "}",
                cors);
        }

        private static bool IsAuthorized(
            HttpListenerRequest request,
            UnityReplayCursorEndpointOptions options)
        {
            if (string.IsNullOrEmpty(options.BearerToken))
            {
                return true;
            }

            const string prefix = "Bearer ";
            var authorization = request.Headers["Authorization"];
            return authorization != null
                   && authorization.StartsWith(prefix, StringComparison.Ordinal)
                   && ManagedWebSocketOptions.FixedTimeEqualsUtf8(
                       options.BearerToken,
                       authorization.Substring(prefix.Length));
        }

        private CorsDecision ResolveCors(
            WorkerGeneration generation,
            HttpListenerRequest request)
        {
            var origin = request?.Headers["Origin"];
            if (string.IsNullOrWhiteSpace(origin))
            {
                return new CorsDecision(true, string.Empty);
            }

            if (!IsCorsOriginAllowed(origin, generation.Options.AllowedCorsOrigins))
            {
                return new CorsDecision(false, string.Empty);
            }

            return new CorsDecision(true, NormalizeOriginForHeader(origin));
        }

        private static bool IsCorsOriginAllowed(
            string origin,
            IReadOnlyList<string> allowedCorsOrigins)
        {
            if (string.IsNullOrWhiteSpace(origin))
            {
                return true;
            }

            if (!TryGetOriginBounds(origin, out var start, out var length))
            {
                return false;
            }

            foreach (var allowedOrigin in allowedCorsOrigins)
            {
                if (length == allowedOrigin.Length
                    && string.Compare(origin, start, allowedOrigin, 0, length, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private string ReadBody(
            WorkerGeneration generation,
            HttpListenerRequest request)
        {
            var encoding = request.ContentEncoding ?? Encoding.UTF8;
            var maxBodyBytes = generation.Options.MaxBodyBytes;
            var buffer = ArrayPool<byte>.Shared.Rent(maxBodyBytes + 1);
            try
            {
                var total = 0;
                int read;
                while ((read = request.InputStream.Read(buffer, total, buffer.Length - total)) > 0)
                {
                    total += read;
                    if (total > maxBodyBytes)
                    {
                        return null;
                    }
                }

                return encoding.GetString(buffer, 0, total);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private void TryWrite(HttpListenerContext context, int statusCode, string body, CorsDecision cors)
        {
            body ??= string.Empty;
            TryWrite(context, statusCode, Encoding.UTF8.GetBytes(body), cors);
        }

        private void TryWrite(HttpListenerContext context, int statusCode, byte[] bytes, CorsDecision cors)
        {
            bytes ??= Array.Empty<byte>();
            try
            {
                context.Response.StatusCode = statusCode;
                context.Response.ContentType = "application/json";
                context.Response.ContentEncoding = Encoding.UTF8;
                if (!string.IsNullOrEmpty(cors.ResponseOrigin))
                {
                    context.Response.Headers["Access-Control-Allow-Origin"] = cors.ResponseOrigin;
                }

                context.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
                context.Response.Headers["Access-Control-Allow-Headers"] = "Authorization, Content-Type";
                context.Response.Headers["Access-Control-Allow-Private-Network"] = "true";
                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.ContentLength64 = bytes.Length;
                if (bytes.Length > 0)
                {
                    context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception ex) when (IsExpectedResponseWriteException(ex))
            {
                _logger?.LogWarning("Replay cursor endpoint response was not delivered: " + ex.Message);
            }
            finally
            {
                try
                {
                    context.Response.OutputStream.Close();
                }
                catch (Exception ex) when (IsExpectedResponseWriteException(ex))
                {
                    // A peer can reset the connection while its response is being closed.
                }
            }
        }

        private static bool IsExpectedResponseWriteException(Exception exception)
            => exception is HttpListenerException
               || exception is IOException
               || exception is ObjectDisposedException
               || exception is InvalidOperationException;

        private static string JsonEscape(string value)
            => JsonConvert.ToString(value ?? string.Empty);

        private static bool TryGetOriginBounds(string origin, out int start, out int length)
        {
            start = 0;
            length = 0;
            if (string.IsNullOrWhiteSpace(origin))
            {
                return false;
            }

            var end = origin.Length - 1;
            while (start <= end && char.IsWhiteSpace(origin[start]))
            {
                start++;
            }

            while (end >= start && char.IsWhiteSpace(origin[end]))
            {
                end--;
            }

            while (end >= start && origin[end] == '/')
            {
                end--;
            }

            if (end < start)
            {
                return false;
            }

            length = end - start + 1;
            return true;
        }

        private static string NormalizeOriginForHeader(string origin)
        {
            if (!TryGetOriginBounds(origin, out var start, out var length))
            {
                return string.Empty;
            }

            return start == 0 && length == origin.Length ? origin : origin.Substring(start, length);
        }

        /// <summary>Stop the endpoint.</summary>
        public void Dispose() => Stop();
    }
}
