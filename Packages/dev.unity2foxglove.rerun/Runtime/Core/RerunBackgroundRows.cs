// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Encodes slow rows such as camera images outside the main thread.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Runs the rows of one publisher one after another on a background thread. A row is open from the start of its
    /// capture until it is written; with <see cref="Limit"/> open rows the next one is skipped.
    /// </summary>
    internal sealed class RerunBackgroundRows
    {
        internal const int Limit = 3;

        private readonly object _gate = new object();
        private readonly Queue<Action> _ready = new Queue<Action>();
        private readonly Action<Exception> _onError;
        private bool _working;
        private int _open;
        private long _skipped;

        internal RerunBackgroundRows(Action<Exception> onError)
        {
            _onError = onError ?? throw new ArgumentNullException(nameof(onError));
        }

        internal long Skipped => Interlocked.Read(ref _skipped);

        internal int Open
        {
            get
            {
                lock (_gate)
                    return _open;
            }
        }

        /// <summary>Opens a row. Every opened row needs one call of <see cref="Run"/> or <see cref="Cancel"/>.</summary>
        internal bool TryBegin()
        {
            lock (_gate)
            {
                if (_open < Limit)
                {
                    _open++;
                    return true;
                }
            }
            Interlocked.Increment(ref _skipped);
            return false;
        }

        /// <summary>Gives up an opened row whose data could not be captured. It counts as skipped.</summary>
        internal void Cancel()
        {
            Interlocked.Increment(ref _skipped);
            Close();
        }

        private void Close()
        {
            lock (_gate)
            {
                _open--;
                Monitor.PulseAll(_gate);
            }
        }

        internal void Run(Action encodeAndWrite)
        {
            lock (_gate)
            {
                _ready.Enqueue(encodeAndWrite);
                if (_working) return;
                _working = true;
            }
            ThreadPool.QueueUserWorkItem(_ => Work());
        }

        internal bool WaitForAll(int timeoutMilliseconds)
        {
            var clock = Stopwatch.StartNew();
            lock (_gate)
            {
                while (_open > 0)
                {
                    var left = timeoutMilliseconds - clock.ElapsedMilliseconds;
                    if (left <= 0) return false;
                    Monitor.Wait(_gate, (int)left);
                }
                return true;
            }
        }

        private void Work()
        {
            while (true)
            {
                Action row;
                lock (_gate)
                {
                    if (_ready.Count == 0)
                    {
                        _working = false;
                        return;
                    }
                    row = _ready.Dequeue();
                }

                try
                {
                    row();
                }
                catch (Exception error)
                {
                    _onError(error);
                }
                finally
                {
                    Close();
                }
            }
        }
    }
}
