// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Indexed fast path for bounded MCAP replay history queries.

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Resolves bounded history queries via per-chunk MCAP message indexes when available
    /// and unambiguous, materializing only the chunks that hold winning records.
    /// </summary>
    internal sealed class McapIndexedHistoryReader
    {
        private readonly McapReader _reader;
        private readonly McapFileSummary _summary;
        private readonly Func<string, bool, bool, bool> _shouldUseChunkRecords;
        private readonly Comparison<McapMessage> _compareMessages;

        internal McapIndexedHistoryReader(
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

        internal bool TryRead(
            ulong clampedFrom,
            ulong clampedTo,
            List<McapMessage> result,
            int maxMessages,
            ISet<ushort> channelFilter,
            long maxHistoryPayloadBytes,
            out McapReplayEngine.HistoryMetrics metrics)
        {
            metrics = default;
            if (_summary?.ChunkIndexes == null || _summary.ChunkIndexes.Count == 0)
                return false;

            var candidates = new List<McapIndexedHistoryCandidate>();
            var candidateLimit = maxMessages == int.MaxValue ? int.MaxValue : maxMessages + 1;
            long candidateCount = 0;
            long filteredRecords = 0;
            try
            {
                for (var chunkNumber = 0; chunkNumber < _summary.ChunkIndexes.Count; chunkNumber++)
                {
                    var chunkIndex = _summary.ChunkIndexes[chunkNumber];
                    if (chunkIndex.MessageIndexOffsets == null || chunkIndex.MessageIndexOffsets.Count == 0)
                        return false;

                    foreach (var indexOffset in chunkIndex.MessageIndexOffsets)
                    {
                        var messageIndex = _reader.ReadMessageIndex(
                            indexOffset.Value,
                            chunkIndex.MessageIndexLength);
                        if (messageIndex.ChannelId != indexOffset.Key)
                            return false;

                        foreach (var entry in messageIndex.Records)
                        {
                            if (entry.timestamp < clampedFrom || entry.timestamp > clampedTo)
                                continue;
                            if (channelFilter != null && !channelFilter.Contains(messageIndex.ChannelId))
                            {
                                filteredRecords++;
                                continue;
                            }

                            candidateCount++;
                            McapIndexedHistoryCandidate.InsertBounded(
                                candidates,
                                chunkNumber,
                                messageIndex.ChannelId,
                                entry.timestamp,
                                chunkIndex.ChunkStartOffset,
                                entry.offset,
                                candidateLimit);
                        }
                    }
                }
            }
            catch (Exception ex) when (
                ex is InvalidDataException
                || ex is EndOfStreamException
                || ex is IOException
                || ex is NotSupportedException)
            {
                return false;
            }

            candidates.Sort(McapIndexedHistoryCandidate.Compare);
            if (candidates.Count > maxMessages)
            {
                var cut = candidates.Count - maxMessages;
                if (cut > 0
                    && candidates[cut - 1].LogTime == candidates[cut].LogTime
                    && candidates[cut - 1].ChannelId == candidates[cut].ChannelId)
                    return false;
                candidates.RemoveRange(0, cut);
            }

            var candidatesByChunk = new Dictionary<int, Dictionary<ulong, McapIndexedHistoryCandidate>>();
            foreach (var candidate in candidates)
            {
                if (!candidatesByChunk.TryGetValue(candidate.ChunkNumber, out var chunkCandidates))
                {
                    chunkCandidates = new Dictionary<ulong, McapIndexedHistoryCandidate>();
                    candidatesByChunk[candidate.ChunkNumber] = chunkCandidates;
                }

                if (chunkCandidates.ContainsKey(candidate.SourceRecordOffset))
                    return false;
                chunkCandidates[candidate.SourceRecordOffset] = candidate;
            }

            var indexedResult = new List<McapMessage>(candidates.Count);
            long payloadBytesCopied = 0;
            long decompressedChunkReads = 0;
            long peakDecompressedChunkBytes = 0;
            foreach (var chunkPair in candidatesByChunk)
            {
                var chunkIndex = _summary.ChunkIndexes[chunkPair.Key];
                var uncompressed = _reader.ReadChunkRecords(
                    chunkIndex.ChunkStartOffset,
                    chunkIndex.ChunkLength,
                    out var crcValid);
                decompressedChunkReads++;
                if (!_shouldUseChunkRecords("History indexed chunk", crcValid, true))
                    return false;

                peakDecompressedChunkBytes = Math.Max(peakDecompressedChunkBytes, uncompressed.LongLength);
                var offset = 0;
                var matched = 0;
                while (offset + 9 <= uncompressed.Length)
                {
                    var record = McapReplayChunkRecordReader.ReadNext(uncompressed, ref offset);
                    if (!record.IsMessage
                        || !chunkPair.Value.TryGetValue((ulong)record.RecordOffset, out var candidate))
                        continue;
                    if (record.ChannelId != candidate.ChannelId || record.LogTime != candidate.LogTime)
                        return false;

                    McapPayloadBudget.Reserve(
                        ref payloadBytesCopied,
                        record.DataLength,
                        maxHistoryPayloadBytes,
                        "History");
                    var data = McapHistoryCandidate.CopyPayload(uncompressed, record.DataOffset, record.DataLength);
                    indexedResult.Add(new McapMessage
                    {
                        ChannelId = record.ChannelId,
                        Sequence = record.Sequence,
                        LogTime = record.LogTime,
                        PublishTime = record.PublishTime,
                        SourceOffset = candidate.SourceOffset,
                        SourceRecordOffset = candidate.SourceRecordOffset,
                        Data = data
                    });
                    matched++;
                }

                if (matched != chunkPair.Value.Count)
                    return false;
            }

            indexedResult.Sort(_compareMessages);
            result.AddRange(indexedResult);
            metrics = new McapReplayEngine.HistoryMetrics(
                candidateCount,
                indexedResult.Count,
                payloadBytesCopied,
                filteredRecords,
                peakDecompressedChunkBytes,
                candidatesByChunk.Count == 0 ? 0 : 1,
                peakDecompressedChunkBytes,
                indexedResult.Count,
                decompressedChunkReads);
            return true;
        }
    }
}
