// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Latest-at-or-before snapshot query reader for MCAP replay.

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Reads the latest message at or before a requested timestamp for each declared channel
    /// without mutating replay cursor state, reusing its per-channel candidate dictionary and
    /// descending chunk-order cache across queries.
    /// </summary>
    internal sealed class McapSnapshotReader
    {
        private readonly McapReader _reader;
        private readonly McapFileSummary _summary;
        private readonly Func<string, bool, bool, bool> _shouldUseChunkRecords;
        private readonly Comparison<McapMessage> _compareMessages;
        private readonly Dictionary<ushort, SnapshotCandidate> _latestByChannel = new Dictionary<ushort, SnapshotCandidate>();
        private List<McapChunkIndex> _chunkIndexesByDescendingEndTime;

        internal McapSnapshotReader(
            McapReader reader,
            McapFileSummary summary,
            Func<string, bool, bool, bool> shouldUseChunkRecords,
            Comparison<McapMessage> compareMessages)
        {
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
            _summary = summary ?? throw new ArgumentNullException(nameof(summary));
            _shouldUseChunkRecords = shouldUseChunkRecords ?? throw new ArgumentNullException(nameof(shouldUseChunkRecords));
            _compareMessages = compareMessages ?? throw new ArgumentNullException(nameof(compareMessages));
        }

        internal void Read(
            ulong startTimeNs,
            ulong endTimeNs,
            ulong timeNs,
            List<McapMessage> result,
            out McapReplayEngine.SnapshotMetrics metrics)
        {
            long eligibleChunks = 0;
            long skippedChunks = 0;
            metrics = default;
            long scanChunkReads = 0;
            long payloadChunkReads = 0;
            long peakBufferedChunkBytes = 0;
            long peakBufferedChunkCount = 0;
            long headersScanned = 0;
            long candidateUpdates = 0;
            long payloadCopies = 0;
            long payloadBytesCopied = 0;

            var clampedTime = timeNs > endTimeNs ? endTimeNs : timeNs;
            if (clampedTime < startTimeNs)
                clampedTime = startTimeNs;

            var latestByChannel = _latestByChannel;
            latestByChannel.Clear();
            var chunkIndexes = GetChunkIndexesByDescendingEndTime();
            // Use the declared channel IDs, rather than only the aggregate
            // statistics count. A malformed chunk can contain a message for an
            // undeclared channel; admitting it would satisfy the count early
            // and allow the scan to stop before an older declared channel is
            // considered.
            var declaredChannelIds = new HashSet<ushort>();
            if (_summary.Channels != null)
            {
                foreach (var channel in _summary.Channels)
                {
                    if (channel != null)
                        declaredChannelIds.Add(channel.Id);
                }
            }
            var expectedChannelCount = declaredChannelIds.Count;
            foreach (var chunkIndex in chunkIndexes)
            {
                if (chunkIndex.MessageStartTime > clampedTime)
                {
                    skippedChunks++;
                    continue;
                }
                if (chunkIndex.MessageEndTime < startTimeNs)
                    break;

                eligibleChunks++;

                if (expectedChannelCount > 0 && latestByChannel.Count >= expectedChannelCount
                    && SnapshotCandidate.CanStopScan(latestByChannel, chunkIndex.MessageEndTime))
                    break;

                var uncompressed = _reader.ReadChunkRecords(chunkIndex.ChunkStartOffset, chunkIndex.ChunkLength, out var crcValid);
                scanChunkReads++;
                peakBufferedChunkBytes = Math.Max(peakBufferedChunkBytes, uncompressed.LongLength);
                peakBufferedChunkCount = 1;
                if (!_shouldUseChunkRecords("Snapshot chunk", crcValid, true))
                    continue;

                var offset = 0;
                while (offset + 9 <= uncompressed.Length)
                {
                    var record = McapReplayChunkRecordReader.ReadNext(uncompressed, ref offset);
                    headersScanned++;
                    if (!record.IsMessage)
                        continue;

                    var logNs = record.LogTime;
                    var dataLen = record.DataLength;
                    if (logNs > clampedTime)
                        continue;
                    if (expectedChannelCount > 0 && !declaredChannelIds.Contains(record.ChannelId))
                        continue;

                    var candidate = new SnapshotCandidate(
                        chunkIndex.ChunkStartOffset,
                        chunkIndex.ChunkLength,
                        record.DataOffset,
                        dataLen,
                        record.ChannelId,
                        record.Sequence,
                        logNs,
                        record.PublishTime,
                        chunkIndex.ChunkStartOffset,
                        (ulong)record.RecordOffset,
                        crcValid);
                    if (latestByChannel.TryGetValue(record.ChannelId, out var current)
                        && SnapshotCandidate.Compare(candidate, current) <= 0)
                        continue;
                    latestByChannel[record.ChannelId] = candidate;
                    candidateUpdates++;
                }
            }

            var candidatesByChunk = McapSnapshotPayloadReader.GroupCandidatesByChunk(latestByChannel.Values);
            try
            {
                foreach (var group in candidatesByChunk.Values)
                {
                    var first = group[0];
                    var payloadChunk = _reader.ReadChunkRecords(first.ChunkStartOffset, first.ChunkLength, out var crcValid);
                    payloadChunkReads++;
                    peakBufferedChunkBytes = Math.Max(peakBufferedChunkBytes, payloadChunk.LongLength);
                    peakBufferedChunkCount = Math.Max(peakBufferedChunkCount, 1);
                    if (!_shouldUseChunkRecords("Snapshot payload chunk", crcValid, first.ScanCrcValid))
                        throw new InvalidDataException("A selected snapshot chunk failed CRC validation during payload lookup.");
                    McapSnapshotPayloadReader.CopyChunkPayloads(
                        payloadChunk, group, result, McapSequentialReadLimits.DefaultMaxPayloadBytes, ref payloadCopies, ref payloadBytesCopied);
                }
                if (result.Count > 1)
                    result.Sort(_compareMessages);
            }
            catch
            {
                result.Clear();
                throw;
            }
            finally
            {
                metrics = new McapReplayEngine.SnapshotMetrics(
                    eligibleChunks,
                    skippedChunks,
                    scanChunkReads,
                    headersScanned,
                    candidateUpdates,
                    payloadCopies,
                    payloadBytesCopied,
                    result.Count,
                    payloadChunkReads,
                    peakBufferedChunkBytes,
                    peakBufferedChunkCount);
            }
        }

        private List<McapChunkIndex> GetChunkIndexesByDescendingEndTime()
        {
            if (_chunkIndexesByDescendingEndTime != null)
                return _chunkIndexesByDescendingEndTime;

            var ordered = McapLatestAtQuery.OrderChunkIndexesByDescendingEndTime(_summary.ChunkIndexes);
            _chunkIndexesByDescendingEndTime = ordered;
            return ordered;
        }
    }
}
