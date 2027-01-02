// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Independent Foxglove WebSocket/WSS live output sink and inbound client publisher bridge.

using System;
using System.Collections.Generic;
using System.Threading;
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

        /// <summary>Callback signature carrying SDK-accepted client channel schema metadata.</summary>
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

            if (_onClientInbound != null && runtime.Session != null)
                runtime.Session.OnClientPublishedMessage += HandleClientPublishedMessage;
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
                if (runtime?.Session != null)
                    runtime.Session.OnClientPublishedMessage -= HandleClientPublishedMessage;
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

        private void HandleClientPublishedMessage(uint clientId, AdvertiseChannel channel, byte[] payload)
        {
            if (IsStopRequested || _onClientInbound == null || channel == null)
                return;

            var copy = payload == null ? Array.Empty<byte>() : (byte[])payload.Clone();
            _onClientInbound(
                clientId,
                channel.Id,
                channel.Topic,
                channel.Encoding,
                channel.SchemaName ?? string.Empty,
                channel.SchemaEncoding ?? string.Empty,
                channel.Schema ?? string.Empty,
                copy,
                _clockNs());
        }
    }
}
