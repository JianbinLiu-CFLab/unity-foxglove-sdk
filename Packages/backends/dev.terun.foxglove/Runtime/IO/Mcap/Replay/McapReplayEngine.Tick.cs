// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Tick scheduling, chunk progression, scan-budget throttling, and CRC policy for McapReplayEngine.

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.FoxgloveSDK.IO
{
    public partial class McapReplayEngine
    {
        /// <summary>
        /// Emit messages due between last tick time and nowNs.
        /// Returns up to MaxMessagesPerTick. Time is driven externally by PlaybackClock.
        /// </summary>
        /// <remarks>
        /// The returned list is owned and reused by this engine. Consume it
        /// before calling Tick again, or use the caller-owned overload for any
        /// deferred processing path.
        /// </remarks>
        public List<McapMessage> Tick(ulong nowNs)
            => Tick(nowNs, _defaultTickBuffer);

        /// <summary>
        /// Emit messages due between last tick time and nowNs into a caller-owned
        /// result buffer. The buffer is cleared before use to avoid per-frame
        /// list allocation in replay controllers.
        /// </summary>
        public List<McapMessage> Tick(ulong nowNs, List<McapMessage> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            ThrowIfDisposed();
            result.Clear();
            _scanBoundaryCandidates.Clear();
            LastTickScannedRecordCount = 0;

            if (!IsLoaded || CurrentStatus == Status.Paused || CurrentStatus == Status.Ended)
                return result;

            var clampedNow = nowNs > EndTimeNs ? EndTimeNs : nowNs;
            _currentTimeNs = clampedNow;
            var emitAfter = _lastEmitTime;
            var stopScanning = false;

            if (_hardCapProbe.IsActive)
            {
                var probeCap = MaxMessagesPerTick > 0 ? McapReplayTickThrottler.HardMessageCap(MaxMessagesPerTick) : 4096;
                var scanned = LastTickScannedRecordCount;
                var done = _hardCapProbe.Step(probeCap, probeCap, MaxHistoryPayloadBytes, _reader, _summary?.ChunkIndexes, _currentChunkIdx, _currentUncompressed, (_currentUncompressed?.Length ?? 0) - _currentUncompressedTail, (ctx, crc) => ShouldUseChunkRecords(ctx, crc), AddPending, ref scanned);
                LastTickScannedRecordCount = scanned;
                if (!done) { UpdatePostTickStatus(result); return result; }
            }

            // Flush previously buffered messages that are now due.
            // Filter against emitAfter to drop stale overflow messages
            // whose logTime fell below _lastEmitTime after sort-based capping.
            SortPending();
            while (PendingCount > 0)
            {
                var pendingLogTime = PeekPendingLogTime();
                if (pendingLogTime > clampedNow) break;
                if (pendingLogTime < emitAfter) { DropPending(); continue; }
                if (ShouldStopBeforeDueRecord(pendingLogTime, result))
                    break;
                AddTickResult(result, PopPending());
            }

            // Once the returned batch has reached its scan boundary, do not
            // materialize later due pending entries into the result just to move
            // them back into another queue. Same-time groups remain intact.
            if (PendingCount > 0 && HasReachedScanBudget(result))
            {
                var pendingLogTime = PeekPendingLogTime();
                if (pendingLogTime <= clampedNow &&
                    pendingLogTime > ScanBudgetBoundaryTime(result))
                    stopScanning = true;
            }

            // Retry records whose owner/count admission was previously
            // blocked. They are materialized only once due and only while the
            // normal per-tick boundary permits them.
            FlushDeferredRetries(clampedNow, emitAfter, result);

            if (!CanSeek)
                return FinishTickResultAndUpdateStatus(result);

            // Advance through chunks
            var chunkIndexes = _summary.ChunkIndexes;
            while (_currentChunkIdx < chunkIndexes.Count - 1 || _readOffset < (_currentUncompressed?.Length ?? 0) - _currentUncompressedTail)
            {
                // Need next chunk?
                if (_currentChunkIdx < 0 || _readOffset >= (_currentUncompressed?.Length ?? 0) - _currentUncompressedTail)
                {
                    var nextChunkIdx = _currentChunkIdx + 1;
                    if (nextChunkIdx < chunkIndexes.Count
                        && ShouldStopBeforeNextChunk(chunkIndexes[nextChunkIdx], clampedNow, result))
                    {
                        break;
                    }
                    if (!LoadNextChunk()) break;
                }

                // Read messages from current chunk. If a future record cannot
                // be retained under the owner bound, retain only its cursor
                // and keep scanning for due records. The cursor is retried
                // from the source once it becomes due.
                while (_readOffset + 9 <= (_currentUncompressed?.Length ?? 0) - _currentUncompressedTail)
                {
                    var recordStart = _readOffset;
                    var record = McapReplayChunkRecordReader.ReadNext(_currentUncompressed, (_currentUncompressed?.Length ?? 0) - _currentUncompressedTail, ref _readOffset);
                    LastTickScannedRecordCount++;
                    if (!record.IsMessage || _hardCapProbe.ConsumePreEmitted(_currentChunkIdx, recordStart))
                        continue;

                    var logNs = record.LogTime;
                    if (logNs < emitAfter) continue;

                    if (logNs > clampedNow)
                    {
                        // Keep metadata plus a view into the current chunk. The
                        // payload is copied only when the message is emitted.
                        if (!_deferredQueue.TryAddPending(
                                record,
                                _currentChunkStartOffset,
                                _currentUncompressed,
                                MaxDeferredMessages,
                                MaxDeferredOwnerBytes))
                        {
                            if (!_deferredQueue.TryQueueRetry(
                                    _currentChunkIdx,
                                    recordStart,
                                    record.ChannelId,
                                    record.Sequence,
                                    record.LogTime,
                                    record.PublishTime))
                            {
                                _readOffset = recordStart;
                                stopScanning = true;
                                break;
                            }
                        }
                        else
                        {
                            _deferredQueue.RemoveRetry(_currentChunkIdx, recordStart);
                        }
                        continue;
                    }

                    if (ShouldStopBeforeDueRecord(logNs, result))
                    {
                        // The record belongs to a later scan window. Rewind so
                        // the next Tick can consume it without materializing a
                        // large all-due backlog into pending.
                        _readOffset = recordStart;
                        stopScanning = true;
                        break;
                    }

                    var dataLen = record.DataLength;
                    var data = new byte[dataLen];
                    Buffer.BlockCopy(_currentUncompressed, record.DataOffset, data, 0, dataLen);

                    // Collect all eligible messages; FinishTickResult caps
                    // at MaxMessagesPerTick and moves the sorted tail to
                    // pending so overflow never violates _lastEmitTime.
                    AddTickResult(result, new McapMessage
                    {
                        ChannelId = record.ChannelId,
                        Sequence = record.Sequence,
                        LogTime = logNs,
                        PublishTime = record.PublishTime,
                        SourceOffset = _currentChunkStartOffset,
                        SourceRecordOffset = (ulong)record.RecordOffset,
                        Data = data
                    });
                }

                if (stopScanning)
                    break;
            }

            if (CanSeek && result.Count > 0 && HasReachedHardTickCap(result))
            {
                if (result.Count > 1) result.Sort(CompareMessages);
                var hardCap = McapReplayTickThrottler.HardMessageCap(MaxMessagesPerTick);
                var emitLimitTime = result[CountTickResultPrefixPreservingLogTimeGroup(result, MaxMessagesPerTick) - 1].LogTime;
                var scanned = LastTickScannedRecordCount;
                var done = _hardCapProbe.TryStartAndStep(emitAfter, emitLimitTime, hardCap, MaxHistoryPayloadBytes, _reader, _summary?.ChunkIndexes, _currentChunkIdx, _readOffset, _currentUncompressed, (_currentUncompressed?.Length ?? 0) - _currentUncompressedTail, (ctx, crc) => ShouldUseChunkRecords(ctx, crc), result, AddPending, msg => AddTickResult(result, msg), ref scanned);
                LastTickScannedRecordCount = scanned;
                if (!done)
                {
                    for (var i = 0; i < result.Count; i++) AddPending(result[i]);
                    result.Clear(); SortPending(); UpdatePostTickStatus(result); return result;
                }
            }

            SortPending();
            return FinishTickResultAndUpdateStatus(result);
        }

        /// <summary>
        /// Advances to the next chunk, decompresses it, and resets the read cursor.
        /// Returns false if no more chunks remain.
        /// </summary>
        private bool LoadNextChunk()
        {
            _currentChunkIdx++;
            _hardCapProbe.PruneBeforeChunk(_currentChunkIdx);
            if (_currentChunkIdx >= _summary.ChunkIndexes.Count) return false;

            var ci = _summary.ChunkIndexes[_currentChunkIdx];
            _currentChunkStartOffset = ci.ChunkStartOffset;
            _currentUncompressed = _reader.ReadChunkRecords(
                ci.ChunkStartOffset,
                ci.ChunkLength,
                out var crcValid,
                _currentUncompressed?.Length > 0 && !_deferredQueue.IsOwnerReferenced(_currentUncompressed)
                    ? _currentUncompressed
                    : null,
                out var length);
            (_currentUncompressed, _currentUncompressedTail) = ShouldUseChunkRecords($"Chunk {_currentChunkIdx}", crcValid)
                ? (_currentUncompressed, _currentUncompressed.Length - length)
                : (Array.Empty<byte>(), 0);
            _readOffset = 0;
            return true;
        }

        internal void FlushDeferredRetries(
            ulong clampedNow,
            ulong emitAfter,
            List<McapMessage> result)
        {
            var count = _deferredQueue.PrepareRetryFlush();
            if (count == 0)
                return;

            var writeIndex = 0;
            for (var readIndex = 0; readIndex < count; readIndex++)
            {
                if (!_deferredQueue.TryGetActiveRetry(readIndex, out var retry))
                    continue;

                if (retry.LogTime < emitAfter)
                {
                    _deferredQueue.RemoveRetry(retry.ChunkIndex, retry.RecordOffset);
                    continue;
                }

                if (retry.LogTime > clampedNow || ShouldStopBeforeDueRecord(retry.LogTime, result))
                {
                    _deferredQueue.KeepRetryAt(writeIndex++, retry);
                    continue;
                }

                var message = _deferredQueue.ReadRetry(retry, _reader, _summary, _shouldUseChunkRecords);
                _deferredQueue.RemoveRetry(retry.ChunkIndex, retry.RecordOffset);
                if (message != null)
                    AddTickResult(result, message);
            }

            _deferredQueue.TruncateRetries(writeIndex);
        }

        private void SortPending()
        {
            // The materialized-only fast path remains equivalent to
            // `=> _pending.Sort(CompareMessages)` for the established hot-path
            // contract; deferred views are sorted alongside it below.
            _pending.Sort(CompareMessages);
            _deferredQueue.SortPending();
        }

        private List<McapMessage> FinishTickResult(List<McapMessage> result)
        {
            if (result.Count <= 0)
                return result;

            if (result.Count > 1)
                result.Sort(CompareMessages);

            // Cap at MaxMessagesPerTick without splitting a single log-time
            // group. Replay pose ownership treats one log timestamp as one
            // logical batch, so scene and frame-transform messages sharing the
            // same timestamp must reach listeners before batch-completed fires.
            var takeCount = CountTickResultPrefixPreservingLogTimeGroup(result, MaxMessagesPerTick);
            if (takeCount < result.Count)
            {
                for (var i = takeCount; i < result.Count; i++)
                    AddPending(result[i]);
                result.RemoveRange(takeCount, result.Count - takeCount);
            }

            _lastEmitTime = result[result.Count - 1].LogTime;
            return result;
        }

        private List<McapMessage> FinishTickResultAndUpdateStatus(List<McapMessage> result)
        {
            var finished = FinishTickResult(result);
            UpdatePostTickStatus(finished);
            return finished;
        }

        private void UpdatePostTickStatus(List<McapMessage> result)
        {
            if (PendingCount > 0 || _deferredQueue.RetryCount > 0 || _hardCapProbe.IsActive)
            {
                CurrentStatus = Status.Buffering;
                return;
            }

            if (CanSeek &&
                result.Count == 0 &&
                _summary?.ChunkIndexes != null &&
                _deferredQueue.RetryCount == 0 &&
                _currentChunkIdx >= _summary.ChunkIndexes.Count - 1 &&
                _readOffset >= (_currentUncompressed?.Length ?? 0) - _currentUncompressedTail)
            {
                CurrentStatus = Status.Ended;
                return;
            }

            if (CurrentStatus == Status.Buffering)
                CurrentStatus = Status.Playing;
        }

        private bool ShouldStopBeforeNextChunk(McapChunkIndex nextChunk, ulong clampedNow, List<McapMessage> result)
            => nextChunk.MessageStartTime > clampedNow
               || (HasReachedScanBudget(result) && (HasReachedHardTickCap(result) || nextChunk.MessageStartTime > ScanBudgetBoundaryTime(result)));

        private bool ShouldStopBeforeDueRecord(ulong logTime, List<McapMessage> result)
            => HasReachedScanBudget(result) && (HasReachedHardTickCap(result) || logTime > ScanBudgetBoundaryTime(result));

        private bool HasReachedScanBudget(List<McapMessage> result)
            => MaxMessagesPerTick > 0 && result.Count >= MaxMessagesPerTick;

        private bool HasReachedHardTickCap(List<McapMessage> result)
            => MaxMessagesPerTick > 0 && result.Count >= McapReplayTickThrottler.HardMessageCap(MaxMessagesPerTick);

        private ulong ScanBudgetBoundaryTime(List<McapMessage> result)
        {
            if (MaxMessagesPerTick <= 0 || _scanBoundaryCandidates.Count < MaxMessagesPerTick)
                return ulong.MaxValue;
            return _scanBoundaryCandidates[MaxMessagesPerTick - 1].LogTime;
        }

        private int PendingCount => _pending.Count + _deferredQueue.PendingCount;

        private ulong PeekPendingLogTime()
        {
            if (_deferredQueue.PendingCount <= 0)
                return _pending.Peek().LogTime;
            if (_pending.Count <= 0)
                return _deferredQueue.PeekPendingLogTime();

            return _deferredQueue.CompareHeadToMessage(_pending.Peek()) <= 0
                ? _deferredQueue.PeekPendingLogTime()
                : _pending.Peek().LogTime;
        }

        private McapMessage PopPending()
        {
            if (_deferredQueue.PendingCount <= 0)
                return _pending.Pop();
            if (_pending.Count <= 0)
                return _deferredQueue.PopPending();

            return _deferredQueue.CompareHeadToMessage(_pending.Peek()) <= 0
                ? _deferredQueue.PopPending()
                : _pending.Pop();
        }

        private void DropPending()
        {
            if (_deferredQueue.PendingCount <= 0)
            {
                _pending.Drop();
                return;
            }
            if (_pending.Count <= 0)
            {
                _deferredQueue.DropPending();
                return;
            }

            if (_deferredQueue.CompareHeadToMessage(_pending.Peek()) <= 0)
                _deferredQueue.DropPending();
            else
                _pending.Drop();
        }

        private void AddPending(McapMessage message)
            => _pending.Add(message);

        private void AddTickResult(List<McapMessage> result, McapMessage message)
        {
            result.Add(message);
            if (MaxMessagesPerTick <= 0)
                return;

            var index = _scanBoundaryCandidates.BinarySearch(message, MessageComparer);
            if (index < 0)
                index = ~index;
            _scanBoundaryCandidates.Insert(index, message);
            if (_scanBoundaryCandidates.Count > MaxMessagesPerTick)
                _scanBoundaryCandidates.RemoveAt(_scanBoundaryCandidates.Count - 1);
        }

        internal static int CountTickResultPrefixPreservingLogTimeGroup(IReadOnlyList<McapMessage> result, int maxMessagesPerTick)
            => McapReplayTickThrottler.CountPrefixPreservingLogTimeGroup(result, maxMessagesPerTick);

        private static int CompareMessages(McapMessage a, McapMessage b)
        {
            var cmp = a.LogTime.CompareTo(b.LogTime);
            if (cmp != 0) return cmp;
            cmp = a.ChannelId.CompareTo(b.ChannelId);
            if (cmp != 0) return cmp;
            cmp = a.Sequence.CompareTo(b.Sequence);
            if (cmp != 0) return cmp;
            cmp = a.PublishTime.CompareTo(b.PublishTime);
            if (cmp != 0) return cmp;
            return McapLatestAtQuery.CompareSourcePosition(a, b);
        }

        private bool ShouldUseChunkRecords(string scope, bool crcValid, bool emitWarning = true)
        {
            if (crcValid)
                return true;

            var message = $"[McapReplayEngine] {scope} CRC mismatch; data may be corrupted.";
            if (emitWarning)
                _logger.LogWarning(message);

            if (CrcMismatchPolicy == CorruptChunkPolicy.Throw)
                throw new InvalidDataException(message);

            return CrcMismatchPolicy == CorruptChunkPolicy.UseWithWarning;
        }
    }
}
