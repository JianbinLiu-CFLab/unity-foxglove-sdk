// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport/Grpc
// Purpose: Streams encoded Rerun messages to a live Rerun Viewer over Grpc.

// Managed Grpc client for Rerun Viewer live transport.
// Uses Grpc.Net.Client + System.Threading.Channels for bounded queue.

#nullable enable

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Grpc.Core;
using Grpc.Net.Client;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.Transport;
using RerunSdkComms = Rerun.SdkComms.V1Alpha1;

namespace Unity.RerunSDK.Transport.Grpc
{
    /// <summary>
    /// Provides Rerun Grpc Client support for Unity2Rerun.
    /// </summary>
    internal class RerunGrpcClient : IDisposable
    {
#if UNITY_5_3_OR_NEWER
        private static void LogInfo(string msg) => UnityEngine.Debug.Log(msg);
        private static void LogWarning(string msg) => UnityEngine.Debug.LogWarning(msg);
#else
        private static void LogInfo(string msg) => System.Diagnostics.Debug.WriteLine(msg);
        private static void LogWarning(string msg) => System.Diagnostics.Debug.WriteLine(msg);
#endif

        public const long DefaultMaxQueueBytes = 16 * 1024 * 1024;
        public const long DefaultMaxSingleMessageBytes = 4 * 1024 * 1024;
        public const int DefaultWriteTimeoutMs = 3000;
        internal const string AuthTokenVariable = "UNITY2RERUN_LIVE_AUTH_TOKEN";

        /// <summary>
        /// Minimal stream abstraction allowing deterministic behavioral tests for write deadlines and stalled peers.
        /// </summary>
        internal interface IWriteStreamAdapter : IDisposable
        {
            Task WriteAsync(RerunSdkComms.WriteMessagesRequest request, CancellationToken ct);
            Task CompleteAsync();
            Task ResponseAsync { get; }
        }

        private const int UnconnectedStopGraceMs = 250;

        private RerunGrpcEndpoint _endpoint;
        private readonly Func<CancellationToken, RerunGrpcEndpoint>? _prepareEndpoint;
        private readonly int _connectTimeoutMs;
        private readonly int _reconnectDelayMs;
        private readonly int _writeTimeoutMs;
        private readonly int _maxQueueMessages;
        private readonly bool _reconnect;
        private long _acceptedCount;
        private long _unsentCount;
        private bool _terminated;
        private readonly long _maxQueueBytes;
        private readonly long _maxSingleMessageBytes;
        private readonly string? _authToken;
        private readonly string? _expectedServerCertSha256;

        private readonly Channel<EncodedRerunMessage> _sendQueue;
        private readonly CancellationTokenSource _shutdownCts = new();
        private readonly SemaphoreSlim _messageSignal = new(0);
        private readonly object _queueGate = new();

        private GrpcChannel? _channel;
        private RerunSdkComms.MessageProxyService.MessageProxyServiceClient? _client;
        private AsyncClientStreamingCall<RerunSdkComms.WriteMessagesRequest, RerunSdkComms.WriteMessagesResponse>? _call;

        private EncodedRerunMessage _lastStoreInfo;
        private EncodedRerunMessage _openingMessage;
        private bool _hasOpeningMessage;
        private EncodedRerunMessage _pendingStoreInfo;
        private bool _hasStoreInfo;
        private bool _hasPendingStoreInfo;

        private Task? _backgroundTask;
        private Task? _prepareTask;
        private long _droppedCount;
        private long _writeTimeoutCount;
        private long _sentStoreInfoCount;
        private long _sentDataCount;
        private long _queuedDataCount;
        private long _queuedDataBytes;
        private int _reservedCount;
        private long _reservedBytes;
        private bool _tooLargeReported;
        private long _reconnectCount;
        private int _isRunning;
        private int _liveState = (int)RerunLiveState.Disconnected;
        private string _lastError = "";
        private string _lastWarning = "";
        private bool _connected;
        private volatile bool _stopRequested;
        private volatile bool _disposed;

