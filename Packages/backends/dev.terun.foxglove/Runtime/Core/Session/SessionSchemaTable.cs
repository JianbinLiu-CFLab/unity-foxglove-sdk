// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Session
// Purpose: Schemas already sent to one foxglove.sdk.v1.1 client.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Protocol;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Assigns connection-scoped schema IDs and sends each schema once.
    /// Callers must serialize access so a definition is queued before any reference to it.
    /// </summary>
    internal sealed class SessionSchemaTable
    {
        // Keyed by a hash of the data, so the table does not keep every schema text for the whole connection.
        private readonly Dictionary<(string name, string encoding, string dataHash), uint> _ids = new();
        private uint _lastId;

        internal void SendAdvertise(IEnumerable<AdvertiseChannel> channels, Action<string> send)
        {
            var message = new AdvertiseWithSchemaTable();
            var added = new List<(string name, string encoding, string dataHash)>();
            foreach (var channel in channels)
            {
                message.Channels.Add(new AdvertiseSchemaChannel
                {
                    Id = channel.Id,
                    Topic = channel.Topic,
                    Encoding = channel.Encoding,
                    SchemaId = GetOrAddSchema(channel, message.Schemas, added)
                });
            }

            try
            {
                send(JsonConvert.SerializeObject(message));
            }
            catch
            {
                // The client may not have received these definitions. Send them
                // again next time, under new IDs in case it did.
                foreach (var key in added)
                    _ids.Remove(key);
                throw;
            }
        }

        private uint? GetOrAddSchema(
            AdvertiseChannel channel,
            List<AdvertiseSchema> schemas,
            List<(string name, string encoding, string dataHash)> added)
        {
            var encoding = channel.SchemaEncoding ?? string.Empty;
            if (encoding.Length == 0 && channel.SchemaName.Length == 0 && channel.Schema.Length == 0)
                return null;

            // A v1 client infers a missing schema encoding, but the table entry requires one.
            if (encoding.Length == 0 && channel.Schema.Length > 0)
                encoding = FoxgloveSession.ExpectedSchemaEncodingForMessageEncoding(channel.Encoding) ?? string.Empty;

            var key = (channel.SchemaName, encoding, HashData(channel.Schema));
            if (_ids.TryGetValue(key, out var id))
                return id;

            id = ++_lastId;
            _ids.Add(key, id);
            added.Add(key);
            schemas.Add(new AdvertiseSchema
            {
                Id = id,
                Name = channel.SchemaName,
                Encoding = encoding,
                Data = channel.Schema
            });
            return id;
        }

        private static string HashData(string data)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(data)));
        }
    }
}
