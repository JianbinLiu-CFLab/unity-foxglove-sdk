// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Replay
// Purpose: Chronological and bounded MCAP history query reader.

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Executes range history queries over a loaded MCAP file without mutating replay cursor state.
    /// </summary>
    internal sealed class McapHistoryReader
    {
        private readonly McapReader _reader;
        private readonly McapFileSummary _summary;
        private readonly Func<string, bool, bool, bool> _shouldUseChunkRecords;
        private readonly Comparison<McapMessage> _compareMessages;
        private readonly McapHistoryChunkOrderCache _chunkOrder = new McapHistoryChunkOrderCache();
        private readonly McapIndexedHistoryReader _indexedReader;

        internal McapHistoryReader(
            McapReader reader,
            McapFileSummary summary,
            Func<string, bool, bool, bool> shouldUseChunkRecords,
            Comparison<McapMessage> compareMessages)
        {
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
            _summary = summary ?? throw new ArgumentNullException(nameof(summary));
            _shouldUseChunkRecords = shouldUseChunkRecords ?? throw new ArgumentNullException(nameof(shouldUseChunkRecords));
            _compareMessages = compareMessages ?? throw new ArgumentNullException(nameof(compareMessages));
            _indexedReader = new McapIndexedHistoryReader(_reader, _summary, _shouldUseChunkRecords, _compareMessages);
        }

        internal McapReplayEngine.HistoryMetrics Read(
            ulong startTimeNs,
            ulong endTimeNs,
            ulong fromTimeNs,
            ulong toTimeNs,
            List<McapMessage> result,
            int maxMessages,
            ISet<ushort> channelFilter,
            long maxHistoryPayloadBytes,
            long maxHistorySpoolBytes)
        {
            var clampedFrom = fromTimeNs < startTimeNs ? startTimeNs : fromTimeNs;
            var clampedTo = toTimeNs > endTimeNs ? endTimeNs : toTimeNs;
            if (clampedTo < clampedFrom)
                return new McapReplayEngine.HistoryMetrics(0, 0, 0, 0);

            if (maxMessages > 0
                && _indexedReader.TryRead(
                    clampedFrom,
                    clampedTo,
                    result,
                    maxMessages,
                    channelFilter,
                    maxHistoryPayloadBytes,
                    out var indexedMetrics))
                return indexedMetrics;

            var boundedCandidates = maxMessages > 0
                ? new List<McapHistoryCandidate>(maxMessages)
                : null;
            long filteredRecords = 0;
            long candidateCount = 0;
            long payloadCopies = 0;
            long payloadBytesCopied = 0;
            long peakDecompressedChunkBytes = 0;
            long peakDecompressedChunkCount = 0;
            long peakRetainedDecompressedBytes = 0;
            long candidatePayloadCopies = 0;
            long decompressedChunkReads = 0;
            var finalizedCandidateCount = 0;
            using var historySpool = boundedCandidates != null
                ? new McapHistoryChunkSpool(maxHistorySpoolBytes)
                : null;
            var boundedChunkNumbers = boundedCandidates != null
                ? _chunkOrder.Get(_summary)
                : null;
            try
            {
                var chunkIterations = boundedChunkNumbers != null
                    ? boundedChunkNumbers.Count
                    : _summary.ChunkIndexes.Count;
                for (var chunkIteration = 0; chunkIteration < chunkIterations; chunkIteration++)
                {
                    var chunkNumber = boundedChunkNumbers != null
                        ? boundedChunkNumbers[chunkIteration]
                        : chunkIteration;
                    var chunkIndex = _summary.ChunkIndexes[chunkNumber];
                    if (boundedCandidates != null)
                    {
                        if (chunkIndex.MessageEndTime < clampedFrom)
                            break;
                        if (chunkIndex.MessageStartTime > clampedTo)
                            continue;
                    }
                    else
                    {
                        if (chunkIndex.MessageStartTime > clampedTo)
                            break;
                        if (chunkIndex.MessageEndTime < clampedFrom)
                            continue;
                    }

                    var uncompressed = _reader.ReadChunkRecords(chunkIndex.ChunkStartOffset, chunkIndex.ChunkLength, out var crcValid);
                    decompressedChunkReads++;
                    if (!_shouldUseChunkRecords("History chunk", crcValid, true))
                        continue;
                    peakDecompressedChunkBytes = Math.Max(peakDecompressedChunkBytes, uncompressed.LongLength);
                    peakDecompressedChunkCount = Math.Max(peakDecompressedChunkCount, 1);
                    peakRetainedDecompressedBytes = Math.Max(peakRetainedDecompressedBytes, uncompressed.LongLength);

                    var offset = 0;
                    while (offset + 9 <= uncompressed.Length)
                    {
                        var record = McapReplayChunkRecordReader.ReadNext(uncompressed, ref offset);
                        if (!record.IsMessage)
                            continue;

                        var logNs = record.LogTime;
                        var dataLen = record.DataLength;
                        if (logNs < clampedFrom || logNs > clampedTo)
                            continue;
                        if (channelFilter != null && !channelFilter.Contains(record.ChannelId))
                        {
                            filteredRecords++;
                            continue;
                        }

                        candidateCount++;

                        if (boundedCandidates != null)
                        {
                            var candidate = new McapHistoryCandidate(
                                chunkNumber,
                                record.DataOffset,
                                dataLen,
                                record.ChannelId,
                                record.Sequence,
                                logNs,
                                record.PublishTime,
                                chunkIndex.ChunkStartOffset,
                                (ulong)record.RecordOffset);
                            var remainingCandidateSlots = maxMessages - finalizedCandidateCount;
                            if (remainingCandidateSlots > 0)
                                McapHistoryCandidate.InsertBoundedCore(
                                    boundedCandidates,
                                    candidate,
                                    remainingCandidateSlots,
                                    out _);
                            continue;
                        }

                        McapPayloadBudget.Reserve(ref payloadBytesCopied, dataLen, maxHistoryPayloadBytes, "History");
                        var data = new byte[dataLen];
                        Buffer.BlockCopy(uncompressed, record.DataOffset, data, 0, dataLen);
                        result.Add(new McapMessage
                        {
                            ChannelId = record.ChannelId,
                            Sequence = record.Sequence,
                            LogTime = logNs,
                            PublishTime = record.PublishTime,
                            SourceOffset = chunkIndex.ChunkStartOffset,
                            SourceRecordOffset = (ulong)record.RecordOffset,
                            Data = data
                        });
                        payloadCopies++;
                    }

                    if (boundedCandidates != null)
                    {
                        var nextMaxEndTime = chunkIteration + 1 < chunkIterations
                            ? _summary.ChunkIndexes[boundedChunkNumbers[chunkIteration + 1]].MessageEndTime
                            : 0UL;
                        var noRelevantChunksRemain = chunkIteration + 1 >= chunkIterations
                            || nextMaxEndTime < clampedFrom;
                        for (var candidateIndex = boundedCandidates.Count - 1;
                             candidateIndex >= 0;
                             candidateIndex--)
                        {
                            var candidate = boundedCandidates[candidateIndex];
                            if (candidate.ChunkNumber != chunkNumber
                                || (!noRelevantChunksRemain && candidate.LogTime <= nextMaxEndTime))
                                continue;

                            AppendCandidate(
                                result, candidate, McapHistoryCandidate.CopyPayload(uncompressed, candidate.DataOffset, candidate.DataLength),
                                maxHistoryPayloadBytes, ref candidatePayloadCopies, ref payloadCopies, ref payloadBytesCopied);
                            boundedCandidates.RemoveAt(candidateIndex);
                            finalizedCandidateCount++;
                        }

                        if (finalizedCandidateCount >= maxMessages)
                            break;
                        if (!string.IsNullOrEmpty(chunkIndex.Compression)
                            && McapHistoryCandidate.HasForChunk(boundedCandidates, chunkNumber))
                            historySpool?.Store(chunkNumber, uncompressed);
                    }
                }

                if (boundedCandidates != null && boundedCandidates.Count > 0)
                {
                    var candidatesByChunk = new Dictionary<int, List<McapHistoryCandidate>>();
                    foreach (var candidate in boundedCandidates)
                    {
                        if (!candidatesByChunk.TryGetValue(candidate.ChunkNumber, out var chunkCandidates))
                        {
                            chunkCandidates = new List<McapHistoryCandidate>();
                            candidatesByChunk[candidate.ChunkNumber] = chunkCandidates;
                        }

                        chunkCandidates.Add(candidate);
                    }

                    foreach (var chunkPair in candidatesByChunk)
                    {
                        var chunkIndex = _summary.ChunkIndexes[chunkPair.Key];
                        var candidates = chunkPair.Value;
                        var firstCandidate = candidates[0];
                        if (string.IsNullOrEmpty(chunkIndex.Compression)
                            && _reader.TryReadUncompressedChunkPayload(
                                chunkIndex.ChunkStartOffset,
                                chunkIndex.ChunkLength,
                                firstCandidate.DataOffset,
                                firstCandidate.DataLength,
                                out var firstPayload,
                                out var directCrcValid))
                        {
                            if (!_shouldUseChunkRecords("History payload chunk", directCrcValid, true))
                                continue;

                            AppendCandidate(
                                result, firstCandidate, firstPayload, maxHistoryPayloadBytes,
                                ref candidatePayloadCopies, ref payloadCopies, ref payloadBytesCopied);

                            for (var candidateIndex = 1; candidateIndex < candidates.Count; candidateIndex++)
                            {
                                var candidate = candidates[candidateIndex];
                                if (!_reader.TryReadUncompressedChunkPayload(
                                        chunkIndex.ChunkStartOffset,
                                        chunkIndex.ChunkLength,
                                        candidate.DataOffset,
                                        candidate.DataLength,
                                        out var payload,
                                        out var crcValid))
                                {
                                    throw new InvalidDataException("Chunk compression changed while materializing History candidates.");
                                }

                                if (!_shouldUseChunkRecords("History payload chunk", crcValid, false))
                                    continue;
                                AppendCandidate(
                                    result, candidate, payload, maxHistoryPayloadBytes,
                                    ref candidatePayloadCopies, ref payloadCopies, ref payloadBytesCopied);
                            }

                            continue;
                        }

                        if (string.IsNullOrEmpty(chunkIndex.Compression))
                        {
                            var uncompressed = _reader.ReadChunkRecords(
                                chunkIndex.ChunkStartOffset,
                                chunkIndex.ChunkLength,
                                out var fallbackCrcValid);
                            decompressedChunkReads++;
                            if (!_shouldUseChunkRecords("History chunk", fallbackCrcValid, true))
                                continue;

                            foreach (var candidate in candidates)
                                AppendCandidate(
                                    result, candidate, McapHistoryCandidate.CopyPayload(uncompressed, candidate.DataOffset, candidate.DataLength),
                                    maxHistoryPayloadBytes, ref candidatePayloadCopies, ref payloadCopies, ref payloadBytesCopied);

                            continue;
                        }

                        var spooledPayloads = new List<byte[]>(candidates.Count);
                        var useSpool = historySpool != null;
                        if (useSpool)
                        {
                            foreach (var candidate in candidates)
                            {
                                if (!historySpool.TryCopyPayload(
                                        chunkPair.Key,
                                        candidate.DataOffset,
                                        candidate.DataLength,
                                        out var payload))
                                {
                                    useSpool = false;
                                    break;
                                }
                                spooledPayloads.Add(payload);
                            }
                        }

                        if (useSpool)
                        {
                            for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
                                AppendCandidate(
                                    result, candidates[candidateIndex], spooledPayloads[candidateIndex],
                                    maxHistoryPayloadBytes, ref candidatePayloadCopies, ref payloadCopies, ref payloadBytesCopied);

                            continue;
                        }

                        var fallbackUncompressed = _reader.ReadChunkRecords(
                            chunkIndex.ChunkStartOffset,
                            chunkIndex.ChunkLength,
                            out var compressedFallbackCrcValid);
                        decompressedChunkReads++;
                        if (!_shouldUseChunkRecords("History chunk", compressedFallbackCrcValid, true))
                            continue;
                        peakDecompressedChunkBytes = Math.Max(
                            peakDecompressedChunkBytes,
                            fallbackUncompressed.LongLength);
                        peakDecompressedChunkCount = Math.Max(peakDecompressedChunkCount, 1);
                        peakRetainedDecompressedBytes = Math.Max(
                            peakRetainedDecompressedBytes,
                            fallbackUncompressed.LongLength);
                        foreach (var candidate in candidates)
                            AppendCandidate(
                                result, candidate, McapHistoryCandidate.CopyPayload(fallbackUncompressed, candidate.DataOffset, candidate.DataLength),
                                maxHistoryPayloadBytes, ref candidatePayloadCopies, ref payloadCopies, ref payloadBytesCopied);
                    }
                }

                if (boundedCandidates != null)
                    boundedCandidates.Sort(McapHistoryCandidate.Compare);

                if (result.Count > 1)
                    result.Sort(_compareMessages);

                TrimToLatestMessages(result, maxMessages);
            }
            catch
            {
                result.Clear();
                throw;
            }

            return new McapReplayEngine.HistoryMetrics(
                candidateCount, payloadCopies, payloadBytesCopied, filteredRecords,
                peakDecompressedChunkBytes, peakDecompressedChunkCount, peakRetainedDecompressedBytes,
                candidatePayloadCopies, decompressedChunkReads);
        }

        private static void AppendCandidate(
            List<McapMessage> result, McapHistoryCandidate candidate, byte[] data, long maxPayloadBytes,
            ref long candidatePayloadCopies, ref long payloadCopies, ref long payloadBytesCopied)
        {
            McapPayloadBudget.Reserve(ref payloadBytesCopied, candidate.DataLength, maxPayloadBytes, "History");
            candidate.Data = data;
            candidatePayloadCopies++;
            payloadCopies++;
            result.Add(new McapMessage
            {
                ChannelId = candidate.ChannelId, Sequence = candidate.Sequence, LogTime = candidate.LogTime,
                PublishTime = candidate.PublishTime, SourceOffset = candidate.SourceOffset,
                SourceRecordOffset = candidate.SourceRecordOffset, Data = data
            });
        }

        private static void TrimToLatestMessages(List<McapMessage> result, int maxMessages)
        {
            if (maxMessages <= 0 || result.Count <= maxMessages)
                return;

            result.RemoveRange(0, result.Count - maxMessages);
        }
    }
}
