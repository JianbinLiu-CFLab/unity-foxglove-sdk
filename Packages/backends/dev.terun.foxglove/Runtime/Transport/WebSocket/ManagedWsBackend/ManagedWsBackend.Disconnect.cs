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
        /// <summary>Remove the client from the dictionary, fire the disconnected event, and dispose the connection.</summary>
        private void DisconnectClient(uint clientId, WsConnection conn, bool initiateGracefulClose = false)
        {
            if (initiateGracefulClose && conn != null)
            {
                conn.BeginClosing();
                if (!conn.CloseFrameSent)
                {
                    var closeResult = conn.SendClose(GoingAwayCloseCode);
                    RecordDroppedDataFrames(closeResult.DroppedDataFrames);
                    if (closeResult.ShouldLogDataDrop)
                    {
                        _logger.LogWarning(
                            $"Client {clientId} send queue dropped {closeResult.DroppedDataFrames} stale data frame(s) while stopping; total dropped={closeResult.TotalDroppedDataFrames}.");
                    }
                }
                conn.WaitForPendingSends(TimeSpan.FromMilliseconds(CloseDrainTimeoutMs));
                if (!conn.WaitForCloseReceived(TimeSpan.FromMilliseconds(CloseHandshakeTimeoutMs)))
                {
                    _logger.LogWarning(
                        $"Client {clientId} did not complete the WebSocket close handshake within {CloseHandshakeTimeoutMs}ms; forcing close.");
                }
            }

            // Do not remove or dispose a connection while its connect callback
            // is still executing.  Stop and receive-loop teardown can race this
            // method; deferring the decision preserves connect-before-disconnect
            // ordering and lets the publication owner finish the paired event.
            if (TryDeferPublicationDisconnect(clientId, conn))
                return;

            if (!TryRemoveClient(clientId, conn, out var announced))
            {
                try { conn?.Dispose(); } catch { }
                return;
            }
            if (announced)
                Interlocked.Increment(ref _totalDisconnectedClients);
            try
            {
                if (announced)
                    InvokeClientObservers(OnClientDisconnected, clientId, "disconnected");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Client disconnected handler error: {FormatExceptionChain(ex)}");
            }
            finally
            {
                try { conn.Dispose(); } catch { }
            }
        }


        private bool InvokeClientObservers(Action<uint> observers, uint clientId, string eventName)
        {
            if (observers == null) return false;
            var hadError = false;
            foreach (Action<uint> observer in observers.GetInvocationList())
            {
                try { observer(clientId); }
                catch (Exception ex) { hadError = true; _logger.LogError($"Client {eventName} handler error: {FormatExceptionChain(ex)}"); }
            }
            return hadError;
        }

        private void InvokeTextObservers(uint clientId, string text)
        {
            if (OnTextReceived == null) return;
            foreach (Action<uint, string> observer in OnTextReceived.GetInvocationList())
            {
                try { observer(clientId, text); }
                catch (Exception ex) { _logger.LogError($"Client text handler error: {FormatExceptionChain(ex)}"); }
            }
        }

        private void InvokeBinaryObservers(uint clientId, byte[] payload)
        {
            if (OnBinaryReceived == null) return;
            foreach (Action<uint, byte[]> observer in OnBinaryReceived.GetInvocationList())
            {
                try { observer(clientId, payload); }
                catch (Exception ex) { _logger.LogError($"Client binary handler error: {FormatExceptionChain(ex)}"); }
            }
        }

        private bool TryDeferPublicationDisconnect(uint clientId, WsConnection expectedConnection)
        {
            lock (_clientAdmissionLock)
            {
                if (!_clients.TryGetValue(clientId, out var current)
                    || !ReferenceEquals(current, expectedConnection)
                    || !_clientPublications.TryGetValue(clientId, out var publication)
                    || !publication.CallbackStarted
                    || publication.CallbackCompleted)
                {
                    return false;
                }

                publication.Cancelled = true;
                publication.StopDisconnectRequested = true;
                return true;
            }
        }

        private void RemoveUnannouncedClient(uint clientId, WsConnection conn)
        {
            if (IsStopping)
            {
                lock (_clientAdmissionLock)
                {
                    if (_clients.TryGetValue(clientId, out var current)
                        && ReferenceEquals(current, conn))
                    {
                        // Stop owns the registered connection snapshot and
                        // must send its graceful close before disposal. Mark
                        // the publication complete without closing the socket;
                        // Stop will remove and dispose it after the close drain.
                        if (_clientPublications.TryGetValue(clientId, out var publication))
                        {
                            publication.Cancelled = true;
                            publication.Completion.TrySetResult(true);
                        }
                        return;
                    }
                }
            }

            if (!TryRemoveClient(clientId, conn, out _))
            {
                CloseUnannouncedClient(conn);
                return;
            }
            CloseUnannouncedClient(conn);
        }

        private bool TryRemoveClient(uint clientId, WsConnection expectedConnection)
            => TryRemoveClient(clientId, expectedConnection, out _);

        private bool TryRemoveClient(
            uint clientId,
            WsConnection expectedConnection,
            out bool announced)
        {
            announced = true;
            lock (_clientAdmissionLock)
            {
                if (!_clients.TryGetValue(clientId, out var currentConnection)
                    || !ReferenceEquals(currentConnection, expectedConnection))
                {
                    return false;
                }
                var removed = _clients.TryRemove(clientId, out _);
                if (_clientPublications.TryGetValue(clientId, out var publication))
                {
                    announced = publication.Announced;
                    publication.Cancelled = true;
                    if (!publication.Announced)
                    {
                        _clientPublications.Remove(clientId);
                        publication.Completion.TrySetResult(true);
                    }
                }

                return removed;
            }
        }

        private static void CloseUnannouncedClient(WsConnection conn)
        {
            try { conn?.Dispose(); } catch { }
        }

        internal void RecordLivenessEnqueueResult(EnqueueResult result)
        {
            RecordDroppedDataFrames(result.DroppedDataFrames);
        }

        private void HandleEnqueueResult(uint clientId, WsConnection conn, EnqueueResult result, string operation)
        {
            RecordDroppedDataFrames(result.DroppedDataFrames);
            if (result.ShouldLogDataDrop)
            {
                _logger.LogWarning(
                    $"Client {clientId} send queue dropped {result.DroppedDataFrames} stale data frame(s); total dropped={result.TotalDroppedDataFrames}.");
            }

            if (result.ShouldDisconnect)
            {
                Interlocked.Increment(ref _totalControlOverflowDisconnects);
                _logger.LogWarning($"Client {clientId} send queue overflowed on control frame during {operation}; disconnecting.");
                DisconnectClient(clientId, conn);
            }
        }

        private void RecordDroppedDataFrames(int count)
        {
            if (count > 0)
                Interlocked.Add(ref _totalDroppedDataFrames, count);
        }
    }
}
