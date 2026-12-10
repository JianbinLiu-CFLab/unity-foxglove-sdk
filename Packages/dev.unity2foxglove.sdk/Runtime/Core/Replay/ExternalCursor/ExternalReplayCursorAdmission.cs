// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    internal sealed class ExternalReplayCursorAdmission
    {
        private readonly TickCoordinator _coordinator;
        private readonly object _playbackControlLock;
        private readonly Action _clearSceneCursorScope;
        private ReplayCursorAdmissionView _cursorAdmission;
        private bool _cursorAdmissionSuspended;
        private ReplayCursorGenerationLease _progressLease;

        internal ExternalReplayCursorAdmission(
            TickCoordinator coordinator, object playbackControlLock, Action clearSceneCursorScope)
        {
            _coordinator = coordinator;
            _playbackControlLock = playbackControlLock;
            _clearSceneCursorScope = clearSceneCursorScope;
            _cursorAdmission = new ReplayCursorAdmissionView(this, 0, false, 0, 0);
        }

        internal ReplayCursorAdmissionView CaptureExternalCursorAdmission()
            => Volatile.Read(ref _cursorAdmission);

        internal ExternalReplayCursorEnqueueResult TryCommitExternalCursor(
            ExternalReplayCursorController controller, ReplayCursorRequest request,
            ReplayCursorAdmissionView observed, out string message)
        {
            lock (_playbackControlLock)
            {
                if (!ReferenceEquals(observed, _cursorAdmission))
                {
                    message = "Replay changed before external cursor admission.";
                    return ExternalReplayCursorEnqueueResult.ReplayUnavailable;
                }

                var result = controller.TryEnqueue(request, observed.Available, observed.StartNs, observed.EndNs,
                    request.GenerationLease == null ? null : accepted => RecordExternalCursorAdmission(accepted, observed),
                    out message, out var replaced);
                if (request.GenerationLease == null)
                    replaced?.ReportIssue(ReplayCursorDispatchIssue.Cancelled);
                return result;
            }
        }

        internal void ChangeReplayAdmission(
            ReplayController replay, PlaybackClock clock, ExternalReplayCursorController controller, Action transition)
        {
            lock (_playbackControlLock)
            {
                try
                {
                    transition();
                }
                finally
                {
                    RefreshExternalCursorAdmission(replay, clock, controller);
                }
            }
        }

        internal void SuspendExternalCursorAdmission(ExternalReplayCursorController controller)
        {
            lock (_playbackControlLock)
            {
                if (_cursorAdmissionSuspended)
                    return;
                _cursorAdmissionSuspended = true;
                ResetExternalCursorScope(controller);
                var prior = _cursorAdmission;
                Volatile.Write(ref _cursorAdmission,
                    new ReplayCursorAdmissionView(this, prior.ReplaySessionId, false, prior.StartNs, prior.EndNs));
            }
        }

        internal void ResumeExternalCursorAdmission(
            ReplayController replay, PlaybackClock clock, ExternalReplayCursorController controller)
        {
            lock (_playbackControlLock)
            {
                if (!_cursorAdmissionSuspended)
                    return;
                _cursorAdmissionSuspended = false;
                RefreshExternalCursorAdmission(replay, clock, controller, forceNewEpoch: true);
            }
        }

        internal void SetExternalCursorEnabled(ExternalReplayCursorController controller, bool enabled)
        {
            lock (_playbackControlLock)
                controller.UpdateEnabled(enabled)?.ReportIssue(ReplayCursorDispatchIssue.Cancelled);
        }

        private void RefreshExternalCursorAdmission(
            ReplayController replay, PlaybackClock clock, ExternalReplayCursorController controller,
            bool forceNewEpoch = false)
        {
            var prior = _cursorAdmission;
            var available = !_cursorAdmissionSuspended && replay.IsEnabled;
            var sessionId = replay.ReplaySessionId;
            if (!forceNewEpoch && prior.ReplaySessionId == sessionId && prior.Available == available
                && prior.StartNs == clock.StartNs && prior.EndNs == clock.EndNs)
                return;

            ResetExternalCursorScope(controller);
            Volatile.Write(ref _cursorAdmission,
                new ReplayCursorAdmissionView(this, sessionId, available, clock.StartNs, clock.EndNs));
        }

        private void ResetExternalCursorScope(ExternalReplayCursorController controller)
        {
            _progressLease?.Progress.ResetScope();
            _progressLease = null;
            controller?.Clear();
            _clearSceneCursorScope();
        }

        private ExternalReplayCursorReceipt RecordExternalCursorAdmission(
            ReplayCursorRequest accepted, ReplayCursorAdmissionView observed)
        {
            var lease = accepted.GenerationLease;
            if (!ReferenceEquals(lease, _progressLease))
            {
                _progressLease?.Progress.ResetScope();
                _progressLease = lease;
            }
            return lease.Progress.Accept(_coordinator, observed, accepted);
        }

        internal bool BelongsToLiveReplay(ExternalReplayCursorReceipt receipt)
            => ReferenceEquals(receipt.Admission, _cursorAdmission)
                && ReferenceEquals(receipt.Lease, _progressLease);
    }

    internal sealed class ReplayCursorAdmissionView
    {
        private readonly ExternalReplayCursorAdmission _owner;

        internal ReplayCursorAdmissionView(
            ExternalReplayCursorAdmission owner, ulong replaySessionId, bool available, ulong startNs, ulong endNs)
        {
            _owner = owner;
            ReplaySessionId = replaySessionId;
            Available = available;
            StartNs = startNs;
            EndNs = endNs;
        }

        internal string Epoch { get; } = Guid.NewGuid().ToString("N");
        internal bool IsCurrent => ReferenceEquals(this, _owner.CaptureExternalCursorAdmission());
        internal ulong ReplaySessionId { get; }
        internal bool Available { get; }
        internal ulong StartNs { get; }
        internal ulong EndNs { get; }
    }
}
