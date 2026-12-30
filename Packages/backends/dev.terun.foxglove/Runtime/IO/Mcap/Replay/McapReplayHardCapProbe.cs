// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Bounded multi-tick lookahead probe that preserves unread earlier records when replay hits the per-tick hard cap.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Scans unread chunk record headers across ticks (bounded per tick in header scans,
    /// message count, and cumulative probe-collected payload bytes) when replay stops at
    /// <see cref="McapReplayTickThrottler.HardMessageCap"/> so unordered earlier records
    /// behind a same-timestamp burst are never skipped. Note: the payload byte budget
    /// bounds buffers retained by this lookahead probe rather than acting as a global
    /// memory ceiling across the entire <see cref="McapReplayEngine"/>.
    /// </summary>
    internal sealed class McapReplayHardCapProbe
    {
        private bool _active;
        private ulong _emitAfter;
        private ulong _cutoffTime;
        private ulong _verifiedBelowTime;
        private int _probeChunkIdx;
        private int _probeOffset;
        private byte[] _probeChunkBuffer;
        private int _probeChunkLength;
        private int _probeChunkBufferIndex = -1;
        private ulong _collectedMaxTime;
        private long _collectedPayloadBytes;
        private readonly List<McapMessage> _collected = new List<McapMessage>();
        private readonly List<ulong> _collectedKeys = new List<ulong>();
        private readonly HashSet<ulong> _preEmittedKeys = new HashSet<ulong>();

        internal bool IsActive => _active;
        internal int PreEmittedKeyCount => _preEmittedKeys.Count;
        internal long CollectedPayloadBytes => _collectedPayloadBytes;

        internal void Reset()
        {
            _active = false;
            _emitAfter = 0;
            _cutoffTime = 0;
            _verifiedBelowTime = 0;
            _probeChunkIdx = -1;
            _probeOffset = 0;
            _probeChunkBuffer = null;
            _probeChunkLength = 0;
            _probeChunkBufferIndex = -1;
            _collectedMaxTime = 0;
            _collectedPayloadBytes = 0;
            _collected.Clear();
            _collectedKeys.Clear();
            _preEmittedKeys.Clear();
        }

        internal bool ConsumePreEmitted(int chunkIdx, int recordOffset)
            => _preEmittedKeys.Count > 0 && _preEmittedKeys.Remove(MakeKey(chunkIdx, recordOffset));

        internal void PruneBeforeChunk(int currentChunkIdx)
        {
            if (_preEmittedKeys.Count == 0 || currentChunkIdx <= 0)
                return;
            _preEmittedKeys.RemoveWhere(key => (int)(key >> 32) < currentChunkIdx);
        }

        internal bool NeedsProbe(
            ulong emitAfter,
            ulong emitLimitTime,
            int currentChunkIdx,
            int readOffset,
            int currentChunkLen,
            IReadOnlyList<McapChunkIndex> chunks)
        {
            var floor = emitAfter > _verifiedBelowTime ? emitAfter : _verifiedBelowTime;
            if (emitLimitTime <= floor || chunks == null)
                return false;
            if (currentChunkIdx >= 0 && readOffset < currentChunkLen)
                return true;
            var nextChunkIdx = currentChunkIdx + 1;
            return nextChunkIdx >= 0
                && nextChunkIdx < chunks.Count
                && chunks[nextChunkIdx].MessageStartTime < emitLimitTime;
        }

        internal bool TryStartAndStep(
            ulong emitAfter,
            ulong emitLimitTime,
            int hardCap,
            long maxPayloadBytes,
            McapReader reader,
            IReadOnlyList<McapChunkIndex> chunks,
            int currentChunkIdx,
            int readOffset,
            byte[] currentUncompressed,
            int currentChunkLen,
            Func<string, bool, bool> shouldUseChunkRecords,
            List<McapMessage> result,
            Action<McapMessage> addPending,
            Action<McapMessage> onCompletedEarlierMessage,
            ref int scannedRecordCount)
        {
            if (!NeedsProbe(emitAfter, emitLimitTime, currentChunkIdx, readOffset, currentChunkLen, chunks))
                return true;
            Start(emitAfter, emitLimitTime, currentChunkIdx, readOffset, currentChunkLen);
            var completed = Step(
                hardCap,
                hardCap,
                maxPayloadBytes,
                reader,
                chunks,
                currentChunkIdx,
                currentUncompressed,
                currentChunkLen,
                shouldUseChunkRecords,
                onCompletedEarlierMessage,
                ref scannedRecordCount);
            if (completed && _cutoffTime < emitLimitTime)
            {
                var write = 0;
                for (var i = 0; i < result.Count; i++)
                {
                    if (result[i].LogTime <= _cutoffTime)
                        result[write++] = result[i];
                    else
                        addPending(result[i]);
                }
                if (write < result.Count)
                    result.RemoveRange(write, result.Count - write);
            }
            return completed;
        }

        internal void Start(
            ulong emitAfter,
            ulong emitLimitTime,
            int currentChunkIdx,
            int readOffset,
            int currentChunkLen)
        {
            _active = true;
            _emitAfter = emitAfter;
            _cutoffTime = emitLimitTime;
            _collectedMaxTime = 0;
            _collectedPayloadBytes = 0;
            _collected.Clear();
            _collectedKeys.Clear();
            _probeChunkBuffer = null;
            _probeChunkLength = 0;
            _probeChunkBufferIndex = -1;
            if (currentChunkIdx >= 0 && readOffset < currentChunkLen)
            {
                _probeChunkIdx = currentChunkIdx;
                _probeOffset = readOffset;
            }
            else
            {
                _probeChunkIdx = currentChunkIdx + 1;
                _probeOffset = 0;
            }
        }

        internal bool Step(
            int maxHeadersPerStep,
            int maxCollected,
            long maxPayloadBytes,
            McapReader reader,
            IReadOnlyList<McapChunkIndex> chunks,
            int currentChunkIdx,
            byte[] currentUncompressed,
            int currentChunkLen,
            Func<string, bool, bool> shouldUseChunkRecords,
            Action<McapMessage> onEarlierMessage,
            ref int scannedRecordCount)
        {
            if (!_active)
                return true;

            var headersScanned = 0;
            try
            {
                while (headersScanned < maxHeadersPerStep)
                {
                    if (chunks == null || _probeChunkIdx >= chunks.Count)
                    {
                        Complete(onEarlierMessage);
                        return true;
                    }

                    byte[] chunkData;
                    int chunkLen;
                    var ci = chunks[_probeChunkIdx];
                    if (_probeChunkIdx == currentChunkIdx)
                    {
                        chunkData = currentUncompressed;
                        chunkLen = currentChunkLen;
                    }
                    else
                    {
                        if (ci.MessageStartTime >= _cutoffTime)
                        {
                            Complete(onEarlierMessage);
                            return true;
                        }

                        if (_probeChunkBufferIndex != _probeChunkIdx)
                        {
                            var data = reader.ReadChunkRecords(
                                ci.ChunkStartOffset,
                                ci.ChunkLength,
                                out var crcValid,
                                _probeChunkBuffer,
                                out var length);
                            if (!shouldUseChunkRecords($"Chunk {_probeChunkIdx}", crcValid))
                            {
                                _probeChunkIdx++;
                                _probeOffset = 0;
                                _probeChunkBufferIndex = -1;
                                continue;
                            }
                            _probeChunkBuffer = data;
                            _probeChunkLength = length;
                            _probeChunkBufferIndex = _probeChunkIdx;
                        }

                        chunkData = _probeChunkBuffer;
                        chunkLen = _probeChunkLength;
                    }

                    while (_probeOffset + 9 <= chunkLen && headersScanned < maxHeadersPerStep)
                    {
                        var recordStart = _probeOffset;
                        var record = McapReplayChunkRecordReader.ReadNext(chunkData, chunkLen, ref _probeOffset);
                        headersScanned++;
                        if (!record.IsMessage)
                            continue;

                        var logNs = record.LogTime;
                        if (logNs < _emitAfter || logNs >= _cutoffTime)
                            continue;

                        var key = MakeKey(_probeChunkIdx, recordStart);
                        if (_preEmittedKeys.Contains(key))
                            continue;

                        if (!TryReserveOrEvictForIncoming(logNs, record.DataLength, maxCollected, maxPayloadBytes))
                            continue;

                        var payload = new byte[record.DataLength];
                        Buffer.BlockCopy(chunkData, record.DataOffset, payload, 0, record.DataLength);
                        var msg = new McapMessage
                        {
                            ChannelId = record.ChannelId,
                            Sequence = record.Sequence,
                            LogTime = logNs,
                            PublishTime = record.PublishTime,
                            SourceOffset = ci.ChunkStartOffset,
                            SourceRecordOffset = (ulong)record.RecordOffset,
                            Data = payload
                        };

                        AddCollected(msg, key, maxCollected, maxPayloadBytes);
                    }

                    if (_probeOffset + 9 > chunkLen)
                    {
                        _probeChunkIdx++;
                        _probeOffset = 0;
                        _probeChunkBufferIndex = -1;
                    }
                }

                return false;
            }
            finally
            {
                scannedRecordCount += headersScanned;
            }
        }

        private bool TryReserveOrEvictForIncoming(ulong logNs, int dataLength, int maxCollected, long maxPayloadBytes)
        {
            if (maxPayloadBytes > 0 && dataLength > maxPayloadBytes)
            {
                long zero = 0;
                McapPayloadBudget.Reserve(ref zero, dataLength, maxPayloadBytes, "Replay hard-cap probe");
            }

            while (_collected.Count > 0
                   && (_collected.Count >= maxCollected
                       || (maxPayloadBytes > 0 && _collectedPayloadBytes + dataLength > maxPayloadBytes)))
            {
                if (logNs >= _collectedMaxTime)
                {
                    if (_collectedMaxTime < _cutoffTime)
                        _cutoffTime = _collectedMaxTime;
                    return false;
                }

                if (!EvictOneAtCollectedMaxTime())
                    return false;
            }

            return true;
        }

        private void AddCollected(McapMessage msg, ulong key, int maxCollected, long maxPayloadBytes)
        {
            _collected.Add(msg);
            _collectedKeys.Add(key);
            _preEmittedKeys.Add(key);
            _collectedPayloadBytes += msg.Data.Length;
            if (msg.LogTime > _collectedMaxTime)
                _collectedMaxTime = msg.LogTime;
            if ((_collected.Count >= maxCollected || (maxPayloadBytes > 0 && _collectedPayloadBytes >= maxPayloadBytes))
                && _collectedMaxTime < _cutoffTime)
            {
                _cutoffTime = _collectedMaxTime;
            }
        }

        private bool EvictOneAtCollectedMaxTime()
        {
            var replaceIndex = -1;
            for (var i = 0; i < _collected.Count; i++)
            {
                if (_collected[i].LogTime == _collectedMaxTime)
                {
                    replaceIndex = i;
                    break;
                }
            }
            if (replaceIndex < 0)
                return false;

            _collectedPayloadBytes -= _collected[replaceIndex].Data.Length;
            _preEmittedKeys.Remove(_collectedKeys[replaceIndex]);
            var last = _collected.Count - 1;
            _collected[replaceIndex] = _collected[last];
            _collectedKeys[replaceIndex] = _collectedKeys[last];
            _collected.RemoveAt(last);
            _collectedKeys.RemoveAt(last);

            ulong newMax = 0;
            for (var i = 0; i < _collected.Count; i++)
            {
                if (_collected[i].LogTime > newMax)
                    newMax = _collected[i].LogTime;
            }
            _collectedMaxTime = newMax;
            if (_collected.Count > 0 && _collectedMaxTime < _cutoffTime)
                _cutoffTime = _collectedMaxTime;
            return true;
        }

        private void Complete(Action<McapMessage> onEarlierMessage)
        {
            for (var i = 0; i < _collected.Count; i++)
                onEarlierMessage(_collected[i]);

            _collected.Clear();
            _collectedKeys.Clear();
            _collectedPayloadBytes = 0;
            _probeChunkBuffer = null;
            _probeChunkLength = 0;
            _probeChunkBufferIndex = -1;
            _active = false;
            if (_cutoffTime > _verifiedBelowTime)
                _verifiedBelowTime = _cutoffTime;
        }

        private static ulong MakeKey(int chunkIdx, int recordOffset)
            => ((ulong)(uint)chunkIdx << 32) | (uint)recordOffset;
    }
}