        internal Func<Metadata?, CancellationToken, Task<IWriteStreamAdapter>>? CustomStreamFactory { get; set; }

        public long DroppedCount => Interlocked.Read(ref _droppedCount);
        public long WriteTimeoutCount => Interlocked.Read(ref _writeTimeoutCount);
        public long QueuedBytes => Interlocked.Read(ref _queuedDataBytes);

        public RerunGrpcClient(
            RerunGrpcEndpoint endpoint,
            int connectTimeoutMs = 3000,
            int reconnectDelayMs = 1000,
            int maxQueueMessages = 2048,
            long maxQueueBytes = DefaultMaxQueueBytes,
            long maxSingleMessageBytes = DefaultMaxSingleMessageBytes,
            int writeTimeoutMs = DefaultWriteTimeoutMs,
            string? authToken = null,
            string? expectedServerCertSha256 = null,
            bool allowInsecureRemote = false,
            bool reconnect = true,
            Func<CancellationToken, RerunGrpcEndpoint>? prepareEndpoint = null)
        {
            endpoint.ValidateTransportSecurity(allowInsecureRemote);

            _maxQueueMessages = Math.Max(1, maxQueueMessages);
            _reconnect = reconnect;
            _endpoint = endpoint;
            _prepareEndpoint = prepareEndpoint;
            _connectTimeoutMs = Math.Max(50, connectTimeoutMs);
            _reconnectDelayMs = Math.Max(50, reconnectDelayMs);
            _writeTimeoutMs = Math.Max(50, writeTimeoutMs);
            _maxQueueBytes = Math.Max(1024L, maxQueueBytes);
            _maxSingleMessageBytes = Math.Max(1024L, Math.Min(maxSingleMessageBytes, _maxQueueBytes));
            _authToken = string.IsNullOrWhiteSpace(authToken) ? null : authToken.Trim();
            _expectedServerCertSha256 = string.IsNullOrWhiteSpace(expectedServerCertSha256)
                ? null
                : expectedServerCertSha256.Trim();

            _sendQueue = Channel.CreateBounded<EncodedRerunMessage>(
                new BoundedChannelOptions(Math.Max(1, maxQueueMessages))
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleWriter = false,
                    SingleReader = true
                });
        }

        /// <summary>
        /// Checks whether a live data payload of the estimated size can currently fit within configured limits.
        /// </summary>
        internal bool CanAcceptPayloadSize(long estimatedBytes)
        {
            if (_disposed || estimatedBytes <= 0)
                return false;

            lock (_queueGate)
                return HasRoom(1, estimatedBytes);
        }

        private bool HasRoom(int count, long bytes)
            => !_disposed && !_stopRequested && !_terminated
                && count <= _maxQueueMessages - _queuedDataCount - _reservedCount
                && bytes <= _maxSingleMessageBytes
                && bytes <= (_maxQueueBytes - _queuedDataBytes - _reservedBytes) / count;

        /// <summary>Keeps room for messages that are written later. <see cref="Release"/> gives it back.</summary>
        internal bool TryReserve(int count, long bytes)
        {
            lock (_queueGate)
            {
                if (!HasRoom(count, bytes))
                {
                    if (!_tooLargeReported && (count > _maxQueueMessages || bytes > _maxSingleMessageBytes
                        || bytes > _maxQueueBytes / count))
                    {
                        _tooLargeReported = true;
                        LogWarning($"[RerunGrpcClient] {count} objects that belong together do not fit into the live queue "
                            + $"({_maxQueueMessages} messages, {_maxQueueBytes} bytes), so the Viewer does not show them.");
                    }
                    return false;
                }
                _reservedCount += count;
                _reservedBytes += count * bytes;
                return true;
            }
        }

        internal void Release(int count, long bytes)
        {
            lock (_queueGate)
            {
                _reservedCount -= count;
                _reservedBytes -= count * bytes;
            }
        }

        /// Fire-and-forget write. Drops on full count/byte queue or oversized message; never blocks the caller.
        public void Write(EncodedRerunMessage message) => TryWrite(message);

