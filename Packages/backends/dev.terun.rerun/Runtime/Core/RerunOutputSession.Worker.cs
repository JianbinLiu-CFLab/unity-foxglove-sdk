// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Writes the queue of a session to the recording. Small rows of one entity are written together.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.Core
{
    public sealed partial class RerunOutputSession
    {
        private readonly RerunRowMerger _merger;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private bool _flushRequested;
        private int _mergingRows;
        private long _mergingBytes;
        private int _rowsInWrite;

        /// <summary>
        /// Writes the queue to the file until the session stops.
        /// </summary>
        /// <remarks>
        /// The loop stays in its own method: when a loop is the first statement of a try block, IL2CPP runs the
        /// finally block on every pass, and the file would be closed after one row.
        /// </remarks>
        private void WorkerLoop()
        {
            try
            {
                WriteQueuedMessages();
            }
            finally
            {
                FinalizeOwnedResources();
            }
        }

        private void WriteQueuedMessages()
        {
            while (true)
            {
                QueuedMessage item;
                bool hasItem, writeAll;
                lock (_queueGate)
                {
                    if (_abortDrain)
                    {
                        DrainAbandonedQueueLocked();
                        return;
                    }

                    hasItem = _queue.TryDequeue(out item);
                    if (hasItem) TakeLocked(item);
                    else if (!_accepting && _mergingRows == 0) return;

                    writeAll = MergingRowsFillTheQueue || (!hasItem && (_flushRequested || !_accepting));
                    if (!hasItem)
                    {
                        _flushRequested = false;
                        if (!writeAll) _signal.Reset();
                    }
                }

                try
                {
                    if (hasItem) Handle(item.Message);
                    if (writeAll) _merger.WriteAll();
                    else _merger.WriteDue(_clock.ElapsedMilliseconds);
                }
                catch (Exception exception)
                {
                    FailFile(exception);
                    return;
                }

                if (!hasItem && !writeAll) _signal.Wait(50);
            }
        }

        /// <summary>Rows that only wait for their neighbours must not cause drops.</summary>
        private bool MergingRowsFillTheQueue
            => _mergingRows >= Math.Max(1, _options.MaximumQueueMessages / 2)
                || _mergingBytes > _options.MaximumQueueBytes / 2;

        private void TakeLocked(QueuedMessage item)
        {
            _queueBytes -= item.Bytes;
            if (item.Message.Row == null)
            {
                _rowsInWrite = 1;
                return;
            }
            _mergingRows++;
            _mergingBytes += item.Bytes;
        }

        private void Handle(EncodedRerunMessage message)
        {
            if (message.Row != null) _merger.Add(message.Row, _clock.ElapsedMilliseconds);
            else WriteChunk(message);
        }

        private void WriteRows(IReadOnlyList<RerunRow> rows)
        {
            lock (_queueGate)
            {
                // After a timeout these rows are dropped together with the queue.
                if (_abortDrain) return;
                _rowsInWrite = rows.Count;
                _mergingRows -= rows.Count;
                foreach (var row in rows) _mergingBytes -= row.Bytes;
            }
            WriteChunk(_encoder.EncodeRows(rows));
            foreach (var row in rows) row.Columns.Dispose();
        }

        private void WriteChunk(EncodedRerunMessage chunk)
        {
            (_backend ?? throw new InvalidOperationException("Rerun output backend is not initialized.")).Write(chunk);
            lock (_queueGate)
            {
                Interlocked.Add(ref _written, _rowsInWrite);
                _rowsInWrite = 0;
            }
        }

        private void DrainAbandonedQueueLocked()
        {
            _merger.Clear();
            while (_queue.TryDequeue(out _)) Interlocked.Increment(ref _dropped);
            Interlocked.Add(ref _dropped, _mergingRows + _rowsInWrite);
            _queueBytes = 0;
            _mergingBytes = 0;
            _mergingRows = 0;
            _rowsInWrite = 0;
        }

        private readonly struct QueuedMessage
        {
            public QueuedMessage(EncodedRerunMessage message, long bytes)
            {
                Message = message;
                Bytes = bytes;
            }

            public EncodedRerunMessage Message { get; }
            public long Bytes { get; }
        }
    }
}
