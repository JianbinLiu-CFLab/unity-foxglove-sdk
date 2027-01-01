// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Extracted from TerunRos2SubscriptionHub.cs (ITerunRos2SubscriptionHostedCleanup, ITerunRos2DeferredCleanupStatus, TerunRos2HostCleanupQueue).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.Profiling;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal interface ITerunRos2SubscriptionHostedCleanup
    {
        bool CleanupComplete { get; }
        void Stop();
    }

    internal interface ITerunRos2DeferredCleanupStatus
    {
        bool CleanupComplete { get; }
    }

    internal sealed class TerunRos2HostCleanupQueue
    {
        private readonly int _hostThreadId;
        private readonly SynchronizationContext _hostContext;
        private readonly Action<Exception> _reportFailure;
        private readonly ConcurrentQueue<Action> _pending =
            new ConcurrentQueue<Action>();
        private int _hostDrainPosted;

        internal TerunRos2HostCleanupQueue(int hostThreadId)
            : this(hostThreadId, SynchronizationContext.Current, null)
        {
        }

        internal TerunRos2HostCleanupQueue(
            int hostThreadId,
            SynchronizationContext hostContext,
            Action<Exception> reportFailure)
        {
            if (hostThreadId <= 0)
                throw new ArgumentOutOfRangeException(nameof(hostThreadId));
            _hostThreadId = hostThreadId;
            _hostContext = hostContext;
            _reportFailure = reportFailure;
        }

        internal void Dispatch(Action cleanup)
        {
            if (cleanup == null)
                throw new ArgumentNullException(nameof(cleanup));
            if (Thread.CurrentThread.ManagedThreadId == _hostThreadId)
            {
                cleanup();
                return;
            }
            _pending.Enqueue(cleanup);
            ScheduleHostDrain();
        }

        internal int Drain(Action<Exception> reportFailure)
        {
            if (Thread.CurrentThread.ManagedThreadId != _hostThreadId)
            {
                throw new InvalidOperationException(
                    "Deferred ROS2 stream cleanup must drain on the Unity host thread.");
            }

            var drained = 0;
            ExceptionDispatchInfo fatal = null;
            while (_pending.TryDequeue(out var cleanup))
            {
                drained++;
                try
                {
                    cleanup();
                }
                catch (Exception exception) when (
                    TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                {
                    try
                    {
                        reportFailure?.Invoke(exception);
                    }
                    catch (Exception reportException) when (
                        TerunRos2NativeExceptionPolicy.IsRecoverable(reportException))
                    {
                        // Diagnostics cannot interrupt remaining cleanup.
                    }
                    catch (Exception reportException)
                    {
                        fatal ??= ExceptionDispatchInfo.Capture(reportException);
                    }
                }
                catch (Exception exception)
                {
                    fatal ??= ExceptionDispatchInfo.Capture(exception);
                }
            }
            fatal?.Throw();
            return drained;
        }

        internal bool DrainUntil(
            Func<bool> cleanupComplete,
            TimeSpan timeout,
            Action<Exception> reportFailure)
        {
            if (cleanupComplete == null)
                throw new ArgumentNullException(nameof(cleanupComplete));
            if (timeout < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout));

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                Drain(reportFailure);
                if (cleanupComplete())
                    return true;
                if (stopwatch.Elapsed >= timeout)
                {
                    Drain(reportFailure);
                    return cleanupComplete();
                }
                Thread.Sleep(1);
            }
        }

        private void ScheduleHostDrain()
        {
            if (_hostContext == null
                || Interlocked.CompareExchange(ref _hostDrainPosted, 1, 0) != 0)
            {
                return;
            }

            try
            {
                _hostContext.Post(_ => DrainFromHostContext(), null);
            }
            catch (Exception exception)
            {
                Interlocked.Exchange(ref _hostDrainPosted, 0);
                ReportFailure(exception);
            }
        }

        private void DrainFromHostContext()
        {
            Interlocked.Exchange(ref _hostDrainPosted, 0);
            try
            {
                Drain(_reportFailure);
            }
            catch (Exception exception)
            {
                ReportFailure(exception);
            }
            if (!_pending.IsEmpty)
                ScheduleHostDrain();
        }

        private void ReportFailure(Exception exception)
        {
            try
            {
                _reportFailure?.Invoke(exception);
            }
            catch (Exception)
            {
                // A diagnostic callback cannot strand remaining cleanup.
            }
        }
    }
}
#endif
