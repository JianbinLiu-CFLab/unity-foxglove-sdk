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
        /// <summary>Structural counters collected by the most recent <see cref="Snapshot"/> call.</summary>
        public readonly struct SnapshotMetrics
        {
            public SnapshotMetrics(
                long eligibleChunks, long skippedChunks, long decompressedChunks, long headersScanned,
                long candidateUpdates, long payloadCopies, long payloadBytesCopied, long returnedMessages)
                : this(eligibleChunks, skippedChunks, decompressedChunks, headersScanned,
                    candidateUpdates, payloadCopies, payloadBytesCopied, returnedMessages, 0, 0, 0)
            {
            }

            internal SnapshotMetrics(
                long eligibleChunks, long skippedChunks, long scanChunkReads, long headersScanned,
                long candidateUpdates, long payloadCopies, long payloadBytesCopied, long returnedMessages,
                long payloadChunkReads, long peakBufferedChunkBytes, long peakBufferedChunkCount)
            {
                EligibleChunks = eligibleChunks; SkippedChunks = skippedChunks;
                ScanChunkReads = scanChunkReads; PayloadChunkReads = payloadChunkReads;
                PeakBufferedChunkBytes = peakBufferedChunkBytes; PeakBufferedChunkCount = peakBufferedChunkCount;
                HeadersScanned = headersScanned; CandidateUpdates = candidateUpdates;
                PayloadCopies = payloadCopies; PayloadBytesCopied = payloadBytesCopied;
                ReturnedMessages = returnedMessages;
            }

            public long EligibleChunks { get; }
            public long SkippedChunks { get; }
            public long DecompressedChunks => ScanChunkReads + PayloadChunkReads;
            public long ScanChunkReads { get; }
            public long PayloadChunkReads { get; }
            public long PeakBufferedChunkBytes { get; }
            public long PeakBufferedChunkCount { get; }
            public long HeadersScanned { get; }
            public long CandidateUpdates { get; }
            public long PayloadCopies { get; }
            public long PayloadBytesCopied { get; }
            public long ReturnedMessages { get; }
        }

        /// <summary>Structural counters collected by the most recent <see cref="History"/> call.</summary>
        public readonly struct HistoryMetrics
        {
            public HistoryMetrics(
                long candidateCount, long payloadCopies, long payloadBytesCopied, long filteredRecords,
                long peakDecompressedChunkBytes = 0, long peakDecompressedChunkCount = 0,
                long peakRetainedDecompressedBytes = 0, long candidatePayloadCopies = 0, long decompressedChunkReads = 0)
            {
                CandidateCount = candidateCount; PayloadCopies = payloadCopies;
                PayloadBytesCopied = payloadBytesCopied; FilteredRecords = filteredRecords;
                MaxObservedDecompressedChunkBytes = peakDecompressedChunkBytes;
                PeakDecompressedChunkCount = peakDecompressedChunkCount;
                PeakRetainedDecompressedBytes = peakRetainedDecompressedBytes;
                CandidatePayloadCopies = candidatePayloadCopies;
                DecompressedChunkReads = decompressedChunkReads;
            }

            public long CandidateCount { get; }
            public long PayloadCopies { get; }
            public long PayloadBytesCopied { get; }
            public long FilteredRecords { get; }
            /// <summary>Largest single decompressed History chunk observed during the query.</summary>
            public long MaxObservedDecompressedChunkBytes { get; }
            /// <summary>Compatibility alias for the historical metric name.</summary>
            public long PeakDecompressedChunkBytes => MaxObservedDecompressedChunkBytes;
            /// <summary>Maximum number of decompressed History chunks retained concurrently.</summary>
            public long PeakDecompressedChunkCount { get; }
            /// <summary>Peak bytes retained by decompressed History chunks at one time.</summary>
            public long PeakRetainedDecompressedBytes { get; }
            /// <summary>Number of candidate payload copies made before final bounded selection.</summary>
            public long CandidatePayloadCopies { get; }
            /// <summary>Number of chunk reads that performed decompression during the query.</summary>
            public long DecompressedChunkReads { get; }
        }

        /// <summary>Replay engine state.</summary>
        public enum Status
        {
            /// <summary>Actively emitting messages.</summary>
            Playing,
            /// <summary>Paused by user, not emitting.</summary>
            Paused,
            /// <summary>Messages are queued ahead of the current time but not yet due.</summary>
            Buffering,
            /// <summary>All messages have been emitted.</summary>
            Ended
        }

        public enum CorruptChunkPolicy { Skip, UseWithWarning, Throw }

        private McapReader _reader;
        private McapMetadataLookup _metadataLookup;
        private McapHistoryReader _historyReader;
        private McapSnapshotReader _snapshotReader;
        private readonly Func<string, bool, bool, bool> _shouldUseChunkRecords;
        private Stream _stream;
        private McapFileSummary _summary;
        private readonly McapReplayPendingQueue _pending = new();
        private readonly McapReplayDeferredQueue _deferredQueue = new();
        private readonly List<McapMessage> _defaultTickBuffer = new();
        private readonly List<McapMessage> _scanBoundaryCandidates = new();
        private static readonly Comparison<McapMessage> MessageComparison = CompareMessages;
        private static readonly IComparer<McapMessage> MessageComparer = Comparer<McapMessage>.Create(CompareMessages);
        private readonly IFoxgloveLogger _logger;

        // Per-chunk state
        private int _currentChunkIdx = -1;
        private ulong _currentChunkStartOffset;
        private byte[] _currentUncompressed;
        private int _currentUncompressedTail;
        private int _readOffset;
        private ulong _lastEmitTime;
        private ulong _currentTimeNs;
        private bool _disposed;
        private readonly McapReplayHardCapProbe _hardCapProbe = new McapReplayHardCapProbe();

        /// <summary>Base value for replay-generated channel IDs to avoid collisions with original IDs.</summary>
        public const ulong ReplayChannelIdBase = 0x80000000UL;
        private int _maxMessagesPerTick = 8;

        private const long DefaultMaxDeferredOwnerBytes = (long)McapReader.DefaultChunkUncompressedSizeLimit;
        private const long DefaultMaxHistorySpoolBytes = (long)McapReader.DefaultChunkUncompressedSizeLimit;
        private const int DefaultMaxDeferredMessages = 100000;
        private long _maxDeferredOwnerBytes = DefaultMaxDeferredOwnerBytes;
        private long _maxHistorySpoolBytes = DefaultMaxHistorySpoolBytes;
        private int _maxDeferredMessages = DefaultMaxDeferredMessages;

        internal McapReplayDeferredQueue DeferredQueue => _deferredQueue;

        public CorruptChunkPolicy CrcMismatchPolicy { get; set; } = CorruptChunkPolicy.Throw;
        /// <summary>Current replay engine state.</summary>
        public Status CurrentStatus { get; private set; } = Status.Paused;
        /// <summary>Counters from the most recent <see cref="Snapshot"/> call.</summary>
        public SnapshotMetrics LastSnapshotMetrics { get; private set; }
        /// <summary>Counters from the most recent <see cref="History"/> call.</summary>
        public HistoryMetrics LastHistoryMetrics { get; private set; }

        /// <summary>Maximum messages emitted per Tick (0 = unlimited); pathological files with very large same-timestamp groups may exceed this cap.</summary>
        public int MaxMessagesPerTick
        {
            get => _maxMessagesPerTick;
            set => _maxMessagesPerTick = value < 0 ? 0 : value;
        }

        /// <summary>Maximum decompressed chunk-owner bytes retained by deferred future replay messages. A non-positive value restores the default bound.</summary>
        public long MaxDeferredOwnerBytes
        {
            get => _maxDeferredOwnerBytes;
            set => _maxDeferredOwnerBytes = value > 0 ? value : DefaultMaxDeferredOwnerBytes;
        }

        /// <summary>Maximum compressed-history spool bytes retained for bounded queries. A non-positive value restores the default bound.</summary>
        public long MaxHistorySpoolBytes
        {
            get => _maxHistorySpoolBytes;
            set => _maxHistorySpoolBytes = value > 0 ? value : DefaultMaxHistorySpoolBytes;
        }

        /// <summary>Maximum number of future replay messages retained as deferred views. A non-positive value restores the default bound.</summary>
        public int MaxDeferredMessages
        {
            get => _maxDeferredMessages;
            set => _maxDeferredMessages = value > 0 ? value : DefaultMaxDeferredMessages;
        }

        /// <summary>Maximum cumulative payload bytes retained by <see cref="History"/>. Zero disables the limit.</summary>
        public long MaxHistoryPayloadBytes { get; set; } = McapSequentialReadLimits.DefaultMaxPayloadBytes;

        /// <summary>Whether a file has been loaded successfully.</summary>
        public bool IsLoaded { get; private set; }
        /// <summary>Earliest message timestamp in nanoseconds.</summary>
        public ulong StartTimeNs { get; private set; }
        /// <summary>Latest message timestamp in nanoseconds.</summary>
        public ulong EndTimeNs { get; private set; }
        /// <summary>Whether seeking is supported (requires statistics and chunk indexes).</summary>
        public bool CanSeek { get; private set; }
        /// <summary>Current replay timestamp in nanoseconds.</summary>
        public ulong CurrentTimeNs => _currentTimeNs;
        /// <summary>
        /// Number of chunk records inspected by the most recent Tick call.
        /// This diagnostic is intentionally observable so callers can verify
        /// that the per-tick scan budget, rather than only the emitted-message
        /// cap, bounds work inside a large chunk.
        /// </summary>
        public int LastTickScannedRecordCount { get; private set; }
        /// <summary>Channels defined in the loaded MCAP file.</summary>
        public IReadOnlyList<McapChannel> Channels => _summary?.Channels;
        /// <summary>Full summary of the loaded MCAP file.</summary>
        public McapFileSummary Summary => _summary;

        public McapReplayEngine()
            : this(null)
        {
        }

        public McapReplayEngine(IFoxgloveLogger logger)
        {
            _logger = logger ?? new ConsoleLogger();
            _shouldUseChunkRecords = ShouldUseChunkRecords;
        }

        /// <summary>
        /// Opens an .mcap file and reads its summary section, preparing for replay.
        /// </summary>
        public void Load(string filePath)
        {
            ThrowIfDisposed();
            ResetLoadedState(disposeStream: true);

            _stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try
            {
                _reader = new McapReader(_stream);
                _summary = _reader.ReadSummary();
                _metadataLookup = new McapMetadataLookup(_reader, _summary, cacheIndexValidation: false);
                _historyReader = new McapHistoryReader(_reader, _summary, _shouldUseChunkRecords, MessageComparison);
                _snapshotReader = new McapSnapshotReader(_reader, _summary, _shouldUseChunkRecords, MessageComparison);
                var chunkIndexes = _summary?.ChunkIndexes;
                SortChunkIndexes(chunkIndexes);
                var chunkCount = chunkIndexes?.Count ?? 0;
                CanSeek = _summary?.Statistics != null && chunkCount > 0;
                StartTimeNs = _summary.Statistics?.MessageStartTime ?? 0;
                EndTimeNs = _summary.Statistics?.MessageEndTime ?? 0;
                _currentTimeNs = StartTimeNs;
                IsLoaded = true;
                CurrentStatus = Status.Paused;
            }
            catch
            {
                ResetLoadedState(disposeStream: true);
                throw;
            }
        }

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
            _deferredQueue.Clear();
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

        /// <summary>
        /// Reads the latest message at or before <paramref name="timeNs"/> for
        /// each channel without changing the active replay cursor. Used to
        /// refresh Foxglove panels after paused seek/pause commands.
        /// </summary>
        public List<McapMessage> Snapshot(ulong timeNs, List<McapMessage> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            ThrowIfDisposed();
            result.Clear();
            LastSnapshotMetrics = default;

            if (!IsLoaded || !CanSeek || _snapshotReader == null)
                return result;

            SnapshotMetrics metrics = default;
            try
            {
                _snapshotReader.Read(StartTimeNs, EndTimeNs, timeNs, result, out metrics);
            }
            finally
            {
                LastSnapshotMetrics = metrics;
            }

            return result;
        }

        /// <summary>
        /// Reads every message in the inclusive range [<paramref name="fromTimeNs"/>,
        /// <paramref name="toTimeNs"/>] in chronological order without changing the
        /// active replay cursor. Used to rebuild Foxglove time-series panels after
        /// a seek while paused.
        /// </summary>
        public List<McapMessage> History(ulong fromTimeNs, ulong toTimeNs, List<McapMessage> result)
            => History(fromTimeNs, toTimeNs, result, maxMessages: 0);

        /// <summary>
        /// Reads messages in [fromTimeNs, toTimeNs], retaining only the latest
        /// <paramref name="maxMessages"/> when a positive cap is supplied.
        /// </summary>
        public List<McapMessage> History(ulong fromTimeNs, ulong toTimeNs, List<McapMessage> result, int maxMessages)
            => History(fromTimeNs, toTimeNs, result, maxMessages, null);

        /// <summary>Reads bounded history, optionally retaining only subscribed replay channels.</summary>
        public List<McapMessage> History(
            ulong fromTimeNs,
            ulong toTimeNs,
            List<McapMessage> result,
            int maxMessages,
            ISet<ushort> channelFilter)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            ThrowIfDisposed();
            result.Clear();

            if (!IsLoaded || !CanSeek || _historyReader == null)
            {
                LastHistoryMetrics = new HistoryMetrics(0, 0, 0, 0);
                return result;
            }

            LastHistoryMetrics = _historyReader.Read(
                StartTimeNs,
                EndTimeNs,
                fromTimeNs,
                toTimeNs,
                result,
                maxMessages,
                channelFilter,
                MaxHistoryPayloadBytes,
                MaxHistorySpoolBytes);
            return result;
        }

        /// <summary>
        /// Reads the first metadata record with the given name from the loaded
        /// MCAP summary. Intended for pre-playback guards before the replay
        /// cursor starts consuming chunk data.
        /// </summary>
        public McapMetadata FindMetadata(string name)
        {
            ThrowIfDisposed();
            return !IsLoaded || _metadataLookup == null
                ? null
                : _metadataLookup.FindMetadata(name);
        }

        /// <summary>Reads the first metadata record whose name and content match, with or without a metadata index.</summary>
        internal McapMetadata FindMetadata(Func<string, bool> nameMatches, Func<McapMetadata, bool> contentMatches)
        {
            ThrowIfDisposed();
            if (!IsLoaded || _metadataLookup == null)
                return null;

            return _metadataLookup.FindMetadata(nameMatches, contentMatches);
        }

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
            _snapshotReader = null;
            _summary = null;
            _pending.Clear();
            _deferredQueue.Clear();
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

        private ulong ClampReplayTime(ulong timeNs)
            => timeNs > EndTimeNs ? EndTimeNs : timeNs;

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(McapReplayEngine));
        }

        private static void SortChunkIndexes(List<McapChunkIndex> chunkIndexes)
            => chunkIndexes?.Sort(CompareChunkIndexes);

        private static int CompareChunkIndexes(McapChunkIndex a, McapChunkIndex b)
        {
            var cmp = a.MessageStartTime.CompareTo(b.MessageStartTime);
            if (cmp != 0) return cmp;
            cmp = a.MessageEndTime.CompareTo(b.MessageEndTime);
            if (cmp != 0) return cmp;
            return a.ChunkStartOffset.CompareTo(b.ChunkStartOffset);
        }
    }
}