        internal long UnsentCount => Interlocked.Read(ref _unsentCount);
        internal long AcceptedCount => Interlocked.Read(ref _acceptedCount);

        internal void RejectData() => Interlocked.Increment(ref _droppedCount);

        internal bool TryWrite(EncodedRerunMessage message)
        {
            var liveMessage = message.WithoutRrdPayload();
            var bytes = liveMessage.EstimatedRetainedBytes;
            lock (_queueGate)
            {
                if (_disposed || _stopRequested || _terminated)
                {
                    if (!liveMessage.IsStoreInfo)
                        RejectData();
                    return false;
                }
                if (liveMessage.IsStoreInfo)
                {
                    _lastStoreInfo = liveMessage;
                    _hasStoreInfo = true;
                    var shouldSignal = !_hasPendingStoreInfo;
                    _pendingStoreInfo = liveMessage;
                    _hasPendingStoreInfo = true;
                    if (shouldSignal)
                        _messageSignal.Release();
                    return true;
                }

                if (!HasRoom(1, bytes) || !_sendQueue.Writer.TryWrite(liveMessage))
                {
                    RejectData();
                    return false;
                }

                Interlocked.Increment(ref _acceptedCount);
                Interlocked.Increment(ref _queuedDataCount);
                Interlocked.Add(ref _queuedDataBytes, bytes);
                _messageSignal.Release();
                return true;
            }
        }

        private void DiscardPending()
        {
            lock (_queueGate)
            {
                _terminated = true;
                _hasPendingStoreInfo = false;
                _lastStoreInfo = _pendingStoreInfo = default;
                _hasStoreInfo = false;
                while (_sendQueue.Reader.TryRead(out _))
                    RejectData();
                Interlocked.Exchange(ref _queuedDataCount, 0);
                Interlocked.Exchange(ref _queuedDataBytes, 0);
            }
        }

        private bool TryTakeNextMessage(out EncodedRerunMessage message)
        {
            lock (_queueGate)
            {
                if (_hasPendingStoreInfo)
                {
                    message = _pendingStoreInfo;
                    _hasPendingStoreInfo = false;
                    return true;
                }

                var hasMessage = _sendQueue.Reader.TryRead(out message);
                if (hasMessage)
                {
                    Interlocked.Decrement(ref _queuedDataCount);
                    var remaining = Interlocked.Add(ref _queuedDataBytes, -message.EstimatedRetainedBytes);
                    if (remaining < 0)
                        Interlocked.Exchange(ref _queuedDataBytes, 0);
                }
                return hasMessage;
            }
        }

        /// <summary>
        /// Sets a static message that every new stream receives right after StoreInfo. Call before <see cref="Start"/>.
        /// </summary>
        internal void SetOpeningMessage(EncodedRerunMessage message)
        {
            _openingMessage = message.WithoutRrdPayload();
            _hasOpeningMessage = true;
        }

        /// Start connecting in the background.
        public void Start()
        {
            if (_backgroundTask != null) return;
            Volatile.Write(ref _isRunning, 1);
            SetLiveState(_prepareEndpoint == null ? RerunLiveState.Connecting : RerunLiveState.LaunchingViewer);
            _backgroundTask = Task.Run(() => RunLoop(_shutdownCts.Token));
        }

