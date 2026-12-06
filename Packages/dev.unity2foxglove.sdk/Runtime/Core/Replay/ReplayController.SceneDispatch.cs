// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Core
{
    public partial class ReplayController
    {
        /// <summary>Reusable paused-seek snapshot buffer to avoid per-request list allocations.</summary>
        private readonly List<McapMessage> _replaySnapshotBuffer = new();
        private ExternalReplayCursorReceipt _externalCursorReceipt;
        private readonly object _replayHandlersGate = new();

        /// <summary>
        /// Fires when the replay engine outputs a message.
        /// <para>First argument is the topic, second is the raw message data.</para>
        /// </summary>
        private Action<string, byte[]>[] _replayMessageHandlers = Array.Empty<Action<string, byte[]>>();
        private Action<ReplayMessageContext>[] _replayMessageContextHandlers = Array.Empty<Action<ReplayMessageContext>>();
        private Action<ReplayBatchContext>[] _replayBatchCompletedHandlers = Array.Empty<Action<ReplayBatchContext>>();

        public event Action<string, byte[]> OnReplayMessage
        {
            add { AddHandler(ref _replayMessageHandlers, _replayHandlersGate, value); }
            remove { RemoveHandler(ref _replayMessageHandlers, _replayHandlersGate, value); }
        }

        public event Action<ReplayMessageContext> OnReplayMessageContext
        {
            add { AddHandler(ref _replayMessageContextHandlers, _replayHandlersGate, value); }
            remove { RemoveHandler(ref _replayMessageContextHandlers, _replayHandlersGate, value); }
        }

        public event Action<ReplayBatchContext> OnReplayBatchCompleted
        {
            add { AddHandler(ref _replayBatchCompletedHandlers, _replayHandlersGate, value); }
            remove { RemoveHandler(ref _replayBatchCompletedHandlers, _replayHandlersGate, value); }
        }

        private static void AddHandler<T>(ref T[] cache, object handlersGate, T handler) where T : Delegate
        {
            lock (handlersGate)
            {
                cache = ToTypedHandlerArray<T>(
                    Delegate.Combine(Delegate.Combine((Delegate[])(object)cache), handler));
            }
        }

        private static void RemoveHandler<T>(ref T[] cache, object handlersGate, T handler) where T : Delegate
        {
            lock (handlersGate)
            {
                cache = ToTypedHandlerArray<T>(
                    Delegate.Remove(Delegate.Combine((Delegate[])(object)cache), handler));
            }
        }

        // LINQ-free conversion: ReplayController must not import System.Linq (see 134-3K-2).
        private static T[] ToTypedHandlerArray<T>(Delegate combined) where T : Delegate
        {
            if (combined == null)
                return Array.Empty<T>();

            var invocationList = combined.GetInvocationList();
            var result = new T[invocationList.Length];
            for (var i = 0; i < invocationList.Length; i++)
                result[i] = (T)invocationList[i];
            return result;
        }

        /// <summary>
        /// Advance replay messages through <paramref name="timeNs"/> for Unity
        /// scene listeners only. This is used when Foxglove Remote files owns
        /// the data timeline; Foxglove already reads MCAP bytes directly, so
        /// Unity should not publish replay MessageData back over WebSocket.
        /// </summary>
        public void ApplyTickToScene(ulong timeNs)
            => ApplyTickToScene(timeNs, deferCallbacks: false);

        /// <summary>
        /// Advance replay messages for scene listeners with optional deferred
        /// callback draining.
        /// </summary>
        public void ApplyTickToScene(ulong timeNs, bool deferCallbacks)
        {
            var receipt = TakeExternalCursorReceipt();
            ReplayCursorDispatchIssue? issue = null;
            try
            {
                lock (_replayEngineLock)
                {
                    if (!IsEnabled || _replayEngine == null
                        || (receipt != null && (!_replayEngine.IsLoaded || !_replayEngine.CanSeek)))
                    {
                        issue = ReplayCursorDispatchIssue.ReplayUnavailable;
                        return;
                    }

                    // External-clock following: the scene MUST reach the Foxglove cursor
                    // time every frame, or it lags further behind on every tick. The
                    // engine's per-tick cap protects the *live* main-thread playback path
                    // from bursts; it must not throttle external-cursor advance, or dense
                    // (100Hz+ multi-topic) recordings accumulate unbounded delay. Per-frame
                    // render-rate intervals are small; large jumps use the seek path, so an
                    // uncapped drain here stays cheap.
                    var savedCap = _replayEngine.MaxMessagesPerTick;
                    _replayEngine.MaxMessagesPerTick = 0;
                    try
                    {
                        issue = ReplayCursorDispatchIssue.QueryFailed;
                        var messages = _replayEngine.Tick(timeNs, _replayTickBuffer);
                        issue = null;
                        var count = messages?.Count ?? 0;
                        if (receipt == null && count == 0)
                            return;

                        var batchLogTimeNs = count == 0 ? timeNs : messages[count - 1].LogTime;
                        if (!QueueReplaySceneBatch(messages, batchLogTimeNs, "ExternalCursor", receipt, ReplayCursorDispatchPath.Range))
                            issue = ReplayCursorDispatchIssue.QueueFull;
                    }
                    finally
                    {
                        _replayEngine.MaxMessagesPerTick = savedCap;
                    }
                }
            }
            finally
            {
                if (issue.HasValue)
                    receipt?.ReportIssue(issue.Value);
            }

            if (!deferCallbacks)
                DrainReplayCallbacks();
        }

        internal void SetExternalCursorReceipt(ExternalReplayCursorReceipt receipt)
            => _externalCursorReceipt = receipt;

        private ExternalReplayCursorReceipt TakeExternalCursorReceipt()
        {
            var receipt = _externalCursorReceipt;
            _externalCursorReceipt = null;
            return receipt;
        }

        /// <summary>
        /// Apply the latest replay messages at or before <paramref name="timeNs"/>
        /// to local scene listeners without publishing MessageData to Foxglove.
        /// Used by paused seek/scrub so Unity can follow the timeline without
        /// relying on the separate Foxglove panel snapshot stream.
        /// </summary>
        public void ApplySnapshotToScene(ulong timeNs)
            => ApplySnapshotToScene(timeNs, deferCallbacks: false);

        /// <summary>
        /// Apply replay snapshot messages with optional deferred scene callback draining.
        /// </summary>
        public void ApplySnapshotToScene(ulong timeNs, bool deferCallbacks)
        {
            var receipt = TakeExternalCursorReceipt();
            ReplayCursorDispatchIssue? issue = null;
            try
            {
                lock (_replayEngineLock)
                {
                    if (!IsEnabled || _replayEngine == null || (receipt != null && !_replayEngine.IsLoaded))
                    {
                        issue = ReplayCursorDispatchIssue.ReplayUnavailable;
                        return;
                    }

                    if (receipt != null && !_replayEngine.CanSeek)
                    {
                        issue = ReplayCursorDispatchIssue.SeekUnsupported;
                        return;
                    }

                    issue = ReplayCursorDispatchIssue.QueryFailed;
                    var messages = _replayEngine.Snapshot(timeNs, _replaySnapshotBuffer);
                    issue = null;
                    if (messages == null && receipt == null)
                        return;

                    if (!QueueReplaySceneBatch(messages, timeNs, "Snapshot", receipt, ReplayCursorDispatchPath.Snapshot))
                        issue = ReplayCursorDispatchIssue.QueueFull;
                }
            }
            finally
            {
                if (issue.HasValue)
                    receipt?.ReportIssue(issue.Value);
            }

            if (!deferCallbacks)
                DrainReplayCallbacks();
        }

        private bool QueueReplaySceneBatch(
            IReadOnlyList<McapMessage> messages,
            ulong batchLogTimeNs,
            string source,
            ExternalReplayCursorReceipt receipt,
            ReplayCursorDispatchPath path)
        {
            if (messages == null || messages.Count == 0)
                return QueueReplaySceneBatch(Array.Empty<ReplayMessageContext>(), batchLogTimeNs, source, receipt, path);

            var contexts = new List<ReplayMessageContext>(messages.Count);
            foreach (var message in messages)
            {
                if (TryGetReplayTopic(message.ChannelId, out _))
                    contexts.Add(CreateReplayMessageContext(message));
            }

            return QueueReplaySceneBatch(contexts, batchLogTimeNs, source, receipt, path);
        }

        private void QueueReplaySceneBatch(
            IReadOnlyList<ReplayMessageContext> contexts,
            ulong batchLogTimeNs,
            string source)
            => QueueReplaySceneBatch(contexts, batchLogTimeNs, source, null, default);

        private bool QueueReplaySceneBatch(
            IReadOnlyList<ReplayMessageContext> contexts,
            ulong batchLogTimeNs,
            string source,
            ExternalReplayCursorReceipt receipt,
            ReplayCursorDispatchPath path)
        {
            if (contexts == null || contexts.Count == 0)
                return receipt == null || TryQueueReplayCallback(ReplayCallbackDispatch.ForEmptySceneDispatch(receipt, path));

            var batch = new ReplayBatchContext(
                batchLogTimeNs,
                _replayEngine?.StartTimeNs ?? 0UL,
                contexts.Count,
                source,
                replaySessionId: _replaySessionId);
            if (TryQueueReplayCallback(ReplayCallbackDispatch.ForMessageBatch(contexts, batch, receipt, path)))
                return true;

            _logger?.LogWarning(
                "Skipped replay scene message batch because callback admission was incomplete. expected="
                + contexts.Count
                + " source="
                + source);
            return false;
        }

        private bool TryGetReplayTopic(ushort channelId, out string topic)
        {
            if (_channelContextMap != null && _channelContextMap.TryGetValue(channelId, out var replayContext))
            {
                topic = replayContext.Topic;
                return topic != null;
            }

            if (_channelTopicMap != null && _channelTopicMap.TryGetValue(channelId, out topic))
                return topic != null;

            topic = null;
            return false;
        }

        private void InvokeReplayMessage(string topic, byte[] data, long generation)
        {
            var handlers = _replayMessageHandlers;
            foreach (var handler in handlers)
            {
                if (!IsReplayCallbackCurrent(generation))
                    break;
                try { handler(topic, data); }
                catch (Exception ex) { _logger?.LogWarning($"Replay message listener failed: {ex.Message}"); }
            }
        }

        private void InvokeReplayMessageContext(ReplayMessageContext context, long generation)
        {
            var handlers = _replayMessageContextHandlers;
            foreach (var handler in handlers)
            {
                if (!IsReplayCallbackCurrent(generation))
                    break;
                try { handler(context); }
                catch (Exception ex) { _logger?.LogWarning($"Replay message context listener failed: {ex.Message}"); }
            }
        }

        private void InvokeReplayBatchCompleted(ReplayBatchContext context, long generation)
        {
            var handlers = _replayBatchCompletedHandlers;
            foreach (var handler in handlers)
            {
                if (!IsReplayCallbackCurrent(generation))
                    break;
                try { handler(context); }
                catch (Exception ex) { _logger?.LogWarning($"Replay batch listener failed: {ex.Message}"); }
            }
        }

        private ReplayMessageContext CreateReplayMessageContext(McapMessage message)
        {
            var channelContext = default(ReplayChannelContext);
            var hasChannelContext = _channelContextMap != null
                && _channelContextMap.TryGetValue(message.ChannelId, out channelContext);
            var logTimeNs = message.LogTime;
            var replayStartTimeNs = _replayEngine?.StartTimeNs ?? 0UL;

            return new ReplayMessageContext(
                channelId: message.ChannelId,
                topic: hasChannelContext ? channelContext.Topic : string.Empty,
                messageEncoding: hasChannelContext ? channelContext.MessageEncoding : string.Empty,
                schemaName: hasChannelContext ? channelContext.SchemaName : string.Empty,
                schemaEncoding: hasChannelContext ? channelContext.SchemaEncoding : string.Empty,
                logTimeNs: logTimeNs,
                replayStartTimeNs: replayStartTimeNs,
                payload: message.Data,
                replaySessionId: _replaySessionId);
        }
    }
}
