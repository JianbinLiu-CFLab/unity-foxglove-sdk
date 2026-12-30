// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Session
// Purpose: Sends channel announcements in the form each client negotiated.

using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Sends inline-schema announcements to most clients and schema-table announcements to
    /// foxglove.sdk.v1.1 clients. Callers must serialize access.
    /// </summary>
    internal sealed class SessionChannelBroadcaster
    {
        private readonly IFoxgloveTransport _transport;
        private readonly ISubprotocolFoxgloveTransport _subprotocolTransport;
        // foxglove.sdk.v1.1 clients that received their snapshot.
        private readonly Dictionary<uint, SessionSchemaTable> _schemaTables = new();

        internal SessionChannelBroadcaster(IFoxgloveTransport transport)
        {
            _transport = transport;
            _subprotocolTransport = transport as ISubprotocolFoxgloveTransport;
        }

        internal void Advertise(AdvertiseChannel channel, string inlineJson)
            => Broadcast(
                inlineJson,
                (clientId, table) => table.SendAdvertise(
                    new[] { channel },
                    json => _transport.SendText(clientId, json)));

        internal void Unadvertise(string json)
            => Broadcast(json, (clientId, _) => _transport.SendText(clientId, json));

        /// <summary>Sends the current channels to one client, right after its serverInfo.</summary>
        internal void SendSnapshot(uint clientId, IReadOnlyCollection<AdvertiseChannel> channels)
        {
            if (_subprotocolTransport?.GetSubprotocol(clientId) == Subprotocol.SdkV1_1)
            {
                // The client cleared its schema table on serverInfo.
                var table = _schemaTables[clientId] = new SessionSchemaTable();
                if (channels.Count > 0)
                    table.SendAdvertise(channels, json => _transport.SendText(clientId, json));
            }
            else if (channels.Count > 0)
            {
                _transport.SendText(clientId, JsonConvert.SerializeObject(new Advertise
                {
                    Channels = channels as List<AdvertiseChannel> ?? new List<AdvertiseChannel>(channels)
                }));
            }
        }

        internal void RemoveClient(uint clientId) => _schemaTables.Remove(clientId);

        /// <summary>
        /// A schema-table client without a table has not received its snapshot yet. It is skipped,
        /// because the snapshot will contain the current channels.
        /// </summary>
        private void Broadcast(string inlineJson, Action<uint, SessionSchemaTable> sendToTableClient)
        {
            if (_subprotocolTransport == null)
            {
                _transport.BroadcastText(inlineJson);
                return;
            }

            _subprotocolTransport.BroadcastTextExcept(Subprotocol.SdkV1_1, inlineJson);
            // A failed send can disconnect the client and remove its table on this thread.
            foreach (var pair in new List<KeyValuePair<uint, SessionSchemaTable>>(_schemaTables))
                sendToTableClient(pair.Key, pair.Value);
        }
    }
}