        private async Task<bool> PrepareAsync(CancellationToken ct)
        {
            var missing = CustomStreamFactory == null
                ? RerunGrpcHttpHandler.MissingReason(_endpoint, _expectedServerCertSha256)
                : null;
            if (missing != null)
            {
                Volatile.Write(ref _lastError, missing);
                return false;
            }
            if (_prepareEndpoint == null)
                return true;
            try
            {
                var prepare = Task.Factory.StartNew(
                    () => _prepareEndpoint(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                _prepareTask = prepare;
                if (!await WaitForTask(prepare, ct).ConfigureAwait(false))
                {
                    ObserveFault(prepare);
                    return false;
                }
                _endpoint = await prepare.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _lastError, ex.Message);
                return false;
            }
            SetLiveState(RerunLiveState.Connecting);
            return true;
        }

        private async Task RunLoop(CancellationToken ct)
        {
            try
            {
                if (!await PrepareAsync(ct).ConfigureAwait(false))
                    return;
                LogInfo($"[RerunGrpcClient] Starting live stream loop to {_endpoint.GrpcAddress}");
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        await ConnectAndStream(ct);
                        if (_stopRequested)
                            break;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        if (_stopRequested && IsExpectedShutdownException(ex))
                        {
                            LogInfo($"[RerunGrpcClient] Live stream closed during shutdown ({ex.GetType().Name})");
                            break;
                        }

                        if (_connected)
                            RecordLastError(ex);
                        else
                            Volatile.Write(ref _lastError, $"Could not reach the Rerun Viewer at {_endpoint.GrpcAddress} "
                                + $"({(ex is RpcException failure ? failure.Status.Detail : ex.Message)}).");

                        if (_stopRequested)
                        {
                            var stopExtra = ex is RpcException stopRpc
                                ? $", StatusCode={stopRpc.StatusCode}, Detail={stopRpc.Status.Detail}"
                                : "";
                            LogWarning($"[RerunGrpcClient] Stream ended during shutdown: {ex.GetType().Name}: {ex.Message}{stopExtra}");
                            break;
                        }

                        if (!_reconnect)
                            break;
                        Interlocked.Increment(ref _reconnectCount);
                        SetLiveState(RerunLiveState.Reconnecting);

                        if (_lastError != _lastWarning)
                            LogWarning($"[RerunGrpcClient] {_lastError} Trying again every {_reconnectDelayMs} ms.");
                        _lastWarning = _lastError;
                    }

                    if (!_reconnect || _stopRequested)
                        break;
                    try { await Task.Delay(_reconnectDelayMs, ct); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                }
            }
            finally
            {
                Volatile.Write(ref _isRunning, 0);
                DiscardPending();
                SetLiveState(_stopRequested || _disposed ? RerunLiveState.Disconnected : RerunLiveState.Failed);
            }
        }

        /// <summary>
        /// Fails when nothing answers. YetAnotherHttpHandler accepts writes before it is connected and would lose them.
        /// </summary>
        private async Task WaitForViewerAnswerAsync(CancellationToken ct)
        {
            var endpoint = _endpoint;
            // Unity cannot run the full check over TLS, so only the port is checked there.
            var answer = Task.Run(() => endpoint.IsSecure
                ? RerunGrpcViewerProbe.IsPortOpenStatic(endpoint.GrpcAddress, _connectTimeoutMs)
                : RerunGrpcViewerProbe.IsViewerListening(endpoint.GrpcAddress, _connectTimeoutMs));
            if (!await WaitForTask(answer, ct).ConfigureAwait(false))
                ct.ThrowIfCancellationRequested();
            if (!await answer.ConfigureAwait(false))
                throw new TimeoutException("no Viewer answered");
        }

