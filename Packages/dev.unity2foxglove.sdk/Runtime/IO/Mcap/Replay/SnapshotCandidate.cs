// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace Unity.FoxgloveSDK.IO
{
    internal readonly struct SnapshotCandidate
    {
        internal SnapshotCandidate(
            ulong chunkStartOffset,
            ulong chunkLength,
            int dataOffset,
            int dataLength,
            ushort channelId,
            uint sequence,
            ulong logTime,
            ulong publishTime,
            ulong sourceOffset,
            ulong sourceRecordOffset,
            bool scanCrcValid)
        {
            ChunkStartOffset = chunkStartOffset;
            ChunkLength = chunkLength;
            DataOffset = dataOffset;
            DataLength = dataLength;
            ChannelId = channelId;
            Sequence = sequence;
            LogTime = logTime;
            PublishTime = publishTime;
            SourceOffset = sourceOffset;
            SourceRecordOffset = sourceRecordOffset;
            ScanCrcValid = scanCrcValid;
        }

        internal ulong ChunkStartOffset { get; }
        internal ulong ChunkLength { get; }
        internal int DataOffset { get; }
        internal int DataLength { get; }
        internal ushort ChannelId { get; }
        internal bool ScanCrcValid { get; }
        internal uint Sequence { get; }
        internal ulong LogTime { get; }
        internal ulong PublishTime { get; }
        internal ulong SourceOffset { get; }
        internal ulong SourceRecordOffset { get; }

        internal static bool CanStopScan(
            Dictionary<ushort, SnapshotCandidate> latestByChannel,
            ulong nextOlderChunkEndTime)
        {
            var oldestSelected = ulong.MaxValue;
            foreach (var candidate in latestByChannel.Values)
            {
                if (candidate.LogTime < oldestSelected)
                    oldestSelected = candidate.LogTime;
            }
            return nextOlderChunkEndTime < oldestSelected;
        }

        internal static int Compare(SnapshotCandidate left, SnapshotCandidate right)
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
    }
}
