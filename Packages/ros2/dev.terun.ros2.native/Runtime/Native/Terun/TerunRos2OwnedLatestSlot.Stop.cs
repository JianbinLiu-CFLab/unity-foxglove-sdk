// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Stop draining, failure selection, and guarded cleanup helpers for TerunRos2OwnedLatestSlot.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    public sealed partial class TerunRos2OwnedLatestSlot<T>
        where T : class
    {
        public void Stop(Func<T, bool> clearIfOwned)
        {
            var reentrant = IsCurrentOperation()
                            || Volatile.Read(ref _drainOwnerThreadId) == Environment.CurrentManagedThreadId;
            BeginStop(clearIfOwned);
            if (reentrant)
                return;

            CompleteStopSynchronously();
        }

        /// <summary>
        /// Closes producer/consumer admission without draining ownership. This
        /// permits a transport owner to detach callbacks before synchronous
        /// cleanup while guaranteeing that late callbacks cannot enqueue.
        /// </summary>
        public void BeginStop(Func<T, bool> clearIfOwned)
        {
            if (clearIfOwned == null)
                throw new ArgumentNullException(nameof(clearIfOwned));
            RequestStopCore(clearIfOwned);
        }

        private void RequestStopCore(Func<T, bool> clearIfOwned)
        {
            var spinner = new SpinWait();
            while (true)
            {
                var state = Volatile.Read(ref _stopState);
                if (state == StopStateRunning
                    && Interlocked.CompareExchange(
                        ref _stopState,
                        StopStateInitializing,
                        StopStateRunning) == StopStateRunning)
                {
                    Volatile.Write(ref _stopClearIfOwned, clearIfOwned);
                    Volatile.Write(ref _stopState, StopStateRequested);
                    return;
                }

                if (state == StopStateInitializing)
                {
                    spinner.SpinOnce();
                    continue;
                }

                if (state != StopStateRunning)
                    return;
            }
        }

        private void CompleteStopSynchronously()
        {
            var spinner = new SpinWait();
            while (true)
            {
                var state = Volatile.Read(ref _stopState);
                if (state == StopStateInitializing)
                {
                    spinner.SpinOnce();
                    continue;
                }

                if (state == StopStateRequested
                    && Interlocked.CompareExchange(
                        ref _stopState,
                        StopStateDraining,
                        StopStateRequested) == StopStateRequested)
                {
                    DrainAsOwner();
                    return;
                }

                if (state == StopStateStopped)
                    return;

                if (state == StopStateDraining)
                {
                    if (Volatile.Read(ref _drainOwnerThreadId) == Environment.CurrentManagedThreadId)
                        return;
                    spinner.SpinOnce();
                }
            }
        }

        private void TryCompleteDeferredStop()
        {
            if (Volatile.Read(ref _activePublishers) != 0
                || Volatile.Read(ref _activeAppliers) != 0)
                return;

            if (Interlocked.CompareExchange(
                    ref _stopState,
                    StopStateDraining,
                    StopStateRequested) == StopStateRequested)
                DrainAsOwner();
        }

        private void DrainAsOwner()
        {
            Volatile.Write(ref _drainOwnerThreadId, Environment.CurrentManagedThreadId);

            Exception firstFailure = null;
            var spinner = new SpinWait();
            var deadline = Stopwatch.GetTimestamp()
                           + (long)(Stopwatch.Frequency * 1.0);
            while (Volatile.Read(ref _activePublishers) != 0
                   || Volatile.Read(ref _activeAppliers) != 0)
            {
                if (Stopwatch.GetTimestamp() >= deadline)
                {
                    Volatile.Write(ref _drainOwnerThreadId, 0);
                    Interlocked.CompareExchange(
                        ref _stopState,
                        StopStateRequested,
                        StopStateDraining);
                    return;
                }
                spinner.SpinOnce();
            }

            try
            {
                var pending = Interlocked.Exchange(ref _pending, null);
                var applied = Interlocked.Exchange(ref _applied, null);
                var clearIfOwned = Volatile.Read(ref _stopClearIfOwned);
                if (applied != null)
                    CaptureCleanupFailure(ref firstFailure, () => clearIfOwned(applied));
                if (pending != null)
                    CaptureCleanupFailure(ref firstFailure, () => _dispose(pending));
                if (applied != null && !ReferenceEquals(applied, pending))
                    CaptureCleanupFailure(ref firstFailure, () => _dispose(applied));
            }
            finally
            {
                Volatile.Write(ref _stopClearIfOwned, null);
                Volatile.Write(ref _drainOwnerThreadId, 0);
                Volatile.Write(ref _stopState, StopStateStopped);
            }

            if (firstFailure != null)
                ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        private static void CaptureCleanupFailure(ref Exception firstFailure, Action cleanup)
        {
            try
            {
                cleanup();
            }
            catch (Exception exception)
            {
                if (ReplacesFailure(firstFailure, exception))
                    firstFailure = exception;
            }
        }

        private static bool ReplacesFailure(Exception current, Exception candidate)
            => current == null
               || (TerunRos2NativeExceptionPolicy.IsRecoverable(current)
                   && !TerunRos2NativeExceptionPolicy.IsRecoverable(candidate));

        private void TryDispose(T owned)
        {
            try
            {
                _dispose(owned);
            }
            catch (Exception exception)
            {
                // Fatal runtime failures must remain supervisory signals;
                // only recoverable cleanup faults stay best-effort.
                if (!TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                    ExceptionDispatchInfo.Capture(exception).Throw();
            }
        }

        private static void TryClear(Func<T, bool> clearIfOwned, T owned)
        {
            try
            {
                clearIfOwned(owned);
            }
            catch (Exception exception)
            {
                // Fatal runtime failures must escape instead of being erased
                // by a best-effort ownership clear.
                if (!TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                    ExceptionDispatchInfo.Capture(exception).Throw();
            }
        }
    }
}
#endif
