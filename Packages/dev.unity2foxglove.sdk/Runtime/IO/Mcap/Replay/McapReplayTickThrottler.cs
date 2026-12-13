// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Applies the per-tick replay message soft cap without splitting log-time groups.
    /// A budget of zero or less means unlimited for the current tick.
    /// </summary>
    internal static class McapReplayTickThrottler
    {
        internal static Dictionary<ulong, List<SnapshotCandidate>> GroupSnapshotCandidatesByChunk(
            IEnumerable<SnapshotCandidate> candidates,
            int maxChunks)
        {
            var groups = new Dictionary<ulong, List<SnapshotCandidate>>();
            foreach (var candidate in candidates)
            {
                if (!groups.TryGetValue(candidate.ChunkStartOffset, out var group))
                {
                    if (groups.Count >= maxChunks)
                        throw new InvalidOperationException($"Snapshot selected chunk count exceeded limit {maxChunks}.");
                    group = new List<SnapshotCandidate>();
                    groups[candidate.ChunkStartOffset] = group;
                }
                group.Add(candidate);
            }
            return groups;
        }

        internal static void CopySnapshotChunkPayloads(
            byte[] payloadChunk,
            List<SnapshotCandidate> group,
            List<McapMessage> result,
            long maxPayloadBytes,
            ref long payloadCopies,
            ref long payloadBytesCopied)
        {
            for (var i = 0; i < group.Count; i++)
            {
                var c = group[i];
                if (checked(payloadBytesCopied + c.DataLength) > maxPayloadBytes)
                    throw new InvalidOperationException($"Snapshot payload bytes exceeded limit {maxPayloadBytes}.");
                var data = new byte[c.DataLength];
                Buffer.BlockCopy(payloadChunk, c.DataOffset, data, 0, c.DataLength);
                result.Add(new McapMessage
                {
                    ChannelId = c.ChannelId,
                    Sequence = c.Sequence,
                    LogTime = c.LogTime,
                    PublishTime = c.PublishTime,
                    SourceOffset = c.SourceOffset,
                    SourceRecordOffset = c.SourceRecordOffset,
                    Data = data
                });
                payloadCopies++;
                payloadBytesCopied = checked(payloadBytesCopied + c.DataLength);
            }
        }

        internal static int HardMessageCap(int maxMessagesPerTick)
        {
            if (maxMessagesPerTick <= 0)
                return 0;
            long scaled = (long)maxMessagesPerTick * 4L;
            long bounded = scaled > 4096L ? scaled : 4096L;
            return bounded > int.MaxValue ? int.MaxValue : (int)bounded;
        }

        internal static int CountPrefixPreservingLogTimeGroup(
            IReadOnlyList<McapMessage> result,
            int maxMessagesPerTick)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (result.Count == 0)
                return 0;
            if (maxMessagesPerTick <= 0)
                return result.Count;

            if (result.Count <= maxMessagesPerTick)
                return result.Count;

            var hardCap = HardMessageCap(maxMessagesPerTick);
            var takeCount = maxMessagesPerTick;
            var cutoffLogTime = result[takeCount - 1].LogTime;
            while (takeCount < result.Count
                   && takeCount < hardCap
                   && result[takeCount].LogTime == cutoffLogTime)
                takeCount++;
            return takeCount;
        }
    }
}
