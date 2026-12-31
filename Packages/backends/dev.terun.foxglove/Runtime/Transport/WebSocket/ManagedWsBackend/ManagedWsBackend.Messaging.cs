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
        /// <summary>Send a UTF-8 text frame to a specific client.</summary>
        public void SendText(uint clientId, string json)
        {
            if (!_clients.TryGetValue(clientId, out var conn)) return;
            HandleEnqueueResult(clientId, conn, conn.SendText(json, FramePriority.Control), "SendText");
        }

        /// <summary>Send a binary frame to a specific client.</summary>
        public void SendBinary(uint clientId, byte[] data)
        {
            if (!_clients.TryGetValue(clientId, out var conn)) return;
            HandleEnqueueResult(clientId, conn, conn.SendBinary(data, FramePriority.Control), "SendBinary");
        }

        /// <summary>Send droppable live data to a specific client.</summary>
        public void SendDataBinary(uint clientId, byte[] data)
        {
            if (!_clients.TryGetValue(clientId, out var conn)) return;
            HandleEnqueueResult(clientId, conn, conn.SendBinary(data, FramePriority.Data), "SendDataBinary");
        }

        /// <summary>Send droppable live data with a shared body and client-specific prefix.</summary>
        void ISegmentedDataFoxgloveTransport.SendDataBinary(uint clientId, byte[] header, byte[] sharedBody)
        {
            if (!_clients.TryGetValue(clientId, out var conn)) return;
            HandleEnqueueResult(
                clientId,
                conn,
                conn.SendSegmentedBinary(header, sharedBody, FramePriority.Data),
                "SendDataBinary");
        }

        /// <summary>Send a UTF-8 text frame to every connected client.</summary>
        public void BroadcastText(string json)
        {
            var payload = Encoding.UTF8.GetBytes(json ?? string.Empty);
            foreach (var (id, conn) in SnapshotAnnouncedClients(FramePriority.Control, true, payload))
                HandleEnqueueResult(id, conn, conn.SendTextEncoded(payload, FramePriority.Control), "BroadcastText");
        }

        string ISubprotocolFoxgloveTransport.GetSubprotocol(uint clientId)
            => _clients.TryGetValue(clientId, out var conn) ? conn.Subprotocol : null;

        void ISubprotocolFoxgloveTransport.BroadcastTextExcept(string excludedSubprotocol, string json)
        {
            var payload = Encoding.UTF8.GetBytes(json ?? string.Empty);
            foreach (var (id, conn) in SnapshotAnnouncedClients(FramePriority.Control, true, payload, excludedSubprotocol))
                HandleEnqueueResult(id, conn, conn.SendTextEncoded(payload, FramePriority.Control), "BroadcastText");
        }

        /// <summary>Send a binary frame to every connected client.</summary>
        public void BroadcastBinary(byte[] data)
        {
            foreach (var (id, conn) in SnapshotAnnouncedClients(FramePriority.Control, false, data))
                HandleEnqueueResult(id, conn, conn.SendBinary(data, FramePriority.Control), "BroadcastBinary");
        }

        /// <summary>Send droppable live data binary frames to every connected client.</summary>
        public void BroadcastDataBinary(byte[] data)
        {
            foreach (var (id, conn) in SnapshotAnnouncedClients(FramePriority.Data, false, data))
                HandleEnqueueResult(id, conn, conn.SendBinary(data, FramePriority.Data), "BroadcastDataBinary");
        }

        private KeyValuePair<uint, WsConnection>[] SnapshotAnnouncedClients(
            FramePriority priority,
            bool text,
            byte[] payload,
            string excludedSubprotocol = null)
        {
            lock (_clientAdmissionLock)
            {
                var clients = new List<KeyValuePair<uint, WsConnection>>(_clients.Count);
                foreach (var pair in _clients)
                {
                    if (excludedSubprotocol != null && pair.Value.Subprotocol == excludedSubprotocol)
                        continue;

                    if (_clientPublications.TryGetValue(pair.Key, out var publication)
                        && !publication.CallbackCompleted)
                    {
                        if (priority == FramePriority.Control)
                            DeferPublicationControlLocked(publication, text, payload);
                        continue;
                    }

                    clients.Add(pair);
                }

                return clients.ToArray();
            }
        }

        private void DeferPublicationControlLocked(
            ClientPublication publication,
            bool text,
            byte[] payload)
        {
            var bytes = payload ?? Array.Empty<byte>();
            var maxFrames = ManagedWebSocketOptions.NormalizeMaxQueuedFrames(_options.MaxQueuedFramesPerClient);
            var maxBytes = ManagedWebSocketOptions.NormalizeMaxQueuedBytes(_options.MaxQueuedBytesPerClient);
            if (publication.PendingControlFrames.Count >= maxFrames
                || bytes.Length > maxBytes - publication.PendingControlBytes)
            {
                if (!publication.ControlOverflowed)
                {
                    publication.ControlOverflowed = true;
                    Interlocked.Increment(ref _totalControlOverflowDisconnects);
                }
                return;
            }

            publication.PendingControlFrames.Add(
                new PendingPublicationFrame(text, (byte[])bytes.Clone()));
            publication.PendingControlBytes += bytes.Length;
        }

        private static List<PendingPublicationFrame> TakePendingPublicationControlsLocked(
            ClientPublication publication)
        {
            if (publication.PendingControlFrames.Count == 0)
                return null;

            var pending = new List<PendingPublicationFrame>(publication.PendingControlFrames);
            publication.PendingControlFrames.Clear();
            publication.PendingControlBytes = 0;
            return pending;
        }

        /// <summary>Drop queued data frames for all clients while preserving protocol control frames.</summary>
        public void ClearDataQueues()
        {
            foreach (var (_, conn) in _clients)
                RecordDroppedDataFrames(conn.ClearDataFrames());
        }

        /// <summary>
        /// Drop queued data frames for one connected client while preserving
        /// protocol control frames. The clear is client-scoped, not
        /// channel-scoped, because queued data frames do not retain a channel
        /// index.
        /// </summary>
        public void ClearDataQueue(uint clientId)
        {
            if (_clients.TryGetValue(clientId, out var conn))
                RecordDroppedDataFrames(conn.ClearDataFrames());
        }

    }
}