        private async Task ConnectAndStream(CancellationToken ct)
        {
            _connected = false;
            GrpcChannel? channel = null;
            AsyncClientStreamingCall<RerunSdkComms.WriteMessagesRequest, RerunSdkComms.WriteMessagesResponse>? call = null;
            IWriteStreamAdapter? streamAdapter = null;
            using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            try
            {
                var headers = BuildCallMetadata();
                if (CustomStreamFactory != null)
                {
                    streamAdapter = await CustomStreamFactory(headers, streamCts.Token).ConfigureAwait(false);
                }
                else
                {
                    await WaitForViewerAnswerAsync(ct).ConfigureAwait(false);
                    channel = GrpcChannel.ForAddress(
                        _endpoint.GrpcAddress,
                        CreateChannelOptionsForEndpoint(_endpoint, _expectedServerCertSha256));
                    _channel = channel;

                    _client = new RerunSdkComms.MessageProxyService.MessageProxyServiceClient(channel);
                    call = _client.WriteMessages(headers: headers, cancellationToken: streamCts.Token);
                    _call = call;
                    streamAdapter = new GrpcCallWriteStreamAdapter(call);
                }

                EncodedRerunMessage storeInfo = default;
                bool hasStoreInfo;
                lock (_queueGate)
                {
                    hasStoreInfo = _hasStoreInfo;
                    storeInfo = _lastStoreInfo;
                    if (_hasPendingStoreInfo)
                        _hasPendingStoreInfo = false;
                }

                // Replay cached StoreInfo on new stream (with connect timeout guard).
                if (hasStoreInfo)
                {
                    if (!await WriteWithDeadlineAsync(streamAdapter, storeInfo, _connectTimeoutMs, streamCts, ct).ConfigureAwait(false))
                    {
                        Interlocked.Increment(ref _writeTimeoutCount);
                        throw new TimeoutException($"no answer within {_connectTimeoutMs} ms");
                    }
                    LogSent(storeInfo);
                }
                if (_hasOpeningMessage
                    && !await WriteWithDeadlineAsync(streamAdapter, _openingMessage, _connectTimeoutMs, streamCts, ct)
                        .ConfigureAwait(false))
                {
                    Interlocked.Increment(ref _writeTimeoutCount);
                    throw new TimeoutException($"no answer within {_connectTimeoutMs} ms");
                }
                MarkConnected();
                LogInfo($"[RerunGrpcClient] WriteMessages stream opened to {_endpoint.GrpcAddress}");

                // Drain prioritized StoreInfo control messages and bounded data messages with per-write deadlines.
                while (!ct.IsCancellationRequested)
                {
                    await _messageSignal.WaitAsync(ct).ConfigureAwait(false);

                    while (TryTakeNextMessage(out var msg))
                    {
                        bool sent;
                        try
                        {
                            sent = await WriteWithDeadlineAsync(streamAdapter, msg, _writeTimeoutMs, streamCts, ct)
                                .ConfigureAwait(false);
                        }
                        catch
                        {
                            if (!msg.IsStoreInfo) Interlocked.Increment(ref _unsentCount);
                            throw;
                        }
                        if (!sent)
                        {
                            if (!msg.IsStoreInfo) Interlocked.Increment(ref _unsentCount);
                            Interlocked.Increment(ref _writeTimeoutCount);
                            RecordLastError(new TimeoutException($"Live gRPC write timed out after {_writeTimeoutMs}ms."));
                            if (_reconnect)
                                Interlocked.Increment(ref _reconnectCount);
                            SetLiveState(_reconnect ? RerunLiveState.Reconnecting : RerunLiveState.Failed);
                            return;
                        }
                        LogSent(msg);
                    }

                    if (_stopRequested)
                        break;
                }

                LogInfo("[RerunGrpcClient] Completing WriteMessages request stream");
                await streamAdapter.CompleteAsync().ConfigureAwait(false);
                LogInfo("[RerunGrpcClient] WriteMessages request stream completed");

                using var responseCts = new CancellationTokenSource(1000);
                if (await WaitForTask(streamAdapter.ResponseAsync, responseCts.Token).ConfigureAwait(false))
                    LogInfo("[RerunGrpcClient] WriteMessages stream completed");
                else
                    LogWarning("[RerunGrpcClient] WriteMessages response timed out after request stream completion");
            }
            finally
            {
                try { streamCts.Cancel(); }
                catch { /* best-effort */ }

                try { streamAdapter?.Dispose(); }
                catch { /* best-effort cleanup */ }

                if (ReferenceEquals(_call, call))
                    _call = null;
                if (ReferenceEquals(_channel, channel))
                    _channel = null;

                channel?.Dispose();
            }
        }

