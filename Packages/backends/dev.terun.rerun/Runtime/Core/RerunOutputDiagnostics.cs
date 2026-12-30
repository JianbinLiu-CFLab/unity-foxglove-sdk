// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Reports observable headless Rerun output state and loss counters.

namespace Unity.RerunSDK.Core
{
    public readonly struct RerunOutputDiagnostics
    {
        public RerunOutputDiagnostics(
            long queued,
            long written,
            long dropped,
            long faulted,
            int queueDepth,
            long queueBytes,
            bool isRunning,
            bool stopTimedOut,
            string lastError)
            : this(
                queued,
                written,
                dropped,
                faulted,
                queueDepth,
                queueBytes,
                isRunning,
                stopTimedOut,
                lastError,
                encodingFaulted: 0,
                lastEncodingError: string.Empty)
        {
        }

        public RerunOutputDiagnostics(
            long queued,
            long written,
            long dropped,
            long faulted,
            int queueDepth,
            long queueBytes,
            bool isRunning,
            bool stopTimedOut,
            string lastError,
            long encodingFaulted,
            string lastEncodingError)
        {
            Queued = queued;
            Written = written;
            Dropped = dropped;
            Faulted = faulted;
            QueueDepth = queueDepth;
            QueueBytes = queueBytes;
            IsRunning = isRunning;
            StopTimedOut = stopTimedOut;
            LastError = lastError ?? string.Empty;
            EncodingFaulted = encodingFaulted;
            LastEncodingError = lastEncodingError ?? string.Empty;
        }

        public long Queued { get; }
        public long Written { get; }
        public long Dropped { get; }
        public long Faulted { get; }
        public long EncodingFaulted { get; }
        public int QueueDepth { get; }
        public long QueueBytes { get; }
        public bool IsRunning { get; }
        public bool StopTimedOut { get; }
        public string LastError { get; }
        public string LastEncodingError { get; }
        public bool IsFaulted => Faulted != 0 || StopTimedOut;
    }
}
