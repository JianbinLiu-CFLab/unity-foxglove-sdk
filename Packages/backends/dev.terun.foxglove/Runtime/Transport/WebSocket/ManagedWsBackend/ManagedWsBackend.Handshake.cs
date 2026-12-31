// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;

namespace Unity.FoxgloveSDK.Transport
{
    public partial class ManagedWsBackend : IFoxgloveTransport, IPrioritizedFoxgloveTransport, IReplayResettableFoxgloveTransport, IClientDataQueueResettableFoxgloveTransport, IFoxgloveTransportStatsProvider, IOriginGuardedFoxgloveTransport, IFoxgloveTransportCapacityProvider, IDisposable
    {
        /// <summary>Continuously accept TCP clients and spawn handler tasks until canceled.</summary>
        private async Task AcceptLoop(TcpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var tcpClient = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    if (ct.IsCancellationRequested || IsStopping)
                    {
                        try { tcpClient.Dispose(); } catch { }
                        break;
                    }

                    if (!TryReservePendingClient(tcpClient, out var handler))
                    {
                        QueueRejectedClient(tcpClient);
                        continue;
                    }

                    try
                    {
                        _ = Task.Run(() => RunClientHandler(handler, ct));
                    }
                    catch
                    {
                        _clientHandlers.TryRemove(tcpClient, out _);
                        handler.Completion.TrySetResult(true);
                        ReleasePendingClient(tcpClient);
                        CloseUnregisteredClient(tcpClient, null);
                        throw;
                    }
                }
                catch (ObjectDisposedException) when (ct.IsCancellationRequested) { break; }
                catch (NullReferenceException) when (ct.IsCancellationRequested || IsStopping) { break; }
                catch (Exception) when (ct.IsCancellationRequested || IsStopping) { break; }
                catch (Exception ex)
                {
                    _logger.LogError($"Accept error: {ex.Message}");
                }
            }
        }

        /// <summary>Perform WebSocket handshake, register the connection, and enter the receive loop.</summary>
        private void HandleClient(TcpClient tcpClient, CancellationToken ct)
        {
            WsConnection conn = null;
            Stream stream = null;
            CancellationTokenSource handshakeCts = null;
            CancellationTokenRegistration handshakeRegistration = default;
            var clientId = 0u;
            var registeredClient = false;
            try
            {
                // Stream ReadTimeout is an inactivity limit.  Pair it with a
                // linked cancellation timer so a peer which drips one byte at
                // a time cannot hold an admission reservation forever.  The
                // callback closes both layers, which also interrupts a
                // synchronous SslStream authentication on secure backends.
                handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                handshakeCts.CancelAfter(HandshakeTimeoutMs);
                handshakeRegistration = handshakeCts.Token.Register(
                    () => CloseHandshakeResources(tcpClient, stream));

                stream = CreateClientStream(tcpClient, handshakeCts.Token);
                ConfigureStreamTimeouts(stream, HandshakeTimeoutMs, HandshakeTimeoutMs);
                handshakeCts.Token.ThrowIfCancellationRequested();
                if (ct.IsCancellationRequested || IsStopping)
                {
                    CloseUnregisteredClient(tcpClient, stream);
                    stream = null;
                    return;
                }

                var (accepted, subprotocol) = _handshakeHandler.Handshake(stream, HasClientCapacityForHandshake);
                handshakeCts.Token.ThrowIfCancellationRequested();
                handshakeRegistration.Dispose();
                handshakeRegistration = default;
                handshakeCts.Dispose();
                handshakeCts = null;
                if (!accepted)
                {
                    try { stream?.Close(); } catch { }
                    try { stream?.Dispose(); } catch { }
                    try { tcpClient.Close(); } catch { }
                    try { tcpClient.Dispose(); } catch { }
                    return;
                }

                if (ct.IsCancellationRequested || IsStopping)
                {
                    CloseUnregisteredClient(tcpClient, stream);
                    stream = null;
                    return;
                }

                // Established connections must not inherit the handshake's
                // inactivity deadline. Frame progress is bounded by
                // WsConnection after the first frame byte arrives, while the
                // liveness monitor sends pings and waits for peer activity.
                ConfigureStreamTimeouts(stream, Timeout.Infinite, Timeout.Infinite);

                conn = new WsConnection(
                    tcpClient,
                    stream,
                    _options.MaxQueuedFramesPerClient,
                    _options.MaxQueuedBytesPerClient,
                    _options.MaxInboundFrameBytes) { Subprotocol = subprotocol };
                if (!TryRegisterClient(conn, ct, out clientId, out var stopped))
                {
                    if (stopped)
                        CloseUnannouncedClient(conn);
                    else
                        RejectClientAtCapacity(conn);
                    conn = null;
                    stream = null;
                    return;
                }

                // The active-client entry now owns this admission slot. Release
                // the handshake reservation before entering the connection's
                // long-lived receive loop so established clients are counted
                // exactly once.
                ReleasePendingClient(tcpClient);

                if (ct.IsCancellationRequested || !BeginClientPublication(clientId, conn))
                {
                    RemoveUnannouncedClient(clientId, conn);
                    conn = null;
                    stream = null;
                    return;
                }

                registeredClient = true;
                try
                {
                    // BeginClientPublication has claimed the callback decision
                    // under the admission gate and starts the send loop only
                    // after user notification. Stop takes that same gate before
                    // snapshotting clients, so it cannot publish a canceled
                    // connection or resurrect one after shutdown.
                    conn.StartLivenessMonitor(
                        ManagedWebSocketOptions.NormalizeEstablishedIdleTimeoutMs(_options.EstablishedIdleTimeoutMs),
                        () => DisconnectClient(clientId, conn),
                        RecordLivenessEnqueueResult,
                        ct);
                    ReceiveLoop(clientId, conn, ct);
                }
                finally
                {
                    CompleteClientPublication(clientId);
                }
            }
            catch (Exception ex)
            {
                if (registeredClient && conn != null)
                {
                    try { DisconnectClient(clientId, conn); } catch { }
                }
                else
                {
                    try { stream?.Close(); } catch { }
                    try { stream?.Dispose(); } catch { }
                    try { tcpClient.Close(); } catch { }
                    try { tcpClient.Dispose(); } catch { }
                }

                var detail = FormatExceptionChain(ex);
                if (conn == null && IsPreWebSocketHandshakeClientFailure(ex))
                {
                    if (_options.LogPreHandshakeClientDisconnects)
                        _logger.LogWarning($"Client disconnected during TLS/WebSocket handshake: {detail}");
                }
                else
                {
                    _logger.LogError($"Client handler error: {detail}");
                }
            }
            finally
            {
                handshakeRegistration.Dispose();
                handshakeCts?.Dispose();
                ReleasePendingClient(tcpClient);
            }
        }

        /// <summary>Create the stream used by the WebSocket core. Secure backends override this to return SslStream.</summary>
        protected virtual Stream CreateClientStream(TcpClient tcpClient)
        {
            return tcpClient.GetStream();
        }

        /// <summary>Create the stream while a handshake cancellation deadline is active.</summary>
        protected virtual Stream CreateClientStream(TcpClient tcpClient, CancellationToken handshakeCancellation)
        {
            return CreateClientStream(tcpClient);
        }

    }
}