        private async Task<bool> WriteWithDeadlineAsync(
            IWriteStreamAdapter streamAdapter,
            EncodedRerunMessage msg,
            int timeoutMs,
            CancellationTokenSource streamCts,
            CancellationToken shutdownToken)
        {
            using var writeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(streamCts.Token);
            writeTimeoutCts.CancelAfter(timeoutMs);

            var writeTask = streamAdapter.WriteAsync(ToWriteRequest(msg), writeTimeoutCts.Token);
            try
            {
                if (!await WaitForTask(writeTask, writeTimeoutCts.Token).ConfigureAwait(false))
                {
                    ObserveFault(writeTask);
                    shutdownToken.ThrowIfCancellationRequested();
                    // Cancel the stalled stream so the peer cannot retain the active call indefinitely.
                    try { streamCts.Cancel(); }
                    catch { /* best-effort */ }
                    return false;
                }

                return true;
            }
            catch (OperationCanceledException) when (!shutdownToken.IsCancellationRequested)
            {
                try { streamCts.Cancel(); }
                catch { /* best-effort */ }
                return false;
            }
        }

        private static void ObserveFault(Task task)
        {
            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        /// <summary>
        /// Returns the token set in code, or the one from the environment. Tokens are never stored in scenes.
        /// </summary>
        internal static string? ResolveAuthToken(string? token, Func<string, string?>? readVariable = null)
        {
            if (string.IsNullOrWhiteSpace(token))
                token = (readVariable ?? Environment.GetEnvironmentVariable)(AuthTokenVariable);
            return string.IsNullOrWhiteSpace(token) ? null : token!.Trim();
        }

        internal Metadata? BuildCallMetadata()
        {
            if (string.IsNullOrEmpty(_authToken))
                return null;

            return new Metadata
            {
                { "authorization", "Bearer " + _authToken }
            };
        }

        private static RerunSdkComms.WriteMessagesRequest ToWriteRequest(EncodedRerunMessage msg)
        {
            return new RerunSdkComms.WriteMessagesRequest
            {
                LogMsg = Rerun.LogMsg.V1Alpha1.LogMsg.Parser.ParseFrom(msg.GrpcLogMsgBytes)
            };
        }

        private static bool IsExpectedShutdownException(Exception ex)
        {
            if (ex is OperationCanceledException)
                return true;

            if (ex is not RpcException rpc)
                return false;

            if (rpc.StatusCode == StatusCode.Cancelled)
                return true;

            return false;
        }

        private void LogSent(EncodedRerunMessage msg)
        {
            if (msg.IsStoreInfo)
            {
                var count = Interlocked.Increment(ref _sentStoreInfoCount);
                if (count <= 2)
                    LogInfo("[RerunGrpcClient] StoreInfo sent to live stream");
                return;
            }

            var dataCount = Interlocked.Increment(ref _sentDataCount);
            if (dataCount <= 5)
                LogInfo($"[RerunGrpcClient] Data message sent to live stream (kind={msg.RrdKind}, total={dataCount})");
        }
        /// <summary>
        /// Returns the current runtime value or snapshot.
        /// </summary>
        internal RerunTransportStatsSnapshot GetStatsSnapshot()
        {
            bool hasPendingStoreInfo;
            lock (_queueGate)
                hasPendingStoreInfo = _hasPendingStoreInfo;

            return new RerunTransportStatsSnapshot(
                supported: true,
                isRunning: Volatile.Read(ref _isRunning) != 0,
                liveState: (RerunLiveState)Volatile.Read(ref _liveState),
                queueDepth: Interlocked.Read(ref _queuedDataCount) + (hasPendingStoreInfo ? 1 : 0),
                droppedCount: Interlocked.Read(ref _droppedCount),
                reconnectCount: Interlocked.Read(ref _reconnectCount),
                sentStoreInfoCount: Interlocked.Read(ref _sentStoreInfoCount),
                sentDataCount: Interlocked.Read(ref _sentDataCount),
                lastError: Volatile.Read(ref _lastError),
                queuedBytes: Interlocked.Read(ref _queuedDataBytes),
                writeTimeoutCount: Interlocked.Read(ref _writeTimeoutCount));
        }

        private void MarkConnected()
        {
            lock (_queueGate)
            {
                Volatile.Write(ref _lastError, "");
                _lastWarning = "";
                _connected = true;
                SetLiveState(RerunLiveState.Connected);
                if (_stopRequested)
                    _shutdownCts.CancelAfter(Timeout.Infinite);
            }
        }

        private void SetLiveState(RerunLiveState state)
        {
            Volatile.Write(ref _liveState, (int)state);
        }

        private void RecordLastError(Exception ex)
        {
            Volatile.Write(ref _lastError, $"{ex.GetType().Name}: {ex.Message}");
        }

        private static GrpcChannelOptions CreateChannelOptions()
        {
            return CreateChannelOptionsForEndpoint(RerunGrpcEndpoint.Default, null);
        }

        internal static GrpcChannelOptions CreateChannelOptionsForEndpoint(
            RerunGrpcEndpoint endpoint,
            string? expectedServerCertSha256)
        {
            AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2Support", true);
            if (!endpoint.IsSecure)
                AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

            return new GrpcChannelOptions
            {
                Credentials = endpoint.IsSecure ? ChannelCredentials.SecureSsl : ChannelCredentials.Insecure,
                HttpHandler = RerunGrpcHttpHandler.For(endpoint, expectedServerCertSha256)
            };
        }

        private static async Task<bool> WaitForTask(Task task, CancellationToken timeoutToken)
        {
            if (task.IsCompleted)
            {
                await task.ConfigureAwait(false);
                return true;
            }

            var timeout = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = timeoutToken.Register(
                state => ((TaskCompletionSource<bool>)state!).TrySetResult(false), timeout);

            var completed = await Task.WhenAny(task, timeout.Task).ConfigureAwait(false);
            if (completed != task)
                return false;

            await task.ConfigureAwait(false);
            return true;
        }
        /// <summary>
        /// Stops the component or service and releases owned runtime resources.
        /// </summary>
        public void Dispose() => Stop(3000);

        internal void RequestStop()
        {
            lock (_queueGate)
            {
                if (_stopRequested) return;
                _stopRequested = true;
                _sendQueue.Writer.TryComplete();
                _messageSignal.Release();
                var state = (RerunLiveState)Volatile.Read(ref _liveState);
                if (state == RerunLiveState.LaunchingViewer)
                    _shutdownCts.CancelAfter(1);
                else if (state != RerunLiveState.Connected)
                    _shutdownCts.CancelAfter(UnconnectedStopGraceMs);
            }
        }

        internal bool Stop(int timeoutMs)
        {
            RequestStop();
            lock (_queueGate)
            {
                if (_disposed) return _backgroundTask?.IsCompleted != false;
                _disposed = true;
            }

            var task = _backgroundTask;
            if (task == null || task.IsCompleted || task.Wait(Math.Max(0, timeoutMs)))
            {
                DiscardPending();
                ReleaseSignals();
                return true;
            }

            DiscardPending();
            _ = Task.Run(async () =>
            {
                try { _shutdownCts.Cancel(); }
                finally
                {
                    try { await task.ConfigureAwait(false); }
                    finally { ReleaseSignals(); }
                }
            });
            return false;
        }

        private void ReleaseSignals()
        {
            _messageSignal.Dispose();
            // A preparation step that is still running keeps using the token.
            if (_prepareTask != null && !_prepareTask.IsCompleted)
                _ = _prepareTask.ContinueWith(_ => _shutdownCts.Dispose(), TaskScheduler.Default);
            else
                _shutdownCts.Dispose();
        }

        private sealed class GrpcCallWriteStreamAdapter : IWriteStreamAdapter
        {
            private readonly AsyncClientStreamingCall<RerunSdkComms.WriteMessagesRequest, RerunSdkComms.WriteMessagesResponse> _call;

            public GrpcCallWriteStreamAdapter(
                AsyncClientStreamingCall<RerunSdkComms.WriteMessagesRequest, RerunSdkComms.WriteMessagesResponse> call)
            {
                _call = call;
            }

            public Task WriteAsync(RerunSdkComms.WriteMessagesRequest request, CancellationToken ct) =>
                _call.RequestStream.WriteAsync(request);

            public Task CompleteAsync() => _call.RequestStream.CompleteAsync();

            public Task ResponseAsync => _call.ResponseAsync;

            public void Dispose() => _call.Dispose();
        }
    }
}
