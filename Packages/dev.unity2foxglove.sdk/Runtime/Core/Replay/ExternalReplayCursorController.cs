// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Replay
// Purpose: Coalesces optional external replay cursor requests for main-thread drain.

using System;
using System.Threading;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>Result of accepting or rejecting an external replay cursor request.</summary>
    public enum ExternalReplayCursorEnqueueResult
    {
        /// <summary>The request was accepted and queued for the next runtime tick.</summary>
        Accepted,

        /// <summary>The cursor bridge is disabled.</summary>
        Disabled,

        /// <summary>Replay is not currently available.</summary>
        ReplayUnavailable,

        /// <summary>The request repeats the latest accepted cursor value.</summary>
        Duplicate,

        /// <summary>The endpoint generation that owned the request has been retired.</summary>
        StaleGeneration
    }

    /// <summary>
    /// Thread-safe queue for Foxglove-extension cursor updates. Network code
    /// enqueues requests here; <see cref="TickCoordinator"/> drains only the
    /// latest request on the runtime owner thread.
    /// </summary>
    public sealed class ExternalReplayCursorController
    {
        private readonly object _gate = new object();
        private int _enabled;
        private int _hasPendingFast;
        private bool _hasPending;
        private bool _hasLastAccepted;
        private ulong _lastAcceptedNs;
        private ReplayCursorGenerationLease _lastAcceptedLease;
        private ReplayCursorRequest _pending;
        private ExternalReplayCursorReceipt _pendingReceipt;

        /// <summary>Whether the optional cursor bridge should accept requests.</summary>
        public bool Enabled
        {
            get => Volatile.Read(ref _enabled) != 0;
            set => UpdateEnabled(value);
        }

        internal ExternalReplayCursorReceipt UpdateEnabled(bool enabled)
        {
            lock (_gate)
            {
                Volatile.Write(ref _enabled, enabled ? 1 : 0);
                if (enabled)
                    return null;

                var discarded = _pendingReceipt;
                ClearNoLock();
                return discarded;
            }
        }

        /// <summary>Queue a cursor request after disabled, replay, duplicate, and range checks.</summary>
        public ExternalReplayCursorEnqueueResult TryEnqueue(
            ReplayCursorRequest request,
            bool replayEnabled,
            ulong startNs,
            ulong endNs,
            out string message)
            => TryEnqueue(request, replayEnabled, startNs, endNs, null, out message, out _);

        internal ExternalReplayCursorEnqueueResult TryEnqueue(
            ReplayCursorRequest request,
            bool replayEnabled,
            ulong startNs,
            ulong endNs,
            Func<ReplayCursorRequest, ExternalReplayCursorReceipt> acceptReceipt,
            out string message,
            out ExternalReplayCursorReceipt replacedReceipt)
        {
            var lease = request.GenerationLease;
            if (lease == null)
                return TryEnqueueCore(request, replayEnabled, startNs, endNs, null, out message, out replacedReceipt);

            var result = ExternalReplayCursorEnqueueResult.StaleGeneration;
            string localMessage = null;
            ExternalReplayCursorReceipt localReplaced = null;
            if (!lease.TryExecuteIfActive(() =>
                result = TryEnqueueCore(request, replayEnabled, startNs, endNs, acceptReceipt, out localMessage, out localReplaced)))
            {
                message = "Stale replay cursor endpoint generation.";
                replacedReceipt = null;
                return ExternalReplayCursorEnqueueResult.StaleGeneration;
            }

            message = localMessage;
            replacedReceipt = localReplaced;
            return result;
        }

        private ExternalReplayCursorEnqueueResult TryEnqueueCore(
            ReplayCursorRequest request,
            bool replayEnabled,
            ulong startNs,
            ulong endNs,
            Func<ReplayCursorRequest, ExternalReplayCursorReceipt> acceptReceipt,
            out string message,
            out ExternalReplayCursorReceipt replacedReceipt)
        {
            lock (_gate)
            {
                replacedReceipt = null;
                if (Volatile.Read(ref _enabled) == 0)
                {
                    message = "External replay cursor bridge is disabled.";
                    return ExternalReplayCursorEnqueueResult.Disabled;
                }

                if (!replayEnabled || endNs < startNs)
                {
                    message = "Replay is not available for external cursor control.";
                    return ExternalReplayCursorEnqueueResult.ReplayUnavailable;
                }

                var clampedTimeNs = Clamp(request.TimeNs, startNs, endNs);
                // An explicit seek is a restoration command, not a duplicate
                // advance. It must be accepted even when its timestamp equals
                // the last accepted cursor so a rebuilt scene can be replayed.
                if (_hasLastAccepted &&
                    ReferenceEquals(_lastAcceptedLease, request.GenerationLease) &&
                    _lastAcceptedNs == clampedTimeNs &&
                    !request.DidSeek)
                {
                    message = "Duplicate cursor ignored.";
                    return ExternalReplayCursorEnqueueResult.Duplicate;
                }

                var clampedRequest = request.WithTimeNs(clampedTimeNs);
                replacedReceipt = _pendingReceipt;
                _pendingReceipt = acceptReceipt?.Invoke(clampedRequest);
                _pending = clampedRequest;
                _hasPending = true;
                Volatile.Write(ref _hasPendingFast, 1);
                _hasLastAccepted = true;
                _lastAcceptedNs = clampedTimeNs;
                _lastAcceptedLease = request.GenerationLease;
                message = "Cursor accepted.";
                return ExternalReplayCursorEnqueueResult.Accepted;
            }
        }

        /// <summary>Drain the latest pending cursor request, dropping older coalesced values.</summary>
        public bool TryDrainLatest(out ReplayCursorRequest request)
        {
            if (Volatile.Read(ref _hasPendingFast) == 0)
            {
                request = default;
                return false;
            }

            lock (_gate)
            {
                if (!_hasPending)
                {
                    request = default;
                    return false;
                }

                request = _pending;
                _pending = default;
                _pendingReceipt = null;
                _hasPending = false;
                Volatile.Write(ref _hasPendingFast, 0);
            }

            if (Enabled && (request.GenerationLease == null || request.GenerationLease.IsActive))
                return true;

            lock (_gate)
            {
                if (ReferenceEquals(_lastAcceptedLease, request.GenerationLease))
                {
                    _hasLastAccepted = false;
                    _lastAcceptedNs = 0;
                    _lastAcceptedLease = null;
                }
            }
            request = default;
            return false;
        }

        /// <summary>
        /// Drains and applies the latest request while holding the controller
        /// gate and, when present, its generation lease. Lifecycle disable or
        /// endpoint replacement therefore cannot revoke the request between the
        /// drain and the runtime's state mutation.
        /// </summary>
        public bool TryDrainLatest(Action<ReplayCursorRequest> apply)
        {
            if (apply == null)
                throw new ArgumentNullException(nameof(apply));
            return TryDrainLatestWithReceipt((request, _) => apply(request));
        }

        internal bool TryDrainLatestWithReceipt(Action<ReplayCursorRequest, ExternalReplayCursorReceipt> apply)
        {
            if (Volatile.Read(ref _hasPendingFast) == 0)
                return false;

            while (true)
            {
                ReplayCursorGenerationLease lease;
                lock (_gate)
                {
                    if (!_hasPending)
                        return false;
                    lease = _pending.GenerationLease;
                }

                var applied = false;
                if (lease != null)
                {
                    if (!lease.TryExecuteIfActive(() =>
                    {
                        // Keep the controller gate paired with the generation
                        // lease through the drain and callback. Otherwise a
                        // concurrent disable can clear authority while the
                        // callback is still applying the request.
                        lock (_gate)
                            applied = TryDrainAndApplyNoLock(lease, apply);
                    }))
                    {
                        ClearStalePending(lease);
                        return false;
                    }
                }
                else
                {
                    lock (_gate)
                        applied = TryDrainAndApplyNoLock(null, apply);
                }

                if (applied)
                    return true;
                if (Volatile.Read(ref _hasPendingFast) == 0)
                    return false;
            }
        }

        /// <summary>Clear pending state when replay or the endpoint is disabled.</summary>
        public void Clear()
        {
            lock (_gate)
                ClearNoLock();
        }

        private bool TryDrainAndApplyNoLock(
            ReplayCursorGenerationLease expectedLease,
            Action<ReplayCursorRequest, ExternalReplayCursorReceipt> apply)
        {
            if (!_hasPending)
                return false;

            var request = _pending;
            if (!ReferenceEquals(request.GenerationLease, expectedLease))
                return false;
            if (Volatile.Read(ref _enabled) == 0 ||
                (expectedLease != null && !expectedLease.IsActive))
            {
                ClearNoLock();
                return false;
            }

            var receipt = _pendingReceipt;
            _pending = default;
            _pendingReceipt = null;
            _hasPending = false;
            Volatile.Write(ref _hasPendingFast, 0);
            // Apply exactly once. The callback can mutate the replay cursor in
            // several steps before throwing; retaining the request would replay
            // those side effects on the next owner tick.
            apply(request, receipt);
            return true;
        }

        private void ClearStalePending(ReplayCursorGenerationLease staleLease)
        {
            lock (_gate)
            {
                if (_hasPending && ReferenceEquals(_pending.GenerationLease, staleLease))
                    ClearNoLock();
            }
        }

        private void ClearNoLock()
        {
            _pending = default;
            _pendingReceipt = null;
            _hasPending = false;
            Volatile.Write(ref _hasPendingFast, 0);
            _hasLastAccepted = false;
            _lastAcceptedNs = 0;
            _lastAcceptedLease = null;
        }

        private static ulong Clamp(ulong value, ulong min, ulong max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
