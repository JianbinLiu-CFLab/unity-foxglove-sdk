// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Bounded history candidate records and min-heap selection helpers.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Unmaterialized candidate message selected during a bounded history chunk scan.
    /// </summary>
    internal sealed class McapHistoryCandidate
    {
        internal McapHistoryCandidate(
            int chunkNumber,
            int dataOffset,
            int dataLength,
            ushort channelId,
            uint sequence,
            ulong logTime,
            ulong publishTime,
            ulong sourceOffset,
            ulong sourceRecordOffset)
            : this(
                chunkNumber,
                dataOffset,
                dataLength,
                channelId,
                sequence,
                logTime,
                publishTime,
                sourceOffset,
                sourceRecordOffset,
                null)
        {
        }

        internal McapHistoryCandidate(
            int chunkNumber,
            int dataOffset,
            int dataLength,
            ushort channelId,
            uint sequence,
            ulong logTime,
            ulong publishTime,
            ulong sourceOffset,
            ulong sourceRecordOffset,
            byte[] data)
        {
            ChunkNumber = chunkNumber;
            DataOffset = dataOffset;
            DataLength = dataLength;
            ChannelId = channelId;
            Sequence = sequence;
            LogTime = logTime;
            PublishTime = publishTime;
            SourceOffset = sourceOffset;
            SourceRecordOffset = sourceRecordOffset;
            Data = data;
        }

        internal int ChunkNumber { get; }
        internal int DataOffset { get; }
        internal int DataLength { get; }
        internal ushort ChannelId { get; }
        internal uint Sequence { get; }
        internal ulong LogTime { get; }
        internal ulong PublishTime { get; }
        internal ulong SourceOffset { get; }
        internal ulong SourceRecordOffset { get; }
        internal byte[] Data { get; set; }

        internal static void InsertBoundedCore(
            List<McapHistoryCandidate> candidates,
            McapHistoryCandidate candidate,
            int maxMessages,
            out McapHistoryCandidate evicted)
        {
            var insertAt = candidates.Count;
            while (insertAt > 0
                   && Compare(candidates[insertAt - 1], candidate) > 0)
                insertAt--;
            candidates.Insert(insertAt, candidate);
            evicted = null;
            if (candidates.Count > maxMessages)
            {
                evicted = candidates[0];
                candidates.RemoveAt(0);
            }
        }

        internal static int Compare(McapHistoryCandidate left, McapHistoryCandidate right)
        {
            var compare = left.LogTime.CompareTo(right.LogTime);
            if (compare != 0) return compare;
            compare = left.ChannelId.CompareTo(right.ChannelId);
            if (compare != 0) return compare;
            compare = left.Sequence.CompareTo(right.Sequence);
            if (compare != 0) return compare;
            compare = left.PublishTime.CompareTo(right.PublishTime);
            if (compare != 0) return compare;
            compare = left.SourceOffset.CompareTo(right.SourceOffset);
            return compare != 0 ? compare : left.SourceRecordOffset.CompareTo(right.SourceRecordOffset);
        }

        internal static bool HasForChunk(List<McapHistoryCandidate> candidates, int chunkNumber)
        {
            foreach (var candidate in candidates)
            {
                if (candidate.ChunkNumber == chunkNumber)
                    return true;
            }

            return false;
        }

        internal static byte[] CopyPayload(byte[] source, int offset, int length)
        {
            var data = new byte[length];
            Buffer.BlockCopy(source, offset, data, 0, length);
            return data;
        }
    }

    /// <summary>
    /// Candidate pointer resolved from MCAP message indexes for bounded indexed history queries.
    /// </summary>
    internal sealed class McapIndexedHistoryCandidate
    {
        internal McapIndexedHistoryCandidate(
            int chunkNumber,
            ushort channelId,
            ulong logTime,
            ulong sourceOffset,
            ulong sourceRecordOffset)
        {
            ChunkNumber = chunkNumber;
            ChannelId = channelId;
            LogTime = logTime;
            SourceOffset = sourceOffset;
            SourceRecordOffset = sourceRecordOffset;
        }

        internal int ChunkNumber { get; }
        internal ushort ChannelId { get; }
        internal ulong LogTime { get; }
        internal ulong SourceOffset { get; }
        internal ulong SourceRecordOffset { get; }

        internal static int Compare(McapIndexedHistoryCandidate left, McapIndexedHistoryCandidate right)
        {
            var compare = left.LogTime.CompareTo(right.LogTime);
            if (compare != 0) return compare;
            compare = left.ChannelId.CompareTo(right.ChannelId);
            if (compare != 0) return compare;
            compare = left.SourceOffset.CompareTo(right.SourceOffset);
            return compare != 0 ? compare : left.SourceRecordOffset.CompareTo(right.SourceRecordOffset);
        }

        internal static void InsertBounded(
            List<McapIndexedHistoryCandidate> candidates,
            int chunkNumber,
            ushort channelId,
            ulong logTime,
            ulong sourceOffset,
            ulong sourceRecordOffset,
            int maxCandidates)
        {
            if (maxCandidates <= 0)
                return;

            if (candidates.Count >= maxCandidates
                && CompareToValues(
                    candidates[0],
                    channelId,
                    logTime,
                    sourceOffset,
                    sourceRecordOffset) >= 0)
                return;

            var candidate = new McapIndexedHistoryCandidate(
                chunkNumber,
                channelId,
                logTime,
                sourceOffset,
                sourceRecordOffset);
            if (candidates.Count < maxCandidates)
            {
                candidates.Add(candidate);
                SiftUp(candidates, candidates.Count - 1);
                return;
            }

            candidates[0] = candidate;
            SiftDown(candidates, 0);
        }

        private static int CompareToValues(
            McapIndexedHistoryCandidate existing,
            ushort channelId,
            ulong logTime,
            ulong sourceOffset,
            ulong sourceRecordOffset)
        {
            var compare = existing.LogTime.CompareTo(logTime);
            if (compare != 0) return compare;
            compare = existing.ChannelId.CompareTo(channelId);
            if (compare != 0) return compare;
            compare = existing.SourceOffset.CompareTo(sourceOffset);
            return compare != 0 ? compare : existing.SourceRecordOffset.CompareTo(sourceRecordOffset);
        }

        private static void SiftUp(List<McapIndexedHistoryCandidate> candidates, int index)
        {
            while (index > 0)
            {
                var parent = (index - 1) / 2;
                if (Compare(candidates[parent], candidates[index]) <= 0)
                    break;
                var parentCandidate = candidates[parent];
                candidates[parent] = candidates[index];
                candidates[index] = parentCandidate;
                index = parent;
            }
        }

        private static void SiftDown(List<McapIndexedHistoryCandidate> candidates, int index)
        {
            while (true)
            {
                var left = index * 2 + 1;
                if (left >= candidates.Count)
                    return;
                var right = left + 1;
                var smallest = right < candidates.Count
                    && Compare(candidates[right], candidates[left]) < 0
                    ? right
                    : left;
                if (Compare(candidates[index], candidates[smallest]) <= 0)
                    return;
                var currentCandidate = candidates[index];
                candidates[index] = candidates[smallest];
                candidates[smallest] = currentCandidate;
                index = smallest;
            }
        }
    }
}
