// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Bounded chunk-grouped payload materialization for MCAP Snapshot and History queries.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Groups snapshot candidates by chunk and copies payloads one chunk at a time
    /// under explicit chunk-count and cumulative payload-byte budgets.
    /// </summary>
    internal static class McapSnapshotPayloadReader
    {
        internal const int DefaultMaxSnapshotChunks = 4096;

        internal static Dictionary<ulong, List<SnapshotCandidate>> GroupCandidatesByChunk(
            IEnumerable<SnapshotCandidate> candidates,
            int maxChunks = DefaultMaxSnapshotChunks)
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

        internal static void CopyChunkPayloads(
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
                ReservePayloadBytes(ref payloadBytesCopied, c.DataLength, maxPayloadBytes, "Snapshot");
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
            }
        }

        internal static void ReservePayloadBytes(
            ref long payloadBytesCopied,
            long additionalBytes,
            long maxPayloadBytes,
            string operationName)
        {
            var next = checked(payloadBytesCopied + additionalBytes);
            if (maxPayloadBytes > 0 && next > maxPayloadBytes)
            {
                throw new InvalidOperationException(
                    $"{operationName} read exceeded MaxPayloadBytes={maxPayloadBytes}.");
            }
            payloadBytesCopied = next;
        }
    }
}
