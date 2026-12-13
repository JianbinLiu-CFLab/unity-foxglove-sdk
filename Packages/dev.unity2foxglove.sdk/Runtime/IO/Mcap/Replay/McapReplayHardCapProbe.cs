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
    /// Scans unread chunk record headers across ticks (bounded per tick and in memory)
    /// when replay stops at <see cref="McapReplayTickThrottler.HardMessageCap"/> so
    /// unordered earlier records behind a same-timestamp burst are never skipped.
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
        private readonly List<McapMessage> _collected = new List<McapMessage>();
        private readonly List<ulong> _collectedKeys = new List<ulong>();
        private readonly HashSet<ulong> _preEmittedKeys = new HashSet<ulong>();

        internal bool IsActive => _active;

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
            _collected.Clear();
            _collectedKeys.Clear();
            _preEmittedKeys.Clear();
        }

        internal bool IsPreEmitted(int chunkIdx, int recordOffset)
            => _preEmittedKeys.Count > 0 && _preEmittedKeys.Contains(MakeKey(chunkIdx, recordOffset));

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
            McapReader reader,
            IReadOnlyList<McapChunkIndex> chunks,
            int currentChunkIdx,
            int readOffset,
            byte[] currentUncompressed,
            int currentChunkLen,
            Func<string, bool, bool> shouldUseChunkRecords,
            Action<McapMessage> onCompletedEarlierMessage)
        {
            if (!NeedsProbe(emitAfter, emitLimitTime, currentChunkIdx, readOffset, currentChunkLen, chunks))
                return true;
            Start(emitAfter, emitLimitTime, currentChunkIdx, readOffset, currentChunkLen);
            return Step(
                hardCap,
                hardCap,
                reader,
                chunks,
                currentChunkIdx,
                currentUncompressed,
                currentChunkLen,
                shouldUseChunkRecords,
                onCompletedEarlierMessage);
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
            McapReader reader,
            IReadOnlyList<McapChunkIndex> chunks,
            int currentChunkIdx,
            byte[] currentUncompressed,
            int currentChunkLen,
            Func<string, bool, bool> shouldUseChunkRecords,
            Action<McapMessage> onEarlierMessage)
        {
            if (!_active)
                return true;

            var headersScanned = 0;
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

                    AddCollected(msg, key, maxCollected);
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

        private void AddCollected(McapMessage msg, ulong key, int maxCollected)
        {
            if (_collected.Count < maxCollected)
            {
                _collected.Add(msg);
                _collectedKeys.Add(key);
                _preEmittedKeys.Add(key);
                if (msg.LogTime > _collectedMaxTime)
                    _collectedMaxTime = msg.LogTime;
                if (_collected.Count >= maxCollected && _collectedMaxTime < _cutoffTime)
                    _cutoffTime = _collectedMaxTime;
                return;
            }

            // Replace one entry at _collectedMaxTime so memory stays strictly <= maxCollected.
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
                return;

            _preEmittedKeys.Remove(_collectedKeys[replaceIndex]);
            _collected[replaceIndex] = msg;
            _collectedKeys[replaceIndex] = key;
            _preEmittedKeys.Add(key);

            ulong newMax = 0;
            for (var i = 0; i < _collected.Count; i++)
            {
                if (_collected[i].LogTime > newMax)
                    newMax = _collected[i].LogTime;
            }
            _collectedMaxTime = newMax;
            if (_collectedMaxTime < _cutoffTime)
                _cutoffTime = _collectedMaxTime;
        }

        private void Complete(Action<McapMessage> onEarlierMessage)
        {
            for (var i = 0; i < _collected.Count; i++)
                onEarlierMessage(_collected[i]);

            _collected.Clear();
            _collectedKeys.Clear();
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
