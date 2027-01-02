// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Common sink interface and non-blocking bounded single-consumer queue for backend isolation.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Terun.Recorder
{
    /// <summary>Independent output backend contract managed by <see cref="RecorderHost"/>.</summary>
    public interface IRecorderOutputSink : IDisposable
    {
        string Name { get; }
        bool Enabled { get; }
        void Start();
        bool Enqueue(RecorderSample sample);
        void Stop(int timeoutMilliseconds);
        RecorderBackendStats GetStatsSnapshot();
    }

    /// <summary>
    /// Provides an isolated bounded queue and worker thread per backend so a slow or failing
    /// output cannot stall or corrupt any other enabled output.
    /// </summary>
    public abstract class QueuedRecorderSink : IRecorderOutputSink
    {
        private readonly int _maxQueueMessages;
        private readonly Action<string, Exception> _onFatalFault;
        private readonly ConcurrentQueue<RecorderSample> _queue = new ConcurrentQueue<RecorderSample>();
        private readonly ManualResetEventSlim _signal = new ManualResetEventSlim(false);
        private readonly object _lifecycleGate = new object();
        private readonly object _signalGate = new object();

        private Task _worker;
        private volatile bool _accepting;
        private volatile bool _running;
        private volatile bool _stopRequested;
        private volatile bool _stopTimedOut;
        private volatile bool _faulted;
        private bool _signalDisposed;
        private int _finalized;
        private int _queuedDepth;
        private long _queuedTotal;
        private long _writtenTotal;
        private long _droppedTotal;
        private long _errorsTotal;
        private long _filesCompleted;
        private string _activeFilePath;
        private string _lastError = string.Empty;

        protected QueuedRecorderSink(
            string name,
            int maxQueueMessages,
            Action<string, Exception> onFatalFault)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            _maxQueueMessages = Math.Max(1, maxQueueMessages);
            _onFatalFault = onFatalFault;
        }

        public string Name { get; }
        public bool Enabled => true;
        protected bool IsStopRequested => _stopRequested;
        protected bool IsFaulted => _faulted;

        public void Start()
        {
            lock (_lifecycleGate)
            {
                if (_worker != null || _stopRequested)
                    return;

                OnStarting();
                lock (_signalGate)
                {
                    if (_stopRequested || _signalDisposed)
                        return;
                    _accepting = true;
                    _running = true;
                }

                _worker = Task.Factory.StartNew(
                    WorkerLoop,
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default);
            }
        }

        public bool Enqueue(RecorderSample sample)
        {
            if (sample == null || !_accepting || _faulted)
            {
                Interlocked.Increment(ref _droppedTotal);
                return false;
            }

            if (Interlocked.Increment(ref _queuedDepth) > _maxQueueMessages)
            {
                Interlocked.Decrement(ref _queuedDepth);
                Interlocked.Increment(ref _droppedTotal);
                return false;
            }

            lock (_signalGate)
            {
                if (!_accepting || _faulted || _signalDisposed)
                {
                    Interlocked.Decrement(ref _queuedDepth);
                    Interlocked.Increment(ref _droppedTotal);
                    return false;
                }

                _queue.Enqueue(sample);
                Interlocked.Increment(ref _queuedTotal);
                _signal.Set();
                return true;
            }
        }

        public void Stop(int timeoutMilliseconds)
        {
            Task worker;
            lock (_lifecycleGate)
            {
                lock (_signalGate)
                {
                    _stopRequested = true;
                    _accepting = false;
                    if (!_signalDisposed)
                        _signal.Set();
                }

                worker = _worker;
            }

            if (worker != null)
            {
                if (worker.IsCompleted || _stopTimedOut)
                    return;

                // All concurrent Stop() callers wait on the same worker task until
                // WorkerLoop's finally block completes OnStopping() on the worker thread.
                var completed = worker.Wait(Math.Max(1, timeoutMilliseconds));
                if (!completed && !_stopTimedOut)
                {
                    _stopTimedOut = true;
                    RecordError(new TimeoutException($"{Name} worker did not drain within {timeoutMilliseconds}ms."), isFatal: IsStopTimeoutFatal);
                }
            }
            else
            {
                FinalizeSinkOnce();
            }
        }

        public void Dispose() => Stop(5_000);

        public virtual RecorderBackendStats GetStatsSnapshot()
            => new RecorderBackendStats
            {
                Name = Name,
                Enabled = true,
                IsRunning = _running,
                IsFaulted = _faulted,
                Queued = Interlocked.Read(ref _queuedTotal),
                Written = Interlocked.Read(ref _writtenTotal),
                Dropped = Interlocked.Read(ref _droppedTotal),
                Errors = Interlocked.Read(ref _errorsTotal),
                FilesCompleted = Interlocked.Read(ref _filesCompleted),
                ActiveFilePath = Volatile.Read(ref _activeFilePath),
                LastError = Volatile.Read(ref _lastError),
            };

        protected void IncrementWritten() => Interlocked.Increment(ref _writtenTotal);
        protected void IncrementDropped() => Interlocked.Increment(ref _droppedTotal);
        protected void IncrementFilesCompleted() => Interlocked.Increment(ref _filesCompleted);
        protected void SetActiveFilePath(string path) => Volatile.Write(ref _activeFilePath, path);

        protected void RecordError(Exception ex, bool isFatal)
        {
            Interlocked.Increment(ref _errorsTotal);
            Volatile.Write(ref _lastError, ex?.Message ?? "Unknown error.");
            if (isFatal)
            {
                lock (_signalGate)
                {
                    _faulted = true;
                    _accepting = false;
                }
                _onFatalFault?.Invoke(Name, ex);
            }
        }

        protected virtual void OnStarting() { }
        protected virtual void OnStopping() { }
        protected virtual void OnIdle() { }
        protected abstract void WriteSample(RecorderSample sample);

        private void WorkerLoop()
        {
            try
            {
                while (true)
                {
                    if (_queue.TryDequeue(out var sample))
                    {
                        Interlocked.Decrement(ref _queuedDepth);
                        if (_faulted)
                        {
                            Interlocked.Increment(ref _droppedTotal);
                            continue;
                        }

                        try
                        {
                            WriteSample(sample);
                        }
                        catch (Exception ex)
                        {
                            RecordError(ex, isFatal: IsFatalError(ex));
                        }
                        continue;
                    }

                    if (_stopRequested)
                        break;

                    try
                    {
                        OnIdle();
                    }
                    catch (Exception ex)
                    {
                        RecordError(ex, isFatal: IsFatalError(ex));
                    }

                    _signal.Wait(50);
                    lock (_signalGate)
                    {
                        if (!_signalDisposed && !_stopRequested && _queue.IsEmpty)
                            _signal.Reset();
                    }
                }
            }
            catch (Exception ex)
            {
                RecordError(ex, isFatal: IsFatalError(ex));
            }
            finally
            {
                FinalizeSinkOnce();
            }
        }

        protected virtual bool IsFatalError(Exception ex) => false;
        protected virtual bool IsStopTimeoutFatal => false;

        private void FinalizeSinkOnce()
        {
            if (Interlocked.Exchange(ref _finalized, 1) != 0)
                return;

            try
            {
                OnStopping();
            }
            catch (Exception ex)
            {
                RecordError(ex, isFatal: IsFatalError(ex));
            }
            finally
            {
                lock (_signalGate)
                {
                    _accepting = false;
                    _running = false;
                    DrainRemainingAsDropped();
                    if (!_signalDisposed)
                    {
                        _signalDisposed = true;
                        _signal.Dispose();
                    }
                }
            }
        }

        private void DrainRemainingAsDropped()
        {
            while (_queue.TryDequeue(out _))
            {
                Interlocked.Decrement(ref _queuedDepth);
                Interlocked.Increment(ref _droppedTotal);
            }
        }
    }
}
