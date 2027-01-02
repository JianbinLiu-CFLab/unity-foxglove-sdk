// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Independent Foxglove WebSocket/WSS live output sink and inbound client publisher bridge.

using System;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Terun.Recorder
{
    /// <summary>Hosts a Foxglove WebSocket (or WSS + token) server on its own isolated queue and relays inbound client messages.</summary>
    public sealed class FoxgloveWsOutputSink : QueuedRecorderSink
    {
        public const string SinkName = "foxglove-ws";
        private const int MaxCachedClientChannels = 4096;

        /// <summary>Callback signature carrying full client-advertised channel schema metadata.</summary>
        public delegate void ClientInboundHandler(
            uint clientId,
            uint channelId,
            string topic,
            string encoding,
            string schemaName,
            string schemaEncoding,
            string schemaContent,
            byte[] payload,
            long timestampNs);

        private readonly RecorderOptions _options;
        private readonly ClientInboundHandler _onClientInbound;
        private readonly Func<long> _clockNs;
        private readonly Dictionary<string, uint> _channelIdsByTopic = new Dictionary<string, uint>(StringComparer.Ordinal);
        private readonly Dictionary<(uint ClientId, uint ChannelId), AdvertiseChannel> _clientChannelMeta =
            new Dictionary<(uint ClientId, uint ChannelId), AdvertiseChannel>();
        private readonly object _clientSchemaGate = new object();

        private ManagedWsBackend _backend;
        private FoxgloveRuntime _runtime;
        private uint _nextChannelId = 1;
        private long _finalTransportDropped;

        public FoxgloveWsOutputSink(
            RecorderOptions options,
            ClientInboundHandler onClientInbound,
            Action<string, Exception> onFatalFault)
            : base(SinkName, options.MaxQueueMessagesPerOutput, onFatalFault)
        {
            _options = options;
            _onClientInbound = onClientInbound;
            _clockNs = options.ClockNs ?? HostMetricsInput.DefaultUnixTimestampNs;
        }

        public int? BoundPort => _backend?.BoundPort;

        protected override void OnStarting()
        {
            var host = RecorderSecurityPolicy.NormalizeFoxgloveBindHost(_options.FoxgloveHost);
            var wsOptions = new ManagedWebSocketOptions
            {
                SharedToken = _options.FoxgloveSharedToken ?? string.Empty,
            };

            var backend = _options.FoxgloveTls != null && !string.IsNullOrWhiteSpace(_options.FoxgloveTls.CertificatePfxPath)
                ? new ManagedWssBackend(_options.FoxgloveTls, wsOptions)
                : new ManagedWsBackend(wsOptions);

            var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry());
            try
            {
                runtime.Start(_options.FoxgloveServerName, host, _options.FoxglovePort);
            }
            catch
            {
                try { runtime.Dispose(); } catch { }
                try { backend.Dispose(); } catch { }
                throw;
            }

            _backend = backend;
            _runtime = runtime;

            if (_onClientInbound != null)
            {
                backend.OnTextReceived += HandleClientTextForSchemaCache;
                backend.OnClientDisconnected += HandleClientDisconnectedForSchemaCache;
                if (runtime.Session != null)
                    runtime.Session.OnClientMessageWithEncoding += HandleClientMessage;
            }
        }

        protected override void WriteSample(RecorderSample sample)
        {
            // Do not echo Foxglove client-published messages back as server channels.
            if (sample.FromClientInbound || _runtime == null)
                return;

            var (encoding, schemaName, schemaEncoding, schemaContent, payload) = McapOutputSink.EncodeSamplePayload(sample);
            var key = $"{sample.Topic}\0{encoding}\0{schemaName}";
            if (!_channelIdsByTopic.TryGetValue(key, out var channelId))
            {
                channelId = _nextChannelId++;
                _channelIdsByTopic.Add(key, channelId);
                _runtime.RegisterChannel(new AdvertiseChannel
                {
                    Id = channelId,
                    Topic = sample.Topic,
                    Encoding = encoding,
                    SchemaName = schemaName,
                    Schema = schemaContent,
                    SchemaEncoding = schemaEncoding,
                });
            }

            _runtime.Publish(channelId, payload, sample.TimestampNsUnsigned);
            IncrementWritten();
        }

        protected override void OnStopping()
        {
            var runtime = _runtime;
            var backend = _backend;
            _channelIdsByTopic.Clear();

            try
            {
                if (backend != null)
                {
                    backend.OnTextReceived -= HandleClientTextForSchemaCache;
                    backend.OnClientDisconnected -= HandleClientDisconnectedForSchemaCache;
                }
                if (runtime?.Session != null)
                    runtime.Session.OnClientMessageWithEncoding -= HandleClientMessage;
            }
            catch { }

            try { runtime?.Stop(); } catch { }

            if (backend != null)
            {
                try
                {
                    Interlocked.Exchange(ref _finalTransportDropped, backend.GetStatsSnapshot().TotalDroppedDataFrames);
                }
                catch { }
            }

            _runtime = null;
            _backend = null;

            lock (_clientSchemaGate)
                _clientChannelMeta.Clear();

            try { runtime?.Dispose(); } catch { }
            try { backend?.Dispose(); } catch { }
        }

        public override RecorderBackendStats GetStatsSnapshot()
        {
            var stats = base.GetStatsSnapshot();
            var backend = _backend;
            stats.Dropped += backend != null
                ? backend.GetStatsSnapshot().TotalDroppedDataFrames
                : Interlocked.Read(ref _finalTransportDropped);
            return stats;
        }

        private void HandleClientTextForSchemaCache(uint clientId, string json)
        {
            if (IsStopRequested || string.IsNullOrEmpty(json))
                return;
            if (json.IndexOf("advertise", StringComparison.Ordinal) < 0)
                return;

            try
            {
                var obj = JObject.Parse(json);
                var op = obj["op"]?.Value<string>();
                if (string.Equals(op, "advertise", StringComparison.Ordinal))
                    CacheAdvertisedChannels(clientId, json);
                else if (string.Equals(op, "unadvertise", StringComparison.Ordinal))
                    RemoveUnadvertisedChannels(clientId, json);
            }
            catch
            {
                // Protocol errors are handled by FoxgloveSession.
            }
        }

        private void CacheAdvertisedChannels(uint clientId, string json)
        {
            var msg = JsonConvert.DeserializeObject<Advertise>(json);
            var channels = msg?.Channels;
            if (channels == null || channels.Count == 0)
                return;

            var deduped = new Dictionary<uint, AdvertiseChannel>();
            foreach (var ch in channels)
            {
                if (ch == null || string.IsNullOrWhiteSpace(ch.Topic) || string.IsNullOrWhiteSpace(ch.Encoding))
                    return;
                if (deduped.TryGetValue(ch.Id, out var existing) && !SameDescriptor(existing, ch))
                    return;
                deduped[ch.Id] = ch;
            }

            lock (_clientSchemaGate)
            {
                var additions = 0;
                foreach (var ch in deduped.Values)
                {
                    var key = (clientId, ch.Id);
                    if (_clientChannelMeta.TryGetValue(key, out var existing))
                    {
                        if (!SameDescriptor(existing, ch))
                            return;
                    }
                    else
                    {
                        additions++;
                    }
                }

                if (_clientChannelMeta.Count + additions > MaxCachedClientChannels)
                    return;

                foreach (var ch in deduped.Values)
                {
                    var key = (clientId, ch.Id);
                    if (!_clientChannelMeta.ContainsKey(key))
                        _clientChannelMeta[key] = ch;
                }
            }
        }

        private void RemoveUnadvertisedChannels(uint clientId, string json)
        {
            var msg = JsonConvert.DeserializeObject<Unadvertise>(json);
            if (msg?.ChannelIds == null || msg.ChannelIds.Count == 0)
                return;

            lock (_clientSchemaGate)
            {
                foreach (var chId in msg.ChannelIds)
                    _clientChannelMeta.Remove((clientId, chId));
            }
        }

        private void HandleClientDisconnectedForSchemaCache(uint clientId)
        {
            lock (_clientSchemaGate)
            {
                var toRemove = new List<(uint ClientId, uint ChannelId)>();
                foreach (var key in _clientChannelMeta.Keys)
                {
                    if (key.ClientId == clientId)
                        toRemove.Add(key);
                }
                foreach (var key in toRemove)
                    _clientChannelMeta.Remove(key);
            }
        }

        private void HandleClientMessage(uint clientId, uint channelId, string topic, string encoding, byte[] payload)
        {
            if (IsStopRequested || _onClientInbound == null)
                return;

            var schemaName = string.Empty;
            var schemaEncoding = string.Empty;
            var schemaContent = string.Empty;
            lock (_clientSchemaGate)
            {
                if (_clientChannelMeta.TryGetValue((clientId, channelId), out var meta)
                    && string.Equals(meta.Topic, topic, StringComparison.Ordinal)
                    && string.Equals(meta.Encoding, encoding, StringComparison.Ordinal))
                {
                    schemaName = meta.SchemaName ?? string.Empty;
                    schemaEncoding = meta.SchemaEncoding ?? string.Empty;
                    schemaContent = meta.Schema ?? string.Empty;
                }
            }

            var copy = payload == null ? Array.Empty<byte>() : (byte[])payload.Clone();
            _onClientInbound(clientId, channelId, topic, encoding, schemaName, schemaEncoding, schemaContent, copy, _clockNs());
        }

        private static bool SameDescriptor(AdvertiseChannel left, AdvertiseChannel right)
            => string.Equals(left.Topic, right.Topic, StringComparison.Ordinal)
               && string.Equals(left.Encoding, right.Encoding, StringComparison.Ordinal)
               && string.Equals(left.SchemaName ?? string.Empty, right.SchemaName ?? string.Empty, StringComparison.Ordinal)
               && string.Equals(left.SchemaEncoding ?? string.Empty, right.SchemaEncoding ?? string.Empty, StringComparison.Ordinal)
               && string.Equals(left.Schema ?? string.Empty, right.Schema ?? string.Empty, StringComparison.Ordinal);
    }
}
