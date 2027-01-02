// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Independent Foxglove WebSocket/WSS live output sink and inbound client publisher bridge.

using System;
using System.Collections.Generic;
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

        private readonly RecorderOptions _options;
        private readonly Action<uint, uint, string, string, byte[], long> _onClientInbound;
        private readonly Func<long> _clockNs;
        private readonly Dictionary<string, uint> _channelIdsByTopic = new Dictionary<string, uint>(StringComparer.Ordinal);

        private ManagedWsBackend _backend;
        private FoxgloveRuntime _runtime;
        private uint _nextChannelId = 1;

        public FoxgloveWsOutputSink(
            RecorderOptions options,
            Action<uint, uint, string, string, byte[], long> onClientInbound,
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
            var host = string.IsNullOrWhiteSpace(_options.FoxgloveHost) ? "127.0.0.1" : _options.FoxgloveHost.Trim();
            var wsOptions = new ManagedWebSocketOptions
            {
                SharedToken = _options.FoxgloveSharedToken ?? string.Empty,
            };

            _backend = _options.FoxgloveTls != null && !string.IsNullOrWhiteSpace(_options.FoxgloveTls.CertificatePfxPath)
                ? new ManagedWssBackend(_options.FoxgloveTls, wsOptions)
                : new ManagedWsBackend(wsOptions);

            _runtime = new FoxgloveRuntime(_backend, new SystemClock(), new DefaultSchemaRegistry());
            _runtime.Start(_options.FoxgloveServerName, host, _options.FoxglovePort);

            if (_onClientInbound != null && _runtime.Session != null)
            {
                _runtime.Session.OnClientMessageWithEncoding += HandleClientMessage;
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
            _runtime = null;
            _backend = null;
            _channelIdsByTopic.Clear();

            try
            {
                if (runtime?.Session != null)
                    runtime.Session.OnClientMessageWithEncoding -= HandleClientMessage;
            }
            catch { }

            try { runtime?.Stop(); } catch { }
            try { runtime?.Dispose(); } catch { }
            try { backend?.Dispose(); } catch { }
        }

        public override RecorderBackendStats GetStatsSnapshot()
        {
            var stats = base.GetStatsSnapshot();
            var backend = _backend;
            if (backend != null)
            {
                var wsStats = backend.GetStatsSnapshot();
                stats.Dropped += wsStats.TotalDroppedDataFrames;
            }
            return stats;
        }

        private void HandleClientMessage(uint clientId, uint channelId, string topic, string encoding, byte[] payload)
        {
            if (IsStopRequested || _onClientInbound == null)
                return;
            var copy = payload == null ? Array.Empty<byte>() : (byte[])payload.Clone();
            _onClientInbound(clientId, channelId, topic, encoding, copy, _clockNs());
        }
    }
}
