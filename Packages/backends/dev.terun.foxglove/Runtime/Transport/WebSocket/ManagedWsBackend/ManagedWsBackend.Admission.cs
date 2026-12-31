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
        private bool HasClientCapacityForHandshake()
        {
            var maxClients = ManagedWebSocketOptions.NormalizeMaxClients(_options.MaxClients);
            lock (_clientAdmissionLock)
            {
                // Every handler already owns one pending reservation.  The
                // active set is the only remaining capacity decision here;
                // TryRegisterClient repeats it under this same lock.
                if (!IsStopping && _clients.Count < maxClients)
                    return true;
            }

            Interlocked.Increment(ref _totalRejectedClients);
            _logger.LogWarning($"Rejected WebSocket client because active client limit {maxClients} is reached.");
            return false;
        }

        private bool TryReservePendingClient(TcpClient tcpClient, out ClientHandler handler)
        {
            handler = null;
            if (tcpClient == null)
                return false;

            lock (_clientAdmissionLock)
            {
                var maxClients = ManagedWebSocketOptions.NormalizeMaxClients(_options.MaxClients);
                if (IsStopping || _clients.Count + _pendingClients.Count >= maxClients)
                    return false;

                if (!_pendingClients.TryAdd(
                    tcpClient,
                    new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)))
                    return false;

                handler = new ClientHandler(tcpClient);
                _clientHandlers[tcpClient] = handler;
                return true;
            }
        }

        private void RunClientHandler(ClientHandler handler, CancellationToken ct)
        {
            Volatile.Write(ref handler.ThreadId, Environment.CurrentManagedThreadId);
            try
            {
                HandleClient(handler.TcpClient, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError($"WebSocket client handler failed: {FormatExceptionChain(ex)}");
            }
            finally
            {
                _clientHandlers.TryRemove(handler.TcpClient, out _);
                handler.Completion.TrySetResult(true);
            }
        }

        protected virtual void RejectPendingClient(TcpClient tcpClient)
        {
            Stream stream = null;
            try
            {
                if (SupportsPlaintextCapacityResponse)
                {
                    // This client was rejected at the bounded TCP reservation
                    // gate, before HandleClient can invoke the handshake
                    // handler. Bound the response write so a zero-window peer
                    // cannot hold the accept loop indefinitely.
                    stream = tcpClient?.GetStream();
                    ConfigureStreamTimeouts(stream, HandshakeTimeoutMs, HandshakeTimeoutMs);
                    if (stream != null)
                    {
                        DrainCapacityRequest(stream);
                        WsHandshakeHandler.WriteCapacityResponse(stream);
                        stream.Flush();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Could not send WebSocket capacity response: {FormatExceptionChain(ex)}");
            }
            finally
            {
                CloseUnregisteredClient(tcpClient, stream);
            }
        }

        private void QueueRejectedClient(TcpClient tcpClient)
        {
            // Record the admission decision on the accept-loop thread. The
            // response worker may be deliberately blocked by a slow peer, but
            // the rejection metric must still reflect that the connection was
            // refused and must not depend on worker scheduling.
            Interlocked.Increment(ref _totalRejectedClients);
            _logger.LogWarning(
                $"Rejected WebSocket client because active client limit {ManagedWebSocketOptions.NormalizeMaxClients(_options.MaxClients)} is reached (including pending handshakes).");

            // Keep the asynchronous response backlog bounded as well. A peer
            // can hold a response worker until its write timeout, so an
            // unbounded Task.Run queue would otherwise become a second resource
            // exhaustion path under a rejection flood.
            if (Interlocked.Increment(ref _queuedCapacityResponses) > MaxQueuedCapacityResponses)
            {
                Interlocked.Decrement(ref _queuedCapacityResponses);
                CloseUnregisteredClient(tcpClient, null);
                return;
            }

            try
            {
                // Capacity responses perform network I/O. Run them away from
                // the accept loop so a slow peer cannot stop admission for
                // subsequent connections.
                Task worker = null;
                worker = Task.Run(() => ProcessRejectedClient(tcpClient));
                _capacityResponseWorkers[worker] = tcpClient;
                _ = worker.ContinueWith(
                    completed => _capacityResponseWorkers.TryRemove(completed, out _),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            catch (Exception ex)
            {
                Interlocked.Decrement(ref _queuedCapacityResponses);
                _logger.LogWarning($"Could not schedule WebSocket capacity response: {FormatExceptionChain(ex)}");
                CloseUnregisteredClient(tcpClient, null);
            }
        }

        private void ProcessRejectedClient(TcpClient tcpClient)
        {
            try
            {
                RejectPendingClient(tcpClient);
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"WebSocket capacity response worker failed: {FormatExceptionChain(ex)}");
                CloseUnregisteredClient(tcpClient, null);
            }
            finally
            {
                Interlocked.Decrement(ref _queuedCapacityResponses);
            }
        }

        private void DrainCapacityResponseWorkers()
        {
            var workers = _capacityResponseWorkers.ToArray();
            foreach (var pair in workers)
            {
                try { pair.Value?.Close(); } catch { }
                try { pair.Value?.Dispose(); } catch { }
            }

            if (workers.Length == 0)
                return;

            try
            {
                if (!Task.WaitAll(workers.Select(pair => pair.Key).ToArray(), StopPendingHandshakeWaitMs))
                    _logger.LogWarning(
                        $"Capacity response workers did not finish within {StopPendingHandshakeWaitMs}ms during stop.");
            }
            catch (AggregateException ex)
            {
                _logger.LogError($"Capacity response stop error: {FormatExceptionChain(ex)}");
            }
        }

        private void ReleasePendingClient(TcpClient tcpClient)
        {
            if (tcpClient == null)
                return;

            lock (_clientAdmissionLock)
            {
                if (_pendingClients.TryRemove(tcpClient, out var completion))
                    completion.TrySetResult(true);
            }
        }

        private bool TryRegisterClient(
            WsConnection conn,
            CancellationToken cancellationToken,
            out uint clientId,
            out bool stopped)
        {
            lock (_clientAdmissionLock)
            {
                stopped = IsStopping;
                if (stopped)
                {
                    clientId = 0;
                    return false;
                }

                var maxClients = ManagedWebSocketOptions.NormalizeMaxClients(_options.MaxClients);
                if (_clients.Count >= maxClients)
                {
                    clientId = 0;
                    stopped = false;
                    return false;
                }

                var allocatedClientId = AllocateClientId();
                conn.StartSendLoop(
                    () => DisconnectClient(allocatedClientId, conn),
                    cancellationToken);
                clientId = allocatedClientId;
                _clients[clientId] = conn;
                _clientPublications[clientId] = new ClientPublication();
                stopped = false;
                return true;
            }
        }

    }
}
