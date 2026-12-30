// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Deferred future-record queue, chunk owner reference tracking, and bounded retry cursors for MCAP replay.

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Tracks future MCAP replay messages as zero-copy views into decompressed chunks
    /// with reference-counted chunk-owner byte limits, plus bounded cursor-only retry
    /// records for future entries rejected by the owner/count ceiling.
    /// </summary>
    internal sealed class McapReplayDeferredQueue
    {
        // Retry entries contain only bounded scalar metadata and are not
        // counted as owner-retained payloads. Keep a separate hard ceiling so
        // a file with an unbounded number of rejected future records cannot
        // grow the metadata queue indefinitely.
        internal const int DefaultMaxDeferredRetryRecords = 100000;

        internal sealed class DeferredReplayRetry
        {
            internal int ChunkIndex;
            internal int RecordOffset;
            internal ushort ChannelId;
            internal uint Sequence;
            internal ulong LogTime;
            internal ulong PublishTime;
        }

        private sealed class DeferredReplayMessage
        {
            internal ushort ChannelId;
            internal uint Sequence;
            internal ulong LogTime;
            internal ulong PublishTime;
            internal ulong SourceOffset;
            internal ulong SourceRecordOffset;
            internal byte[] Owner;
            internal int DataOffset;
            internal int DataLength;

            internal McapMessage Materialize()
            {
                var data = new byte[DataLength];
                if (DataLength > 0)
                    Buffer.BlockCopy(Owner, DataOffset, data, 0, DataLength);
                Owner = null;
                return new McapMessage
                {
                    ChannelId = ChannelId,
                    Sequence = Sequence,
                    LogTime = LogTime,
                    PublishTime = PublishTime,
                    SourceOffset = SourceOffset,
                    SourceRecordOffset = SourceRecordOffset,
                    Data = data
                };
            }
        }

        // Future records retain a view into their owning decompressed chunk
        // instead of allocating a second payload-sized array.
        private readonly List<DeferredReplayMessage> _deferredPending = new();
        private int _deferredPendingHead;
        // Records that could not be admitted because the owner/count bound was
        // reached keep only a chunk/record cursor. Their payload is re-read
        // when the record becomes due, so the scan can continue without
        // retaining another decompressed chunk owner.
        private readonly List<DeferredReplayRetry> _deferredRetries = new();
        private readonly Dictionary<ulong, DeferredReplayRetry> _deferredRetryByKey = new();
        private readonly Dictionary<int, byte[]> _deferredRetryOwners = new();
        private readonly Dictionary<int, int> _deferredRetryOwnerReferences = new();
        private bool _deferredRetriesSorted;
        private bool _deferredPendingSorted = true;
        private readonly Dictionary<byte[], int> _deferredOwnerReferences = new();
        private long _deferredOwnerBytes;

        internal int PendingCount => _deferredPending.Count - _deferredPendingHead;
        internal int RetryCount => _deferredRetryByKey.Count;
        internal long OwnerBytes => _deferredOwnerBytes;
        internal int RetryOwnerCount => _deferredRetryOwners.Count;

        internal bool IsOwnerReferenced(byte[] owner)
            => owner != null && _deferredOwnerReferences.ContainsKey(owner);

        internal ulong PeekPendingLogTime()
            => _deferredPending[_deferredPendingHead].LogTime;

        internal int CompareHeadToMessage(McapMessage right)
            => CompareDeferredToMessage(_deferredPending[_deferredPendingHead], right);

        internal void SortPending()
        {
            CompactDeferredPending();
            if (!_deferredPendingSorted && PendingCount > 1)
            {
                _deferredPending.Sort(CompareDeferredMessages);
                _deferredPendingSorted = true;
            }
        }

        internal bool TryAddPending(
            McapReplayChunkRecord record,
            ulong chunkStartOffset,
            byte[] owner,
            int maxDeferredMessages,
            long maxDeferredOwnerBytes)
        {
            if (owner == null)
                return false;
            if (maxDeferredMessages > 0 && PendingCount >= maxDeferredMessages)
                return false;

            if (!_deferredOwnerReferences.TryGetValue(owner, out var ownerReferences))
            {
                var ownerBytes = owner.LongLength;
                if (maxDeferredOwnerBytes > 0 &&
                    (_deferredOwnerBytes > maxDeferredOwnerBytes - ownerBytes))
                    return false;

                _deferredOwnerReferences[owner] = 1;
                _deferredOwnerBytes += ownerBytes;
            }
            else
            {
                _deferredOwnerReferences[owner] = ownerReferences + 1;
            }

            _deferredPending.Add(new DeferredReplayMessage
            {
                ChannelId = record.ChannelId,
                Sequence = record.Sequence,
                LogTime = record.LogTime,
                PublishTime = record.PublishTime,
                SourceOffset = chunkStartOffset,
                SourceRecordOffset = (ulong)record.RecordOffset,
                Owner = owner,
                DataOffset = record.DataOffset,
                DataLength = record.DataLength
            });
            _deferredPendingSorted = false;
            return true;
        }

        internal McapMessage PopPending()
        {
            var deferred = _deferredPending[_deferredPendingHead++];
            var owner = deferred.Owner;
            var message = deferred.Materialize();
            ReleaseDeferredOwner(owner);
            CompactDeferredPendingIfUseful();
            return message;
        }

        internal void DropPending()
        {
            var deferred = _deferredPending[_deferredPendingHead++];
            var owner = deferred.Owner;
            deferred.Owner = null;
            ReleaseDeferredOwner(owner);
            CompactDeferredPendingIfUseful();
        }

        internal bool TryQueueRetry(
            int chunkIndex,
            int recordOffset,
            ushort channelId,
            uint sequence,
            ulong logTime,
            ulong publishTime)
        {
            var key = MakeDeferredRetryKey(chunkIndex, recordOffset);
            if (_deferredRetryByKey.ContainsKey(key))
                return true;

            if (_deferredRetryByKey.Count >= DefaultMaxDeferredRetryRecords)
                return false;

            var retry = new DeferredReplayRetry
            {
                ChunkIndex = chunkIndex,
                RecordOffset = recordOffset,
                ChannelId = channelId,
                Sequence = sequence,
                LogTime = logTime,
                PublishTime = publishTime
            };
            _deferredRetryByKey.Add(key, retry);
            _deferredRetries.Add(retry);
            if (_deferredRetryOwnerReferences.TryGetValue(chunkIndex, out var ownerReferences))
                _deferredRetryOwnerReferences[chunkIndex] = ownerReferences + 1;
            else
                _deferredRetryOwnerReferences[chunkIndex] = 1;
            _deferredRetriesSorted = false;
            return true;
        }

        internal void RemoveRetry(int chunkIndex, int recordOffset)
        {
            if (!_deferredRetryByKey.Remove(MakeDeferredRetryKey(chunkIndex, recordOffset)))
                return;

            if (!_deferredRetryOwnerReferences.TryGetValue(chunkIndex, out var ownerReferences))
                return;
            if (ownerReferences <= 1)
            {
                _deferredRetryOwnerReferences.Remove(chunkIndex);
                _deferredRetryOwners.Remove(chunkIndex);
            }
            else
                _deferredRetryOwnerReferences[chunkIndex] = ownerReferences - 1;
        }

        internal int PrepareRetryFlush()
        {
            if (RetryCount == 0)
            {
                _deferredRetries.Clear();
                _deferredRetriesSorted = true;
                return 0;
            }

            if (!_deferredRetriesSorted && _deferredRetries.Count > 1)
            {
                _deferredRetries.Sort(CompareDeferredRetries);
                _deferredRetriesSorted = true;
            }

            return _deferredRetries.Count;
        }

        internal bool TryGetActiveRetry(int index, out DeferredReplayRetry retry)
        {
            var candidate = _deferredRetries[index];
            var key = MakeDeferredRetryKey(candidate.ChunkIndex, candidate.RecordOffset);
            if (!_deferredRetryByKey.TryGetValue(key, out var activeRetry) ||
                !ReferenceEquals(activeRetry, candidate))
            {
                retry = null;
                return false;
            }

            retry = candidate;
            return true;
        }

        internal void KeepRetryAt(int writeIndex, DeferredReplayRetry retry)
            => _deferredRetries[writeIndex] = retry;

        internal void TruncateRetries(int writeIndex)
        {
            if (writeIndex < _deferredRetries.Count)
                _deferredRetries.RemoveRange(writeIndex, _deferredRetries.Count - writeIndex);
        }

        internal McapMessage ReadRetry(
            DeferredReplayRetry retry,
            McapReader reader,
            McapFileSummary summary,
            Func<string, bool, bool, bool> shouldUseChunkRecords)
        {
            if (summary?.ChunkIndexes == null ||
                retry.ChunkIndex < 0 || retry.ChunkIndex >= summary.ChunkIndexes.Count)
                throw new InvalidDataException("Deferred replay retry references an invalid chunk.");

            var chunk = summary.ChunkIndexes[retry.ChunkIndex];
            if (!_deferredRetryOwners.TryGetValue(retry.ChunkIndex, out var owner))
            {
                owner = reader.ReadChunkRecords(chunk.ChunkStartOffset, chunk.ChunkLength, out var crcValid);
                if (!shouldUseChunkRecords($"Deferred retry chunk {retry.ChunkIndex}", crcValid, true))
                    return null;
                _deferredRetryOwners[retry.ChunkIndex] = owner;
            }

            var offset = retry.RecordOffset;
            var record = McapReplayChunkRecordReader.ReadNext(owner, ref offset);
            if (!record.IsMessage ||
                record.ChannelId != retry.ChannelId ||
                record.Sequence != retry.Sequence ||
                record.LogTime != retry.LogTime ||
                record.PublishTime != retry.PublishTime)
                throw new InvalidDataException("Deferred replay retry no longer matches its source record.");

            var data = new byte[record.DataLength];
            if (record.DataLength > 0)
                Buffer.BlockCopy(owner, record.DataOffset, data, 0, record.DataLength);
            return new McapMessage
            {
                ChannelId = record.ChannelId,
                Sequence = record.Sequence,
                LogTime = record.LogTime,
                PublishTime = record.PublishTime,
                SourceOffset = chunk.ChunkStartOffset,
                SourceRecordOffset = (ulong)record.RecordOffset,
                Data = data
            };
        }

        internal void Clear()
        {
            _deferredPending.Clear();
            _deferredPendingHead = 0;
            _deferredRetries.Clear();
            _deferredRetryByKey.Clear();
            _deferredRetryOwners.Clear();
            _deferredRetryOwnerReferences.Clear();
            _deferredRetriesSorted = false;
            _deferredPendingSorted = true;
            _deferredOwnerReferences.Clear();
            _deferredOwnerBytes = 0;
        }

        internal void SetRetryOwnerCacheEntry(int chunkIndex, byte[] owner)
            => _deferredRetryOwners[chunkIndex] = owner;

        private static ulong MakeDeferredRetryKey(int chunkIndex, int recordOffset)
            => ((ulong)(uint)chunkIndex << 32) | (uint)recordOffset;

        private static int CompareDeferredRetries(DeferredReplayRetry left, DeferredReplayRetry right)
        {
            var cmp = left.LogTime.CompareTo(right.LogTime);
            if (cmp != 0) return cmp;
            cmp = left.ChunkIndex.CompareTo(right.ChunkIndex);
            if (cmp != 0) return cmp;
            return left.RecordOffset.CompareTo(right.RecordOffset);
        }

        private void ReleaseDeferredOwner(byte[] owner)
        {
            if (owner == null || !_deferredOwnerReferences.TryGetValue(owner, out var references))
                return;

            if (references <= 1)
            {
                _deferredOwnerReferences.Remove(owner);
                _deferredOwnerBytes -= owner.LongLength;
            }
            else
            {
                _deferredOwnerReferences[owner] = references - 1;
            }
        }

        private void CompactDeferredPending()
        {
            if (_deferredPendingHead <= 0)
                return;
            if (_deferredPendingHead >= _deferredPending.Count)
            {
                _deferredPending.Clear();
                _deferredPendingHead = 0;
                return;
            }

            _deferredPending.RemoveRange(0, _deferredPendingHead);
            _deferredPendingHead = 0;
        }

        private void CompactDeferredPendingIfUseful()
        {
            if (_deferredPendingHead > 32
                && _deferredPendingHead * 2 >= _deferredPending.Count)
                CompactDeferredPending();
        }

        private static int CompareDeferredMessages(
            DeferredReplayMessage left,
            DeferredReplayMessage right)
        {
            var cmp = left.LogTime.CompareTo(right.LogTime);
            if (cmp != 0) return cmp;
            cmp = left.ChannelId.CompareTo(right.ChannelId);
            if (cmp != 0) return cmp;
            cmp = left.Sequence.CompareTo(right.Sequence);
            if (cmp != 0) return cmp;
            cmp = left.PublishTime.CompareTo(right.PublishTime);
            if (cmp != 0) return cmp;
            cmp = left.SourceOffset.CompareTo(right.SourceOffset);
            return cmp != 0 ? cmp : left.SourceRecordOffset.CompareTo(right.SourceRecordOffset);
        }

        private static int CompareDeferredToMessage(
            DeferredReplayMessage left,
            McapMessage right)
        {
            var cmp = left.LogTime.CompareTo(right.LogTime);
            if (cmp != 0) return cmp;
            cmp = left.ChannelId.CompareTo(right.ChannelId);
            if (cmp != 0) return cmp;
            cmp = left.Sequence.CompareTo(right.Sequence);
            if (cmp != 0) return cmp;
            cmp = left.PublishTime.CompareTo(right.PublishTime);
            if (cmp != 0) return cmp;
            cmp = left.SourceOffset.CompareTo(right.SourceOffset);
            return cmp != 0 ? cmp : left.SourceRecordOffset.CompareTo(right.SourceRecordOffset);
        }
    }
}
