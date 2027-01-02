// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Session
// Purpose: Tracks client-advertised channels and routes client-published
// binary messages for FoxgloveSession.

using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Owns channels advertised by Foxglove clients and routes client-published payloads
    /// to recording, graph metadata, and the session callback.
    /// </summary>
    internal sealed class SessionClientPublishHandler
    {
        internal const int MaxClientPublishedChannelsPerClient = 256;
        internal const int MaxTotalClientPublishedChannels = 4096;
        internal const int MaxClientPublishedSchemaBytes = 1024 * 1024;
        internal const int MaxClientPublishedTopicBytes = 4096;
        internal const int MaxClientPublishedEncodingBytes = 256;
        internal const int MaxClientPublishedSchemaNameBytes = 1024;
        internal const int MaxClientPublishedSchemaEncodingBytes = 256;
        internal const long MaxClientPublishedDescriptorBytesPerClient = 4L * 1024L * 1024L;
        internal const long MaxTotalClientPublishedDescriptorBytes = 16L * 1024L * 1024L;

        private readonly Func<McapRecorder> _recorderProvider;
        private readonly IFoxgloveClock _clock;
        private readonly IFoxgloveLogger _logger;
        private readonly SessionGraphHandler _graph;
        private readonly Action<uint, uint, string, string, byte[]> _messageCallback;
        private readonly Action<uint, AdvertiseChannel, byte[]> _descriptorCallback;
        private readonly Func<string, bool> _encodingSupported;
        private readonly Dictionary<(uint clientId, uint chId), AdvertiseChannel> _clientChannels = new();
        private readonly Dictionary<(uint clientId, uint chId), long> _channelDescriptorBytes = new();
        private readonly Dictionary<uint, long> _clientDescriptorBytes = new();
        private readonly HashSet<uint> _budgetWarnedClients = new();
        private readonly List<(uint clientId, uint chId)> _clientChannelRemovalScratch = new();
        private readonly object _clientChannelsLock = new();
        private long _totalDescriptorBytes;

        public SessionClientPublishHandler(
            Func<McapRecorder> recorderProvider,
            IFoxgloveClock clock,
            IFoxgloveLogger logger,
            SessionGraphHandler graph,
            Action<uint, uint, string, string, byte[]> messageCallback,
            Func<string, bool> encodingSupported = null,
            Action<uint, AdvertiseChannel, byte[]> descriptorCallback = null)
        {
            _recorderProvider = recorderProvider ?? (() => null);
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _logger = logger ?? new ConsoleLogger();
            _graph = graph ?? throw new ArgumentNullException(nameof(graph));
            _messageCallback = messageCallback ?? ((_, _, _, _, _) => { });
            _descriptorCallback = descriptorCallback;
            _encodingSupported = encodingSupported ?? (encoding =>
                string.Equals(encoding, "json", StringComparison.OrdinalIgnoreCase));
        }

        public void Clear()
        {
            lock (_clientChannelsLock)
            {
                _clientChannels.Clear();
                _channelDescriptorBytes.Clear();
                _clientDescriptorBytes.Clear();
                _totalDescriptorBytes = 0;
                _budgetWarnedClients.Clear();
            }
        }

        public void RemoveClient(uint clientId)
        {
            var removedGraphTopics = new List<(uint channelId, string topic)>();
            lock (_clientChannelsLock)
            {
                _clientChannelRemovalScratch.Clear();
                foreach (var key in _clientChannels.Keys)
                {
                    if (key.clientId == clientId)
                        _clientChannelRemovalScratch.Add(key);
                }

                foreach (var k in _clientChannelRemovalScratch)
                {
                    if (_clientChannels.Remove(k, out var ch))
                    {
                        ReleaseDescriptorBytesUnderLock(k);
                        removedGraphTopics.Add((k.chId, ch.Topic));
                    }
                }

                _clientChannelRemovalScratch.Clear();
                _clientDescriptorBytes.Remove(clientId);
                _budgetWarnedClients.Remove(clientId);
            }

            foreach (var (channelId, topic) in removedGraphTopics)
                _graph.RemoveClientPublishedTopic(clientId, channelId, topic);
        }

        public void Advertise(uint clientId, string json)
        {
            try
            {
                var msg = JsonConvert.DeserializeObject<Advertise>(json);
                var channels = msg?.Channels ?? new List<AdvertiseChannel>();
                var deduped = new Dictionary<uint, AdvertiseChannel>();
                foreach (var ch in channels)
                {
                    if (ch == null
                        || string.IsNullOrWhiteSpace(ch.Topic)
                        || string.IsNullOrWhiteSpace(ch.Encoding))
                    {
                        _logger.LogWarning(
                            $"Client advertise batch rejected atomically from client {clientId}; no channels from this batch were applied: channel topic and encoding are required");
                        return;
                    }

                    if (!IsSupportedClientEncoding(ch.Encoding))
                    {
                        _logger.LogWarning(
                            $"Client advertise batch rejected atomically from client {clientId}; unsupported encoding '{ch.Encoding}'");
                        return;
                    }

                    if (Utf8ByteCount(ch.Topic) > MaxClientPublishedTopicBytes
                        || Utf8ByteCount(ch.Encoding) > MaxClientPublishedEncodingBytes
                        || Utf8ByteCount(ch.SchemaName) > MaxClientPublishedSchemaNameBytes
                        || Utf8ByteCount(ch.SchemaEncoding) > MaxClientPublishedSchemaEncodingBytes
                        || SchemaByteCount(ch) > MaxClientPublishedSchemaBytes)
                    {
                        WarnBudgetRejected(clientId, "client-published channel descriptor field exceeds the byte budget");
                        return;
                    }

                    if (deduped.TryGetValue(ch.Id, out var duplicate)
                        && !SameChannelDescriptor(duplicate, ch))
                    {
                        _logger.LogWarning(
                            $"Client advertise batch rejected atomically from client {clientId}; duplicate channel id {ch.Id} has conflicting descriptors");
                        return;
                    }

                    deduped[ch.Id] = ch;
                }

                var staleGraphTopics = new List<(uint channelId, string topic)>();
                List<AdvertiseChannel> acceptedChannels = null;
                string budgetRejectionReason = null;
                bool shouldLogBudgetRejection = false;
                lock (_clientChannelsLock)
                {
                    var newChannelCount = 0;
                    long newDescriptorBytes = 0;
                    foreach (var ch in deduped.Values)
                    {
                        if (!_clientChannels.ContainsKey((clientId, ch.Id)))
                        {
                            newChannelCount++;
                            newDescriptorBytes = checked(newDescriptorBytes + DescriptorByteCount(ch));
                        }
                    }

                    var clientChannelCount = 0;
                    foreach (var key in _clientChannels.Keys)
                    {
                        if (key.clientId == clientId)
                            clientChannelCount++;
                    }

                    _clientDescriptorBytes.TryGetValue(clientId, out var existingClientBytes);

                    if (clientChannelCount + newChannelCount > MaxClientPublishedChannelsPerClient)
                    {
                        budgetRejectionReason = "client-published channel count exceeds the per-client budget";
                        shouldLogBudgetRejection = TryMarkBudgetRejectedUnderLock(clientId);
                    }
                    else if (_clientChannels.Count + newChannelCount > MaxTotalClientPublishedChannels)
                    {
                        budgetRejectionReason = "client-published channel count exceeds the total budget";
                        shouldLogBudgetRejection = TryMarkBudgetRejectedUnderLock(clientId);
                    }
                    else if (checked(existingClientBytes + newDescriptorBytes) > MaxClientPublishedDescriptorBytesPerClient)
                    {
                        budgetRejectionReason = "client-published descriptor bytes exceed the per-client budget";
                        shouldLogBudgetRejection = TryMarkBudgetRejectedUnderLock(clientId);
                    }
                    else if (checked(_totalDescriptorBytes + newDescriptorBytes) > MaxTotalClientPublishedDescriptorBytes)
                    {
                        budgetRejectionReason = "client-published descriptor bytes exceed the total budget";
                        shouldLogBudgetRejection = TryMarkBudgetRejectedUnderLock(clientId);
                    }
                    else
                    {
                        acceptedChannels = new List<AdvertiseChannel>(deduped.Values);
                        foreach (var ch in acceptedChannels)
                        {
                            var key = (clientId, ch.Id);
                            if (_clientChannels.TryGetValue(key, out var previous)
                                && !SameChannelDescriptor(previous, ch))
                            {
                                budgetRejectionReason = $"client-published channel id {ch.Id} is already active with a conflicting descriptor";
                                shouldLogBudgetRejection = TryMarkBudgetRejectedUnderLock(clientId);
                                acceptedChannels = null;
                                break;
                            }
                        }

                        if (acceptedChannels != null)
                        {
                            foreach (var ch in acceptedChannels)
                            {
                                var key = (clientId, ch.Id);
                                if (_clientChannels.ContainsKey(key))
                                    continue;

                                var snapshot = ch.CreateImmutableSnapshot();
                                var bytes = DescriptorByteCount(snapshot);
                                _clientChannels[key] = snapshot;
                                _channelDescriptorBytes[key] = bytes;
                                _clientDescriptorBytes[clientId] = checked(
                                    (_clientDescriptorBytes.TryGetValue(clientId, out var currentClientBytes) ? currentClientBytes : 0L) + bytes);
                                _totalDescriptorBytes = checked(_totalDescriptorBytes + bytes);
                            }
                        }
                    }
                }

                if (budgetRejectionReason != null)
                {
                    LogBudgetRejected(clientId, budgetRejectionReason, shouldLogBudgetRejection);
                    return;
                }

                foreach (var (channelId, topic) in staleGraphTopics)
                    _graph.RemoveClientPublishedTopic(clientId, channelId, topic);

                foreach (var ch in acceptedChannels)
                {
                    _graph.AddClientPublishedTopic(clientId, ch.Id, ch.Topic);
                }

                _graph.BroadcastUpdate();
            }
            catch (Exception ex) { _logger.LogWarning($"Client advertise parse error from client {clientId}: {ex.Message}"); }
        }

        private void WarnBudgetRejected(uint clientId, string reason)
        {
            bool shouldLog;
            lock (_clientChannelsLock)
            {
                shouldLog = TryMarkBudgetRejectedUnderLock(clientId);
            }

            LogBudgetRejected(clientId, reason, shouldLog);
        }

        private bool TryMarkBudgetRejectedUnderLock(uint clientId)
        {
            // Caller must hold _clientChannelsLock; the wrapper above covers outside-lock callers.
            return _budgetWarnedClients.Add(clientId);
        }

        private void LogBudgetRejected(uint clientId, string reason, bool shouldLog)
        {
            if (!shouldLog)
                return;

            _logger.LogWarning(
                $"Client advertise batch rejected atomically from client {clientId}; no channels from this batch were applied: {reason}");
        }

        private static int SchemaByteCount(AdvertiseChannel channel)
        {
            return Utf8ByteCount(channel?.Schema);
        }

        private static int Utf8ByteCount(string value)
        {
            return string.IsNullOrEmpty(value) ? 0 : Encoding.UTF8.GetByteCount(value);
        }

        private static long DescriptorByteCount(AdvertiseChannel channel)
        {
            if (channel == null)
                return 0L;

            return (long)Utf8ByteCount(channel.Topic)
                + Utf8ByteCount(channel.Encoding)
                + Utf8ByteCount(channel.SchemaName)
                + Utf8ByteCount(channel.SchemaEncoding)
                + Utf8ByteCount(channel.Schema);
        }

        private void ReleaseDescriptorBytesUnderLock((uint clientId, uint chId) key)
        {
            if (!_channelDescriptorBytes.Remove(key, out var bytes))
                return;

            _totalDescriptorBytes = Math.Max(0L, _totalDescriptorBytes - bytes);
            if (_clientDescriptorBytes.TryGetValue(key.clientId, out var current))
            {
                var remaining = current - bytes;
                if (remaining <= 0)
                    _clientDescriptorBytes.Remove(key.clientId);
                else
                    _clientDescriptorBytes[key.clientId] = remaining;
            }
        }

        public void Unadvertise(uint clientId, string json)
        {
            try
            {
                var msg = JsonConvert.DeserializeObject<Unadvertise>(json);
                var graphChanged = false;
                foreach (var chId in msg?.ChannelIds ?? new List<uint>())
                {
                    AdvertiseChannel ch;
                    lock (_clientChannelsLock)
                    {
                        var key = (clientId, chId);
                        if (!_clientChannels.TryGetValue(key, out ch))
                            continue;
                        _clientChannels.Remove(key);
                        ReleaseDescriptorBytesUnderLock(key);
                    }

                    _graph.RemoveClientPublishedTopic(clientId, chId, ch.Topic);
                    graphChanged = true;
                }

                if (graphChanged)
                    _graph.BroadcastUpdate();
            }
            catch (Exception ex) { _logger.LogWarning($"Client unadvertise parse error from client {clientId}: {ex.Message}"); }
        }

        public void RouteBinary(uint clientId, uint chId, byte[] payload)
        {
            AdvertiseChannel ch;
            lock (_clientChannelsLock)
            {
                if (!_clientChannels.TryGetValue((clientId, chId), out ch))
                    return;
            }

            var recorder = _recorderProvider();
            WriteClientMessageSafely(recorder, clientId, chId, payload, ch);
            try
            {
                _messageCallback(clientId, chId, ch.Topic, ch.Encoding, payload);
            }
            finally
            {
                InvokeDescriptorCallbackSafely(clientId, ch, payload);
            }
        }

        private void InvokeDescriptorCallbackSafely(uint clientId, AdvertiseChannel channel, byte[] payload)
        {
            var callback = _descriptorCallback;
            if (callback == null)
                return;

            foreach (var entry in callback.GetInvocationList())
            {
                try
                {
                    ((Action<uint, AdvertiseChannel, byte[]>)entry)(clientId, channel, payload);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"Client publish descriptor callback failed: {ex.Message}");
                }
            }
        }

        private void WriteClientMessageSafely(
            McapRecorder recorder,
            uint clientId,
            uint channelId,
            byte[] payload,
            AdvertiseChannel channel)
        {
            try
            {
                recorder?.WriteClientMessage(clientId, channelId, _clock.NowNs, payload,
                    channel.Topic, channel.Encoding, channel.SchemaName, channel.SchemaEncoding, channel.Schema);
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Client publish recording failed; live callback continues: {ex.Message}");
            }
        }

        private bool IsSupportedClientEncoding(string encoding)
            => !string.IsNullOrWhiteSpace(encoding) && _encodingSupported(encoding.Trim());

        private static bool SameChannelDescriptor(AdvertiseChannel left, AdvertiseChannel right)
            => string.Equals(left.Topic, right.Topic, StringComparison.Ordinal)
               && string.Equals(left.Encoding, right.Encoding, StringComparison.Ordinal)
               && string.Equals(left.SchemaName, right.SchemaName, StringComparison.Ordinal)
               && string.Equals(left.SchemaEncoding ?? string.Empty, right.SchemaEncoding ?? string.Empty, StringComparison.Ordinal)
               && string.Equals(left.Schema ?? string.Empty, right.Schema ?? string.Empty, StringComparison.Ordinal);
    }
}
