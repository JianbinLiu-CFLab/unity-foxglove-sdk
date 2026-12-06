// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Core
{
    public partial class ReplayController
    {
        /// <summary>Settled-scrub debounce before panel history is rebuilt, set to 250 ms.</summary>
        internal const ulong ScrubHistoryDebounceNs = 250_000_000UL;
        /// <summary>Maximum paused-scrub panel history window, set to the 30 seconds before the seek target.</summary>
        internal const ulong ScrubHistoryWindowNs = 30_000_000_000UL;
        /// <summary>Maximum settled history messages sent per Unity tick to avoid main-thread stalls.</summary>
        internal const int ScrubHistoryMaxMessagesPerTick = 256;
        /// <summary>Maximum messages retained for one settled history rebuild before transport headroom is applied.</summary>
        internal const int ScrubHistoryMaxMessagesPerRequest = 5000;
        /// <summary>Minimum transport frame headroom preserved while draining settled history messages.</summary>
        internal const int ScrubHistoryQueueReserveFrames = 32;
        /// <summary>Minimum transport byte headroom preserved while draining settled history messages.</summary>
        internal const int ScrubHistoryQueueReserveBytes = 512 * 1024;

        private readonly object _panelHistoryLock = new();
        private readonly ReplayPanelHistoryBuffer _panelHistory = new();

        /// <summary>
        /// Publish historical messages through <paramref name="timeNs"/> so
        /// Foxglove panels can rebuild time-series views after a paused seek.
        /// The scene uses a separate latest-state snapshot path.
        /// </summary>
        public void PublishSnapshot(FoxgloveSession session, ulong timeNs, uint? targetClientId = null)
        {
            lock (_replayEngineLock)
            {
                if (!Volatile.Read(ref _replayEnabled) || _replayEngine == null || session == null) return;
                var startNs = _replayEngine.StartTimeNs;
                var clampedTo = timeNs > _replayEngine.EndTimeNs ? _replayEngine.EndTimeNs : timeNs;
                if (clampedTo < startNs) clampedTo = startNs;

                lock (_panelHistoryLock)
                {
                    var subscribedClients = new HashSet<uint>();
                    if (targetClientId.HasValue)
                        subscribedClients.Add(targetClientId.Value);
                    else
                        subscribedClients = session.SnapshotSubscribedClientIds();

                    if (subscribedClients.Count == 0)
                    {
                        _panelHistory.CancelDrain();
                    }
                    else
                    {
                        var clientBuffers = new Dictionary<uint, List<McapMessage>>();
                        var historyQueryCache = new Dictionary<HistoryQueryKey, List<McapMessage>>();
                        foreach (var clientId in subscribedClients)
                        {
                            var clientChannels = session.SnapshotSubscribedChannelIds(clientId);
                            var replayChannels = new HashSet<ushort>();
                            foreach (var channelId in clientChannels)
                            {
                                if ((channelId & (uint)McapReplayEngine.ReplayChannelIdBase) != 0)
                                    replayChannels.Add((ushort)(channelId & 0xFFFF));
                            }

                            if (replayChannels.Count == 0)
                            {
                                clientBuffers[clientId] = new List<McapMessage>();
                                continue;
                            }

                            var clientFromNs = _panelHistory.GetHistoryFromTime(
                                clientId,
                                startNs,
                                clampedTo,
                                ScrubHistoryWindowNs);
                            var queryKey = new HistoryQueryKey(
                                clientFromNs,
                                clampedTo,
                                BuildHistoryChannelKey(replayChannels));
                            if (!historyQueryCache.TryGetValue(queryKey, out var clientBuffer))
                            {
                                clientBuffer = new List<McapMessage>();
                                _replayEngine.History(
                                    clientFromNs,
                                    clampedTo,
                                    clientBuffer,
                                    ScrubHistoryMaxMessagesPerRequest,
                                    replayChannels);
                                historyQueryCache.Add(queryKey, clientBuffer);
                            }
                            clientBuffers[clientId] = clientBuffer;
                        }

                        _panelHistory.BeginClientDrains(
                            clampedTo,
                            clientBuffers,
                            replaceExisting: !targetClientId.HasValue);
                    }
                }
            }

            DrainPanelHistory(session);
        }

        /// <summary>
        /// Sends the next batch of buffered scrub-history messages to the session,
        /// respecting replay queue headroom and per-tick history budgets.
        /// </summary>
        /// <param name="session">Session that receives replay history frames.</param>
        public void DrainPanelHistory(FoxgloveSession session)
        {
            lock (_panelHistoryLock)
                DrainPanelHistoryClientsLocked(session);
        }

        /// <summary>
        /// Cancels the current panel-history drain while leaving the last observed
        /// panel request time intact for debounce decisions.
        /// </summary>
        public void CancelPanelHistory()
        {
            lock (_panelHistoryLock)
                _panelHistory.CancelDrain();
        }

        /// <summary>Cancel history for one client without disturbing other clients.</summary>
        public void CancelPanelHistory(uint clientId)
        {
            lock (_panelHistoryLock)
                _panelHistory.CancelDrain(clientId);
        }

        /// <summary>
        /// Clears panel-history progress and debounce state after replay stops or
        /// the active replay source changes.
        /// </summary>
        public void ResetPanelHistoryProgress()
        {
            lock (_panelHistoryLock)
                _panelHistory.ResetDebounce();
        }

        /// <summary>Reset history progress for one client.</summary>
        public void ResetPanelHistoryProgress(uint clientId)
        {
            lock (_panelHistoryLock)
                _panelHistory.ResetDebounce(clientId);
        }

        private void DrainPanelHistoryClientsLocked(FoxgloveSession session)
        {
            _panelHistory.DrainClientsLocked(
                session,
                _channelTopicMap,
                _logger,
                ScrubHistoryMaxMessagesPerTick,
                ScrubHistoryQueueReserveFrames,
                ScrubHistoryQueueReserveBytes);
        }

        private static string BuildHistoryChannelKey(ISet<ushort> channelIds)
        {
            if (channelIds == null || channelIds.Count == 0)
                return string.Empty;

            var sorted = new List<ushort>(channelIds);
            sorted.Sort();
            var builder = new StringBuilder(sorted.Count * 6);
            for (var i = 0; i < sorted.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                builder.Append(sorted[i]);
            }

            return builder.ToString();
        }

        private readonly struct HistoryQueryKey : IEquatable<HistoryQueryKey>
        {
            public HistoryQueryKey(ulong fromNs, ulong toNs, string channelKey)
            {
                FromNs = fromNs;
                ToNs = toNs;
                ChannelKey = channelKey ?? string.Empty;
            }

            private ulong FromNs { get; }
            private ulong ToNs { get; }
            private string ChannelKey { get; }

            public bool Equals(HistoryQueryKey other)
                => FromNs == other.FromNs
                   && ToNs == other.ToNs
                   && string.Equals(ChannelKey, other.ChannelKey, StringComparison.Ordinal);

            public override bool Equals(object obj)
                => obj is HistoryQueryKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = FromNs.GetHashCode();
                    hash = (hash * 397) ^ ToNs.GetHashCode();
                    hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(ChannelKey);
                    return hash;
                }
            }
        }
    }
}
