// Copyright 2019-2026 ROS2 For Unity contributors.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ROS2
{

internal sealed class ROS2ExecutorSnapshot
{
    internal readonly Action[] Actions;
    internal readonly List<INode> Nodes;

    internal ROS2ExecutorSnapshot(Action[] actions, List<INode> nodes)
    {
        Actions = actions;
        Nodes = nodes;
    }
}

/// <summary>
/// Owns the common executor thread, snapshot execution, spin gate, and bounded stop contract.
/// </summary>
internal sealed class ROS2ExecutorLifecycle : IDisposable
{
    private static readonly TimeSpan ExecutorJoinTimeout = TimeSpan.FromSeconds(2);
    private readonly object lifecycleMutex = new object();
    private readonly object spinGate = new object();
    private readonly object spinWaitLock = new object();
    private readonly Func<ROS2ExecutorSnapshot> captureSnapshot;
    private readonly Action snapshotFinished;
    private readonly Action stopped;
    private readonly Action<Exception> reportException;
    private readonly int lifecycleOwnerThreadId;
    private readonly int interval;
    private readonly double spinTimeout;
    private long spinGeneration;
    private long waitGeneration = -1;
    private long waitDeadlineTicks;
    private Thread executorThread;
    private volatile bool quitting;
    private bool running;
    private bool disposed;

    internal ROS2ExecutorLifecycle(
        Func<ROS2ExecutorSnapshot> captureSnapshot,
        Action snapshotFinished,
        Action stopped,
        Action<Exception> reportException,
        int interval,
        double spinTimeout)
    {
        this.captureSnapshot = captureSnapshot;
        this.snapshotFinished = snapshotFinished;
        this.stopped = stopped;
        this.reportException = reportException;
        this.interval = interval;
        this.spinTimeout = spinTimeout;
        lifecycleOwnerThreadId = Environment.CurrentManagedThreadId;
    }

    internal object SpinGate => spinGate;

    /// <summary>
    /// Returns the remaining shared wait budget for the current executor spin, initializing a new deadline on the
    /// first wait of that spin. Reading the sequence number under <see cref="spinWaitLock"/> prevents stale reads
    /// across spin transitions, and concurrent callers share one deadline instead of each waiting the full timeout.
    /// </summary>
    internal TimeSpan GetRemainingSpinGateWait(TimeSpan timeout)
    {
        lock (spinWaitLock)
        {
            long generation = Interlocked.Read(ref spinGeneration);
            long now = Stopwatch.GetTimestamp();
            if (generation > waitGeneration)
            {
                waitGeneration = generation;
                waitDeadlineTicks = now + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
                return timeout;
            }

            long remainingTicks = waitDeadlineTicks - now;
            if (remainingTicks <= 0)
            {
                return TimeSpan.Zero;
            }

            return TimeSpan.FromSeconds((double)remainingTicks / Stopwatch.Frequency);
        }
    }

    internal bool IsExecutorThread =>
        ReferenceEquals(Volatile.Read(ref executorThread), Thread.CurrentThread);

    internal bool IsLifecycleOwnerThread =>
        Environment.CurrentManagedThreadId == lifecycleOwnerThreadId && !IsExecutorThread;

    internal bool IsRunning
    {
        get
        {
            lock (lifecycleMutex)
            {
                return running;
            }
        }
    }

    internal void Start()
    {
        if (Environment.CurrentManagedThreadId != lifecycleOwnerThreadId)
        {
            throw new InvalidOperationException(
                "Executor lifecycle start must run on its lifecycle owner thread.");
        }

        Thread threadToStart;
        lock (lifecycleMutex)
        {
            if (disposed || running)
            {
                return;
            }

            quitting = false;
            threadToStart = new Thread(Run);
            threadToStart.IsBackground = true;
            executorThread = threadToStart;
            running = true;
        }

        try
        {
            threadToStart.Start();
        }
        catch
        {
            lock (lifecycleMutex)
            {
                if (ReferenceEquals(executorThread, threadToStart))
                {
                    executorThread = null;
                    running = false;
                    quitting = false;
                }
            }
            throw;
        }
    }

    internal bool Stop()
    {
        Thread threadToJoin;
        lock (lifecycleMutex)
        {
            quitting = true;
            threadToJoin = executorThread;
        }

        if (threadToJoin == null)
        {
            lock (lifecycleMutex)
            {
                running = false;
            }
            return true;
        }

        if (ReferenceEquals(threadToJoin, Thread.CurrentThread))
        {
            return false;
        }

        if (!threadToJoin.Join(ExecutorJoinTimeout))
        {
            return false;
        }

        lock (lifecycleMutex)
        {
            if (ReferenceEquals(executorThread, threadToJoin))
            {
                executorThread = null;
                running = false;
            }
        }
        return true;
    }

    internal bool DisposeLifecycle()
    {
        if (!Stop())
        {
            return false;
        }

        lock (lifecycleMutex)
        {
            disposed = true;
        }
        return true;
    }

    public void Dispose()
    {
        DisposeLifecycle();
    }

    private void Run()
    {
        try
        {
            while (!quitting)
            {
                ROS2ExecutorSnapshot snapshot = null;
                try
                {
                    snapshot = captureSnapshot();
                }
                catch (Exception exception)
                {
                    reportException(exception);
                }

                if (snapshot != null)
                {
                    ExecuteSnapshot(snapshot);
                }
                Thread.Sleep(interval);
            }
        }
        finally
        {
            lock (lifecycleMutex)
            {
                if (ReferenceEquals(executorThread, Thread.CurrentThread))
                {
                    running = false;
                }
            }
            stopped();
        }
    }

    private void ExecuteSnapshot(ROS2ExecutorSnapshot snapshot)
    {
        try
        {
            foreach (Action action in snapshot.Actions)
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    reportException(exception);
                }
            }

            if (snapshot.Nodes.Count == 0)
            {
                return;
            }

            try
            {
                // Advance before waiting on spinGate so callers blocked on a previous spin timeout see the new spin.
                Interlocked.Increment(ref spinGeneration);
                lock (spinGate)
                {
                    Ros2cs.SpinOnce(snapshot.Nodes, spinTimeout);
                }
            }
            catch (Exception exception)
            {
                if (!quitting)
                {
                    reportException(exception);
                }
            }
        }
        finally
        {
            snapshotFinished();
        }
    }
}

}  // namespace ROS2
