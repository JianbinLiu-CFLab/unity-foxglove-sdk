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
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Manages the MCAP replay lifecycle. Loads an .mcap file, registers
    /// channels on the session (with replay ID prefix), and ticks the
    /// replay engine each frame. Tracks schema/channel topic maps for
    /// metadata forwarding and coordinate-mode warn-on-mismatch.
    /// </summary>
    public partial class ReplayController : IDisposable
    {
        private const int MaxPendingReplayCallbacks = 8192;
        private const long MaxPendingReplayCallbackPayloadBytes = 64L * 1024L * 1024L;
        private const long ReplayCallbackOverflowWarningIntervalTicks = 5L * 1000L * 1000L * 10L;

        /// <summary>Active replay engine, or null when not replaying.</summary>
        private McapReplayEngine _replayEngine;
        /// <summary>Whether replay has been enabled and successfully loaded.</summary>
        private bool _replayEnabled;
        /// <summary>Schema lookup by ID, built from the MCAP summary.</summary>
        private Dictionary<ushort, McapSchema> _summarySchemas;
        /// <summary>Channel topic lookup by channel ID for forwarding messages.</summary>
        private Dictionary<ushort, string> _channelTopicMap;
        /// <summary>Combined channel/schema/topic lookup for per-message replay hot paths.</summary>
        private Dictionary<ushort, ReplayChannelContext> _channelContextMap;
        /// <summary>Behavior lookup by channel ID for replay pose ownership arbitration.</summary>
        private Dictionary<ushort, ReplayChannelBehavior> _channelBehaviorMap;
        /// <summary>Reusable replay tick output buffer to avoid per-frame list allocations.</summary>
        private readonly List<McapMessage> _replayTickBuffer = new();
        private bool _lastEnableHadSchemaMismatch;
        private bool _lastEnableBlockedBySchemaMismatch;
        private string _lastEnableFailureMessage = string.Empty;
        /// <summary>
        /// Guards the MCAP replay cursor. Playback control requests arrive on
        /// the WebSocket receive thread, while replay ticks run on Unity's
        /// main thread, so cursor mutation must be serialized.
        /// </summary>
        private readonly object _replayEngineLock = new();
        private readonly IFoxgloveLogger _logger;
        private readonly BoundedEventQueue<ReplayCallbackDispatch> _pendingReplayCallbacks =
            new(
                MaxPendingReplayCallbacks,
                MaxPendingReplayCallbackPayloadBytes,
                MeasureReplayCallbackPayloadBytes,
                MeasureReplayCallbackMessageCount);
        private readonly List<ReplayCallbackDispatch> _drainBuffer = new();
        private readonly object _replayCallbackDrainGate = new();
        private long _lastReplayCallbackOverflowWarningTicks;
        private ulong _replaySessionId;
        private bool _isDrainingReplayCallbacks;
        // Monotonic fence that invalidates callbacks transferred to a drain when replay stops.
        private long _replayCallbackGeneration;

        internal ulong ReplaySessionId => Volatile.Read(ref _replaySessionId);

        /// <summary>Whether replay is enabled and the engine is loaded.</summary>
        public bool IsEnabled => Volatile.Read(ref _replayEnabled);
        /// <summary>Whether the most recent replay enable attempt observed a confirmed FoxRun schema mismatch.</summary>
        public bool LastEnableHadSchemaMismatch => Volatile.Read(ref _lastEnableHadSchemaMismatch);
        /// <summary>Whether the most recent replay enable attempt was blocked by a confirmed FoxRun schema mismatch.</summary>
        public bool LastEnableBlockedBySchemaMismatch => Volatile.Read(ref _lastEnableBlockedBySchemaMismatch);
        /// <summary>Message from the most recent failed replay enable attempt, or an empty string.</summary>
        public string LastEnableFailureMessage => Volatile.Read(ref _lastEnableFailureMessage);
        /// <summary>
        /// Active replay engine instance; null when not replaying.
        /// <para>The returned engine is a short-lived snapshot. Do not retain it across runtime ticks.</para>
        /// <para>The engine may be disposed immediately after this property returns if replay is disabled.</para>
        /// </summary>
        public McapReplayEngine Engine
        {
            get
            {
                lock (_replayEngineLock)
                    return _replayEngine;
            }
        }

        /// <summary>Test-only hook to fire a replay message without loading an MCAP file.</summary>
        internal void FireForTests(string topic, byte[] data)
            => FireForTests(topic, data, replaySessionId: 0UL);

        /// <summary>Test-only hook to fire a replay message for a specific replay session.</summary>
        internal void FireForTests(string topic, byte[] data, ulong replaySessionId)
        {
            TryQueueReplayCallback(ReplayCallbackDispatch.ForMessage(new ReplayMessageContext(
                0,
                topic,
                string.Empty,
                string.Empty,
                string.Empty,
                0UL,
                0UL,
                data ?? Array.Empty<byte>(),
                replaySessionId: replaySessionId)));
            DrainReplayCallbacks();
        }

        /// <summary>Test-only hook to fire a context-rich replay message without loading an MCAP file.</summary>
        internal void FireContextForTests(ReplayMessageContext context)
        {
            TryQueueReplayCallback(ReplayCallbackDispatch.ForMessage(context));
            DrainReplayCallbacks();
        }

        /// <summary>Test-only hook to fire a replay batch boundary without loading an MCAP file.</summary>
        internal void FireBatchCompletedForTests(ReplayBatchContext context)
        {
            TryQueueReplayCallback(ReplayCallbackDispatch.ForBatch(context));
            DrainReplayCallbacks();
        }

        /// <summary>
        /// Creates a replay controller using the provided logger for warnings and
        /// playback diagnostics. Uses the supplied recording state reader for
        /// mutual-exclusion checks and the clock for playback range control.
        /// </summary>
        public ReplayController(
            IFoxgloveLogger logger,
            IRecordingStateReader recordingState,
            IRangePlaybackClock clock)
            : this(logger, recordingState, clock, null) { }

        /// <summary>
        /// Creates a replay controller with an optional SDK schema registry.
        /// </summary>
        public ReplayController(
            IFoxgloveLogger logger,
            IRecordingStateReader recordingState,
            IRangePlaybackClock clock,
            ISchemaRegistry schemaRegistry)
        {
            _logger = logger;
            _recordingState = recordingState;
            _clock = clock;
            _schemaRegistry = schemaRegistry;
        }

        /// <summary>
        /// Creates a replay controller using the provided logger for warnings and
        /// playback diagnostics.
        /// </summary>
        [Obsolete("Use ReplayController(IFoxgloveLogger, IRecordingStateReader, IRangePlaybackClock) instead.")]
        public ReplayController(IFoxgloveLogger logger) : this(logger, null, null, null) { }

        private readonly IRecordingStateReader _recordingState;
        private readonly IRangePlaybackClock _clock;
        private readonly ISchemaRegistry _schemaRegistry;

        /// <summary>Register replay channels on the session with replay ID prefix.</summary>
        public void RegisterChannels(FoxgloveSession session)
        {
            lock (_replayEngineLock)
            {
                if (!Volatile.Read(ref _replayEnabled) || _replayEngine == null || !_replayEngine.IsLoaded) return;
                var channels = _replayEngine.Channels;
                if (channels == null) return;
                foreach (var ch in channels)
                {
                    var replayId = (uint)(McapReplayEngine.ReplayChannelIdBase | ch.Id);
                    var schema = _summarySchemas != null && _summarySchemas.TryGetValue(ch.SchemaId, out var s) ? s : null;
                    session.RegisterChannel(new AdvertiseChannel
                    {
                        Id = replayId,
                        Topic = ch.Topic,
                        Encoding = ch.MessageEncoding,
                        SchemaName = schema?.Name ?? "",
                        SchemaEncoding = schema?.Encoding ?? "",
                        Schema = EncodeSchemaForAdvertise(schema)
                    });
                }
            }
        }

        private static string EncodeSchemaForAdvertise(McapSchema schema)
        {
            if (schema?.Data == null || schema.Data.Length == 0) return "";
            if (string.Equals(schema.Encoding, "protobuf", StringComparison.OrdinalIgnoreCase))
                return Convert.ToBase64String(schema.Data);
            return System.Text.Encoding.UTF8.GetString(schema.Data);
        }

        /// <summary>
        /// Tick the replay engine, publishing messages whose log time is on or before <c>nowNs</c>.
        /// <para>Broadcasts replay time before message frames so seek-induced time jumps are observed before data.</para>
        /// </summary>
        public void Tick(FoxgloveSession session, ulong nowNs)
            => Tick(session, nowNs, deferCallbacks: false);

        /// <summary>
        /// Tick the replay engine with optional deferred scene callback draining.
        /// Runtime ticks defer callbacks until after playback control locks are released.
        /// </summary>
        public void Tick(FoxgloveSession session, ulong nowNs, bool deferCallbacks)
        {
            IReadOnlyList<McapMessage> messages;
            lock (_replayEngineLock)
            {
                if (!Volatile.Read(ref _replayEnabled) || _replayEngine == null) return;
                var tickMessages = _replayEngine.Tick(nowNs, _replayTickBuffer);
                messages = tickMessages == null || tickMessages.Count == 0
                    ? Array.Empty<McapMessage>()
                    : new List<McapMessage>(tickMessages);
            }

            // Engine state is captured under its lock; transport/session fanout
            // must happen after release to preserve the global lock order.
            if (messages != null && messages.Count > 0)
                PublishMessages(session, messages, nowNs, "Tick", forwardToScene: true);

            if (!deferCallbacks)
                DrainReplayCallbacks();
        }

        private void PublishMessages(FoxgloveSession session, IReadOnlyList<McapMessage> messages, ulong? broadcastTimeNs, string source, bool forwardToScene)
        {
            if (session == null) return;
            if (broadcastTimeNs.HasValue && broadcastTimeNs.Value > 0)
            {
                var frame = BinaryEncoding.EncodeTime(broadcastTimeNs.Value);
                if (FoxgloveReplayTrace.TryTime(source, broadcastTimeNs.Value, "data", out var trace))
                    _logger.LogWarning(trace);
                session.BroadcastReplayBinary(frame);
            }

            ulong latestLogTime = 0;
            var sceneContexts = forwardToScene ? new List<ReplayMessageContext>() : null;
            if (messages != null)
            {
                foreach (var msg in messages)
                {
                    var replayId = (uint)(McapReplayEngine.ReplayChannelIdBase | msg.ChannelId);
                    TryGetReplayTopic(msg.ChannelId, out var topic);
                    session.PublishReplay(replayId, msg.Data, msg.LogTime, source, topic);
                    if (msg.LogTime > latestLogTime) latestLogTime = msg.LogTime;

                    if (forwardToScene && topic != null)
                        sceneContexts.Add(CreateReplayMessageContext(msg));
                }

                if (forwardToScene)
                    QueueReplaySceneBatch(sceneContexts, latestLogTime, source);
            }

            if (!broadcastTimeNs.HasValue && latestLogTime > 0)
            {
                if (FoxgloveReplayTrace.TryTime(source, latestLogTime, "data", out var trace))
                    _logger.LogWarning(trace);
                session.BroadcastReplayBinary(BinaryEncoding.EncodeTime(latestLogTime));
            }
        }

        /// <summary>
        /// Drain replay callbacks outside replay/playback locks so scene listeners
        /// cannot stall cursor mutation or abort the owning replay tick.
        /// </summary>
        public void DrainReplayCallbacks()
        {
            lock (_replayCallbackDrainGate)
            {
                if (_isDrainingReplayCallbacks)
                    return;

                _isDrainingReplayCallbacks = true;
            }

            try
            {
                while (true)
                {
                    _drainBuffer.Clear();
                    lock (_replayEngineLock)
                    {
                        if (_pendingReplayCallbacks.Count == 0)
                            break;

                        while (_pendingReplayCallbacks.TryDequeue(out var callback))
                            _drainBuffer.Add(callback);
                    }

                    for (var i = 0; i < _drainBuffer.Count; i++)
                    {
                        var callback = _drainBuffer[i];
                        if (!IsReplayCallbackCurrent(callback.Generation))
                            continue;

                        if (callback.IsBatch)
                        {
                            InvokeReplayBatchCompleted(callback.BatchContext.Value, callback.Generation);
                            continue;
                        }

                        if (callback.MessageBatch != null)
                        {
                            if (callback.Receipt != null && !callback.Receipt.CanDispatch())
                                continue;

                            var delivered = true;
                            for (var messageIndex = 0; messageIndex < callback.MessageBatch.Count; messageIndex++)
                            {
                                if (!IsReplayCallbackCurrent(callback.Generation))
                                {
                                    delivered = false;
                                    break;
                                }

                                var messageContext = callback.MessageBatch[messageIndex];
                                InvokeReplayMessageContext(messageContext, callback.Generation);
                                if (IsReplayCallbackCurrent(callback.Generation))
                                    InvokeReplayMessage(messageContext.Topic, messageContext.Payload, callback.Generation);
                                else
                                {
                                    delivered = false;
                                    break;
                                }
                            }

                            if (delivered && IsReplayCallbackCurrent(callback.Generation))
                            {
                                if (callback.BatchContext.HasValue)
                                    InvokeReplayBatchCompleted(callback.BatchContext.Value, callback.Generation);

                                callback.Receipt?.ReportDispatch(this, callback.Generation, callback.Path, callback.MessageBatch.Count);
                            }
                            continue;
                        }

                        var context = callback.MessageContext.Value;
                        InvokeReplayMessageContext(context, callback.Generation);
                        if (IsReplayCallbackCurrent(callback.Generation))
                            InvokeReplayMessage(context.Topic, context.Payload, callback.Generation);
                    }
                }
            }
            finally
            {
                lock (_replayCallbackDrainGate)
                {
                    _drainBuffer.Clear();
                    _isDrainingReplayCallbacks = false;
                }
            }
        }

        private bool TryQueueReplayCallback(ReplayCallbackDispatch dispatch)
        {
            var stamped = dispatch.WithGeneration(Interlocked.Read(ref _replayCallbackGeneration));
            if (_pendingReplayCallbacks.TryEnqueue(stamped, out var overflow))
                return true;

            WarnReplayCallbackQueueOverflow(overflow);
            return false;
        }

        private void WarnReplayCallbackQueueOverflow(BoundedEventQueueOverflow overflow)
        {
            var nowTicks = DateTime.UtcNow.Ticks;
            var previousTicks = System.Threading.Interlocked.Read(ref _lastReplayCallbackOverflowWarningTicks);
            var elapsedTicks = nowTicks >= previousTicks ? nowTicks - previousTicks : ReplayCallbackOverflowWarningIntervalTicks;
            if (elapsedTicks < ReplayCallbackOverflowWarningIntervalTicks)
                return;

            if (System.Threading.Interlocked.CompareExchange(
                    ref _lastReplayCallbackOverflowWarningTicks,
                    nowTicks,
                    previousTicks) != previousTicks)
                return;

            _logger?.LogWarning(
                "Dropped replay scene callback because the deferred replay callback queue is full. queuedCallbacks="
                + overflow.QueuedFrames
                + " queuedPayloadBytes="
                + overflow.QueuedBytes
                + " rejectedPayloadBytes="
                + overflow.RejectedBytes
                + " droppedCallbacks="
                + overflow.DroppedFrames
                + " droppedBatches="
                + overflow.DroppedCount
                + " droppedPayloadBytes="
                + overflow.DroppedBytes
                + " limits="
                + MaxPendingReplayCallbacks
                + "/"
                + MaxPendingReplayCallbackPayloadBytes
                + " bytes.");
        }

        private static int MeasureReplayCallbackPayloadBytes(ReplayCallbackDispatch dispatch)
        {
            if (dispatch.IsBatch)
                return 0;

            if (dispatch.MessageBatch != null)
            {
                long total = 0;
                foreach (var context in dispatch.MessageBatch)
                    total += context.Payload?.Length ?? 0;
                return total > int.MaxValue ? int.MaxValue : (int)total;
            }

            if (!dispatch.MessageContext.HasValue)
                return 0;

            return dispatch.MessageContext.Value.Payload?.Length ?? 0;
        }

        private static int MeasureReplayCallbackMessageCount(ReplayCallbackDispatch dispatch)
        {
            if (dispatch.MessageBatch != null)
                return Math.Max(1, dispatch.MessageBatch.Count);

            return dispatch.MessageContext.HasValue || dispatch.IsBatch ? 1 : 0;
        }

        internal bool IsReplayCallbackCurrent(long generation)
            => Interlocked.Read(ref _replayCallbackGeneration) == generation;

        private static ulong NextReplaySessionId(ulong previous)
        {
            unchecked
            {
                var next = previous + 1UL;
                return next == 0UL ? 1UL : next;
            }
        }

        /// <summary>Seek the replay engine to the given nanosecond timestamp.</summary>
        public void Seek(ulong timeNs)
        {
            lock (_replayEngineLock)
                _replayEngine?.Seek(timeNs);
        }
        /// <summary>Start or resume playback of the replay.</summary>
        public void Play()
        {
            lock (_replayEngineLock)
                _replayEngine?.Play();
        }
        /// <summary>Pause replay playback without disposing.</summary>
        public void Pause()
        {
            lock (_replayEngineLock)
                _replayEngine?.Pause();
        }
        /// <summary>Get the list of channels from the loaded MCAP file.</summary>
        public IReadOnlyList<McapChannel> GetChannels()
        {
            lock (_replayEngineLock)
                return _replayEngine?.Channels;
        }

        /// <summary>Return the behavior class loaded for a replay channel id.</summary>
        public ReplayChannelBehavior GetChannelBehavior(ushort channelId)
        {
            lock (_replayEngineLock)
                return _channelBehaviorMap != null && _channelBehaviorMap.TryGetValue(channelId, out var behavior)
                    ? behavior
                    : ReplayChannelBehavior.NotLoaded;
        }

    }
}
