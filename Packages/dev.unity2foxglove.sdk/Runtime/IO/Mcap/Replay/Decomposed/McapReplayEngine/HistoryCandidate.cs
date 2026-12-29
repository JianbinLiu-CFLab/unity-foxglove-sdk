// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: MCAP replay engine - loads an .mcap file, seeks by timestamp,
// plays/pauses, and emits messages to FoxgloveSession in log-time order.
// Supports LZ4/Zstd compressed chunks via McapReader.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Core;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// MCAP replay engine. Loads an .mcap file via McapReader, extracts
    /// channels and messages, and replays them in log-time order into
    /// a live FoxgloveSession. Supports play, pause, and seek.
    /// Instances are not thread-safe; call Load, Tick, Seek, Play, Pause,
    /// Snapshot, and History from one owner thread, normally Unity's main
    /// thread.
    /// </summary>
    public partial class McapReplayEngine : IDisposable
    {
        /// <summary>
        /// Starts or resumes replay. If already ended, seeks back to start first.
        /// </summary>
        public void Play()
        {
            ThrowIfDisposed();
            if (!IsLoaded) return;
            if (!CanSeek)
            {
                _logger.LogWarning(
                    "MCAP replay requires Statistics and ChunkIndex records; playback remains paused.");
                CurrentStatus = Status.Paused;
                return;
            }
            if (CurrentStatus == Status.Ended)
            {
                Seek(StartTimeNs);
            }
            CurrentStatus = Status.Playing;
        }

        /// <summary>
        /// Pauses replay, stopping message emission until Play is called.
        /// </summary>
        public void Pause()
        {
            ThrowIfDisposed();
            if (!IsLoaded) return;
            CurrentStatus = Status.Paused;
        }

        /// <summary>
        /// Seeks to the given timestamp, clearing pending messages and repositioning the chunk cursor.
        /// </summary>
        public void Seek(ulong timeNs)
        {
            ThrowIfDisposed();
            if (!IsLoaded || !CanSeek) return;

            var clampedTimeNs = ClampReplayTime(timeNs);
            _pending.Clear();
            ClearDeferredPending();
            _hardCapProbe.Reset();
            _lastEmitTime = clampedTimeNs;
            _currentTimeNs = clampedTimeNs;

            // Find first chunk that contains or is after clampedTimeNs
            _currentChunkIdx = -1;
            var foundChunk = false;
            for (var i = 0; i < _summary.ChunkIndexes.Count; i++)
            {
                if (clampedTimeNs <= _summary.ChunkIndexes[i].MessageEndTime)
                {
                    _currentChunkIdx = i - 1; // LoadNextChunk will advance to i
                    foundChunk = true;
                    break;
                }
            }
            if (!foundChunk)
                _currentChunkIdx = _summary.ChunkIndexes.Count - 1;

            // Force reload on next tick by marking current chunk exhausted
            _readOffset = int.MaxValue;

            if (CurrentStatus == Status.Ended)
                CurrentStatus = Status.Paused;
        }

        /// <summary>
        /// Releases the underlying file stream and resets loaded state.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            ResetLoadedState(disposeStream: true);
            _disposed = true;
        }

        // Internal

        /// <summary>
        /// Clears replay cursors and optionally disposes the currently open MCAP stream.
        /// Used by both Dispose and repeated Load calls to avoid leaked file handles.
        /// </summary>
        private void ResetLoadedState(bool disposeStream)
        {
            if (disposeStream)
            {
                _reader?.Dispose();
                _stream?.Dispose();
            }
            _stream = null;
            // McapReader borrows the stream; disposing it releases reader-owned
            // scratch buffers without closing the stream.
            _reader = null;
            _metadataLookup = null;
            _historyReader = null;
            _summary = null;
            _snapshotChunkIndexesByDescendingEndTime = null;
            _pending.Clear();
            ClearDeferredPending();
            _hardCapProbe.Reset();
            _currentChunkIdx = -1;
            _currentChunkStartOffset = 0;
            (_currentUncompressed, _currentUncompressedTail) = (null, 0);
            _readOffset = 0;
            _lastEmitTime = 0;
            _currentTimeNs = 0;
            LastTickScannedRecordCount = 0;
            StartTimeNs = 0;
            EndTimeNs = 0;
            CanSeek = false;
            IsLoaded = false;
            CurrentStatus = Status.Paused;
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
            _currentUncompressed = _reader.ReadChunkRecords(ci.ChunkStartOffset, ci.ChunkLength, out var crcValid, _currentUncompressed?.Length > 0 && !_deferredOwnerReferences.ContainsKey(_currentUncompressed) ? _currentUncompressed : null, out var length);
            (_currentUncompressed, _currentUncompressedTail) = ShouldUseChunkRecords($"Chunk {_currentChunkIdx}", crcValid) ? (_currentUncompressed, _currentUncompressed.Length - length) : (Array.Empty<byte>(), 0);
            _readOffset = 0;
            return true;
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

        private int PendingCount => _pending.Count + DeferredPendingCount;

        private int DeferredPendingCount => _deferredPending.Count - _deferredPendingHead;

        private ulong PeekPendingLogTime()
        {
            if (DeferredPendingCount <= 0)
                return _pending.Peek().LogTime;
            if (_pending.Count <= 0)
                return _deferredPending[_deferredPendingHead].LogTime;

            var deferred = _deferredPending[_deferredPendingHead];
            return CompareDeferredToMessage(deferred, _pending.Peek()) <= 0
                ? deferred.LogTime
                : _pending.Peek().LogTime;
        }

        /// <summary>
        /// Dequeues the oldest pending message.
        /// </summary>
        private McapMessage PopPending()
        {
            if (DeferredPendingCount <= 0)
                return _pending.Pop();
            if (_pending.Count <= 0)
                return PopDeferred();

            return CompareDeferredToMessage(
                       _deferredPending[_deferredPendingHead],
                       _pending.Peek()) <= 0
                ? PopDeferred()
                : _pending.Pop();
        }

        private void DropPending()
        {
            if (DeferredPendingCount <= 0)
            {
                _pending.Drop();
                return;
            }
            if (_pending.Count <= 0)
            {
                DropDeferred();
                return;
            }

            if (CompareDeferredToMessage(
                    _deferredPending[_deferredPendingHead],
                    _pending.Peek()) <= 0)
                DropDeferred();
            else
                _pending.Drop();
        }

        private void AddPending(McapMessage message)
            => _pending.Add(message);
    }
}
