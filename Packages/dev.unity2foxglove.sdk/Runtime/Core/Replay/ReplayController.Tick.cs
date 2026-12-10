// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Replay
// Purpose: Manages MCAP replay lifecycle — loads an .mcap file, registers
// replay channels on the session, and ticks the replay engine each frame
// to emit messages in log-time order. Forwards replay data to listeners.

using System;
using System.Collections.Generic;
using System.Threading;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;

namespace Unity.FoxgloveSDK.Core
{
    public partial class ReplayController
    {
        internal void Tick(FoxgloveSession session, ulong nowNs, out Exception readFailure)
            => readFailure = TickCore(session, nowNs, deferCallbacks: true, captureReadFailure: true);

        private Exception TickCore(FoxgloveSession session, ulong nowNs, bool deferCallbacks, bool captureReadFailure)
        {
            IReadOnlyList<McapMessage> messages;
            (long Generation, ulong SessionId, ulong StartTimeNs, IReadOnlyDictionary<ushort, ReplayChannelContext> Channels) scope;
            lock (_replayEngineLock)
            {
                if (!Volatile.Read(ref _replayEnabled) || _replayEngine == null) return null;
                IReadOnlyList<McapMessage> tickMessages;
                try
                {
                    tickMessages = _replayEngine.Tick(nowNs, _replayTickBuffer);
                }
                catch (Exception failure) when (captureReadFailure && IsReplayReadFailure(failure))
                {
                    return failure;
                }
                messages = tickMessages == null || tickMessages.Count == 0
                    ? Array.Empty<McapMessage>()
                    : new List<McapMessage>(tickMessages);
                scope = (_replayCallbackGeneration, _replaySessionId, _replayEngine.StartTimeNs, _channelContextMap);
            }

            // Engine state is captured under its lock; transport/session fanout
            // must happen after release to preserve the global lock order.
            if (messages.Count > 0)
                PublishTickMessages(session, messages, nowNs, scope);

            if (!deferCallbacks)
                DrainReplayCallbacks();
            return null;
        }

        internal static bool IsReplayReadFailure(Exception failure)
            => failure is System.IO.InvalidDataException || failure is System.IO.IOException;

        internal void ReportReplayReadFailure(string operation, Exception failure)
            => _logger?.LogWarning($"MCAP replay {operation}: {failure.Message}");

        private void PublishTickMessages(
            FoxgloveSession session,
            IReadOnlyList<McapMessage> messages,
            ulong nowNs,
            (long Generation, ulong SessionId, ulong StartTimeNs, IReadOnlyDictionary<ushort, ReplayChannelContext> Channels) scope)
        {
            if (session == null || !IsReplayCallbackCurrent(scope.Generation)) return;
            const string source = "Tick";
            if (nowNs > 0)
            {
                var frame = BinaryEncoding.EncodeTime(nowNs);
                if (FoxgloveReplayTrace.TryTime(source, nowNs, "data", out var trace))
                    _logger.LogWarning(trace);
                if (IsReplayCallbackCurrent(scope.Generation))
                    session.BroadcastReplayBinary(frame);
            }

            ulong latestLogTime = 0;
            var sceneContexts = new List<ReplayMessageContext>(messages.Count);
            foreach (var msg in messages)
            {
                if (!IsReplayCallbackCurrent(scope.Generation))
                    return;

                var replayId = (uint)(McapReplayEngine.ReplayChannelIdBase | msg.ChannelId);
                var channel = default(ReplayChannelContext);
                scope.Channels?.TryGetValue(msg.ChannelId, out channel);
                session.PublishReplay(replayId, msg.Data, msg.LogTime, source, channel.Topic);
                if (msg.LogTime > latestLogTime) latestLogTime = msg.LogTime;
                if (channel.Topic != null)
                    sceneContexts.Add(CreateReplayMessageContext(msg, channel, scope.StartTimeNs, scope.SessionId));
            }

            lock (_replayEngineLock)
            {
                if (IsReplayCallbackCurrent(scope.Generation))
                    QueueReplaySceneBatch(sceneContexts, latestLogTime, source);
            }
        }
    }
}
