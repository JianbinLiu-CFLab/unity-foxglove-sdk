// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Runtime
// Purpose: Coordinates runtime tick ordering for services, clocks, replay, and
// external replay cursor ownership.

using System;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Coordinates per-frame tick dispatch: drains service calls, advances the
    /// playback clock, and routes replay seek/play/pause/disable operations
    /// through a shared snapshot state machine under a single lock.
    /// </summary>
    internal class TickCoordinator
    {
        private const ulong ExternalCursorSeekJumpThresholdNs = 500_000_000UL;
        private readonly object _playbackControlLock = new();
        private readonly ReplaySnapshotStateMachine _replaySnapshots;
        private bool _hasExternalCursorTime;
        private ulong _lastExternalCursorTimeNs;
        private ReplayCursorGenerationLease _lastExternalCursorLease;
        private ExternalReplayCursorReceipt _nextSceneSnapshotReceipt;
        private ExternalReplayCursorReceipt _consumedSceneSnapshotReceipt;

        /// <summary>
        /// Creates a <see cref="TickCoordinator"/> backed by the given snapshot
        /// state machine.
        /// </summary>
        public TickCoordinator(ReplaySnapshotStateMachine snapshots)
        {
            _replaySnapshots = snapshots;
            ExternalCursorAdmission = new ExternalReplayCursorAdmission(
                this, _playbackControlLock, () => ClearRetiredCursorSceneState());
        }

        internal ExternalReplayCursorAdmission ExternalCursorAdmission { get; }

        public void UpdateReplaySnapshotCapacity(int capacity)
            => _replaySnapshots.UpdateCapacity(capacity);

        /// <summary>
        /// Per-frame tick: drains pending service/playback-control calls, advances
        /// the clock, and dispatches replay work (scene snapshot, panel snapshot,
        /// drain callbacks) when replay is active.
        /// </summary>
        public void Tick(
            FoxgloveSession session,
            PlaybackClock playbackClock,
            ReplayController replay,
            IFoxgloveClock wallClock,
            ExternalReplayCursorController externalCursor = null)
        {
            if (session == null) return;
            session.DrainPlaybackControls();
            session.DrainServiceCalls();
            var broadcastLiveTime = false;
            lock (_playbackControlLock)
            {
                playbackClock.Tick();

                if (replay.IsEnabled)
                {
                    // Replay work intentionally stays inside _playbackControlLock.
                    // Seek/play/pause mutate the same snapshot scheduler, and
                    // releasing the lock here could publish a stale pre-seek
                    // snapshot after a newer playback control request.
                    ReplayCursorRequest? snapshotCursor = null;
                    externalCursor?.TryDrainLatestWithReceipt((cursor, receipt) =>
                    {
                        if (ApplyExternalCursor(cursor, receipt, replay, playbackClock))
                            snapshotCursor = cursor;
                    });

                    if (TryConsumeReplaySceneSnapshot(out var sceneSnapshotTimeNs))
                    {
                        var receipt = _consumedSceneSnapshotReceipt;
                        _consumedSceneSnapshotReceipt = null;
                        if (ApplyScheduledSceneSnapshot(replay, sceneSnapshotTimeNs, receipt) && snapshotCursor.HasValue)
                            RememberExternalCursor(snapshotCursor.Value);
                    }
                    try
                    {
                        if (TryConsumeReplaySnapshot(out var snapshotTimeNs, out var snapshotClientId, wallClock))
                            replay.PublishSnapshot(session, snapshotTimeNs, snapshotClientId);
                        else
                            replay.DrainPanelHistory(session);
                    }
                    catch (Exception failure) when (ReplayController.IsReplayReadFailure(failure))
                    {
                        replay.CancelPanelHistory();
                        replay.ReportReplayReadFailure("panel query failed", failure);
                    }

                    replay.Tick(session, playbackClock.NowNs, out var tickFailure);
                    if (tickFailure != null)
                    {
                        ExternalCursorAdmission.ChangeReplayAdmission(replay, playbackClock, externalCursor, () =>
                        {
                            DisableReplay(replay);
                            playbackClock.ReturnToLiveTime();
                        });
                        replay.ReportReplayReadFailure("stopped after a playback read failure", tickFailure);
                        broadcastLiveTime = true;
                    }
                }
                else
                    broadcastLiveTime = true;
            }

            if (broadcastLiveTime)
                session.BroadcastTime();
            replay.DrainReplayCallbacks();
        }

        private void QueueReplaySnapshot(
            ulong timeNs,
            ReplayController replay,
            IFoxgloveClock wallClock,
            uint? targetClientId = null)
        {
            if (targetClientId.HasValue)
                replay.CancelPanelHistory(targetClientId.Value);
            else
                replay.CancelPanelHistory();
            _replaySnapshots.RequestPanelSnapshot(
                timeNs,
                wallClock.NowNs + ReplayController.ScrubHistoryDebounceNs,
                targetClientId);
        }

        private bool TryConsumeReplaySnapshot(
            out ulong timeNs,
            out uint? clientId,
            IFoxgloveClock wallClock)
            => _replaySnapshots.TryConsumePanelSnapshot(wallClock.NowNs, out timeNs, out clientId);

        private void QueueReplaySceneSnapshot(ulong timeNs)
        {
            var receipt = _nextSceneSnapshotReceipt;
            _nextSceneSnapshotReceipt = null;
            _replaySnapshots.RequestSceneSnapshot(timeNs, receipt)?.ReportIssue(ReplayCursorDispatchIssue.Cancelled);
        }

        private bool TryConsumeReplaySceneSnapshot(out ulong timeNs)
            => _replaySnapshots.TryConsumeSceneSnapshot(out timeNs, out _consumedSceneSnapshotReceipt);

        private bool ShouldTreatExternalCursorAsSeek(ReplayCursorRequest cursor)
        {
            if (!_hasExternalCursorTime || cursor.DidSeek || cursor.TimeNs < _lastExternalCursorTimeNs)
                return true;

            return cursor.TimeNs - _lastExternalCursorTimeNs > ExternalCursorSeekJumpThresholdNs;
        }

        private void ReplaySeekExternalCursor(ulong timeNs, ReplayController replay, PlaybackClock playbackClock)
        {
            playbackClock.Apply(1, 0f, true, timeNs);
            replay.Seek(timeNs);
            replay.Pause();
            QueueReplaySceneSnapshot(timeNs);
        }

        private static bool ReplayAdvanceToExternalCursor(
            ulong timeNs,
            ReplayController replay,
            PlaybackClock playbackClock)
        {
            playbackClock.Apply(1, 0f, true, timeNs);
            replay.Play();
            try
            {
                return replay.TryApplyTickToScene(timeNs, deferCallbacks: true);
            }
            finally
            {
                replay.Pause();
            }
        }

        private void RememberExternalCursor(ReplayCursorRequest cursor)
        {
            _lastExternalCursorTimeNs = cursor.TimeNs;
            _lastExternalCursorLease = cursor.GenerationLease;
            _hasExternalCursorTime = true;
        }

        private void ClearExternalCursorState()
        {
            _hasExternalCursorTime = false;
            _lastExternalCursorTimeNs = 0;
            _lastExternalCursorLease = null;
        }

        /// <summary>
        /// Applies a decoded playback-control request (play/pause + optional seek)
        /// to the clock and replay controller, and returns the resulting playback
        /// state snapshot.
        /// </summary>
        public PlaybackClock.PlaybackStateSnapshot ApplyPlaybackControl(
            byte cmd, float speed, bool hasSeek, ulong seekNs, string requestId,
            ReplayController replay, PlaybackClock playbackClock, IFoxgloveClock wallClock,
            IFoxgloveLogger logger)
        {
            if (PlaybackClock.ShouldWarnInvalidSpeed(cmd, speed))
                logger.LogWarning($"Invalid playback speed {speed}; using 1.0.");

            lock (_playbackControlLock)
            {
                playbackClock.Apply(cmd, speed, hasSeek, seekNs);

                if (hasSeek)
                {
                    ClearExternalCursorState();
                    replay.Seek(seekNs);
                    QueueReplaySceneSnapshot(seekNs);
                }

                if (cmd == 0)
                {
                    ClearPendingReplaySnapshot();
                    replay.ResetPanelHistoryProgress();
                    replay.Play();
                }
                else if (cmd == 1)
                {
                    replay.Pause();
                    ClearPendingReplaySnapshot();
                }

                if (hasSeek && cmd == 1)
                    QueueReplaySnapshot(seekNs, replay, wallClock);

                return playbackClock.ToState(hasSeek, requestId);
            }
        }

        /// <summary>
        /// Applies a playback command (play/pause speed change) to the clock
        /// without touching the replay controller.
        /// </summary>
        public void ApplyPlaybackCommand(byte cmd, float speed, bool hasSeek, ulong seekNs,
            PlaybackClock playbackClock, IFoxgloveLogger logger)
        {
            if (PlaybackClock.ShouldWarnInvalidSpeed(cmd, speed))
                logger.LogWarning($"Invalid playback speed {speed}; using 1.0.");
            lock (_playbackControlLock)
                playbackClock.Apply(cmd, speed, hasSeek, seekNs);
        }

        /// <summary>
        /// Returns a snapshot of the playback clock state for a client-requested
        /// state response.
        /// </summary>
        public PlaybackClock.PlaybackStateSnapshot GetPlaybackState(bool didSeek, string requestId,
            PlaybackClock playbackClock)
        {
            lock (_playbackControlLock)
                return playbackClock.ToState(didSeek, requestId);
        }

        /// <summary>Read whether playback is enabled under the playback-control lock.</summary>
        public bool IsPlaybackEnabled(PlaybackClock playbackClock)
        {
            lock (_playbackControlLock)
                return playbackClock.PlaybackEnabled;
        }

        /// <summary>Read the playback range start under the playback-control lock.</summary>
        public ulong GetPlaybackStartNs(PlaybackClock playbackClock)
        {
            lock (_playbackControlLock)
                return playbackClock.StartNs;
        }

        /// <summary>Read the playback range end under the playback-control lock.</summary>
        public ulong GetPlaybackEndNs(PlaybackClock playbackClock)
        {
            lock (_playbackControlLock)
                return playbackClock.EndNs;
        }

        /// <summary>
        /// Seek the replay controller to the given timestamp, queueing both a
        /// scene snapshot and a panel snapshot.
        /// </summary>
        public void ReplaySeek(ulong timeNs, ReplayController replay, IFoxgloveClock wallClock)
        {
            lock (_playbackControlLock)
            {
                ClearExternalCursorState();
                replay.Seek(timeNs);
                QueueReplaySceneSnapshot(timeNs);
                QueueReplaySnapshot(timeNs, replay, wallClock);
            }
        }

        /// <summary>
        /// Resume replay playback, clearing any pending snapshots and advancing
        /// the playback clock.
        /// </summary>
        public void ReplayPlay(ReplayController replay, PlaybackClock playbackClock)
        {
            lock (_playbackControlLock)
            {
                ClearExternalCursorState();
                ClearPendingReplaySnapshot();
                ClearPendingReplaySceneSnapshot();
                replay.ResetPanelHistoryProgress();
                playbackClock.Play();
                replay.Play();
            }
        }

        /// <summary>
        /// Pause replay playback and clear any pending panel snapshot so stale
        /// data is not published on next tick.
        /// </summary>
        public void ReplayPause(ReplayController replay, PlaybackClock playbackClock)
        {
            lock (_playbackControlLock)
            {
                ClearExternalCursorState();
                playbackClock.Pause();
                replay.Pause();
                ClearPendingReplaySnapshot();
            }
        }

        /// <summary>
        /// Queue a panel-history refresh at the current replay time when a
        /// client subscribes after autoplay has already begun. The replay
        /// cursor is left untouched so Unity scene playback continues.
        /// </summary>
        public void RequestReplaySubscriberBackfill(
            ReplayController replay,
            PlaybackClock playbackClock,
            IFoxgloveClock wallClock,
            uint? clientId = null)
        {
            lock (_playbackControlLock)
            {
                if (!replay.IsEnabled || !playbackClock.PlaybackEnabled)
                    return;

                if (clientId.HasValue)
                    replay.ResetPanelHistoryProgress(clientId.Value);
                else
                    replay.ResetPanelHistoryProgress();
                QueueReplaySnapshot(playbackClock.NowNs, replay, wallClock, clientId);
            }
        }

        /// <summary>Cancel pending and active replay history for one disconnected client.</summary>
        public void CancelReplayForClient(ReplayController replay, uint clientId)
        {
            if (replay == null)
                return;

            lock (_playbackControlLock)
            {
                replay.CancelPanelHistory(clientId);
                _replaySnapshots.ClearPanelSnapshot(clientId);
            }
        }

        /// <summary>
        /// Disable replay: clears pending snapshots and disposes the replay engine.
        /// </summary>
        public void DisableReplay(ReplayController replay)
        {
            lock (_playbackControlLock)
            {
                ClearExternalCursorState();
                ClearPendingReplaySnapshot();
                ClearPendingReplaySceneSnapshot();
                replay.Disable();
            }
        }

        /// <summary>
        /// Clears the pending panel snapshot request if one is queued.
        /// </summary>
        public void ClearPendingReplaySnapshot()
            => _replaySnapshots.ClearPanelSnapshot();

        /// <summary>
        /// Clears the pending scene snapshot request if one is queued.
        /// </summary>
        public void ClearPendingReplaySceneSnapshot()
        {
            lock (_playbackControlLock)
                _replaySnapshots.ClearSceneSnapshotAndTakeReceipt()?.ReportIssue(ReplayCursorDispatchIssue.Cancelled);
        }

        internal ReplayCursorState GetExternalCursorState(ReplayController replay, PlaybackClock clock)
        {
            lock (_playbackControlLock)
                return ReplayCursorState.FromPlayback(replay.IsEnabled, clock.PlaybackEnabled,
                    clock.ToState(false, "unity-cursor-state"), clock.StartNs, clock.EndNs,
                    ExternalCursorAdmission.CaptureExternalCursorAdmission());
        }

        private void ClearRetiredCursorSceneState()
        {
            ClearExternalCursorState();
            _replaySnapshots.ClearSceneSnapshotAndTakeReceipt(onlyTagged: true);
        }

        internal bool CanDispatchExternalCursor(ExternalReplayCursorReceipt receipt)
        {
            lock (_playbackControlLock)
                return ExternalCursorAdmission.BelongsToLiveReplay(receipt) && receipt.Lease.IsActive;
        }

        private bool ApplyExternalCursor(
            ReplayCursorRequest cursor, ExternalReplayCursorReceipt receipt, ReplayController replay, PlaybackClock clock)
        {
            if (receipt != null && !ExternalCursorAdmission.BelongsToLiveReplay(receipt))
                return false;

            if (!ReferenceEquals(cursor.GenerationLease, _lastExternalCursorLease))
                ClearExternalCursorState();

            if (ShouldTreatExternalCursorAsSeek(cursor))
            {
                ClearExternalCursorState();
                _nextSceneSnapshotReceipt = receipt;
                try
                {
                    ReplaySeekExternalCursor(cursor.TimeNs, replay, clock);
                    return true;
                }
                catch (Exception failure) when (ReplayController.IsReplayReadFailure(failure))
                {
                    receipt?.ReportIssue(ReplayCursorDispatchIssue.QueryFailed);
                    replay.ReportReplayReadFailure("external seek failed", failure);
                }
                catch
                {
                    receipt?.ReportIssue(ReplayCursorDispatchIssue.QueryFailed);
                    throw;
                }
                finally
                {
                    _nextSceneSnapshotReceipt = null;
                }
            }
            else
            {
                replay.SetExternalCursorReceipt(receipt);
                try
                {
                    if (ReplayAdvanceToExternalCursor(cursor.TimeNs, replay, clock))
                        RememberExternalCursor(cursor);
                    else
                        ClearExternalCursorState();
                }
                catch (Exception failure) when (ReplayController.IsReplayReadFailure(failure))
                {
                    ClearExternalCursorState();
                    replay.ReportReplayReadFailure("external range query failed", failure);
                }
                finally
                {
                    replay.SetExternalCursorReceipt(null);
                }
            }

            return false;
        }

        private bool ApplyScheduledSceneSnapshot(
            ReplayController replay, ulong timeNs, ExternalReplayCursorReceipt receipt)
        {
            try
            {
                if (receipt == null)
                    return replay.QueueSnapshotToScene(timeNs);
                if (!ExternalCursorAdmission.BelongsToLiveReplay(receipt))
                    return false;

                var queued = false;
                receipt.Lease.TryExecuteIfActive(() =>
                {
                    replay.SetExternalCursorReceipt(receipt);
                    try
                    {
                        queued = replay.QueueSnapshotToScene(timeNs);
                    }
                    finally
                    {
                        replay.SetExternalCursorReceipt(null);
                    }
                });
                return queued;
            }
            catch (Exception failure) when (ReplayController.IsReplayReadFailure(failure))
            {
                replay.ReportReplayReadFailure("scene snapshot failed", failure);
                return false;
            }
        }

        internal void ReportExternalCursorIssue(ExternalReplayCursorReceipt receipt, ReplayCursorDispatchIssue issue)
        {
            lock (_playbackControlLock)
            {
                if (ExternalCursorAdmission.BelongsToLiveReplay(receipt))
                    receipt.Lease.TryExecuteIfActive(() => receipt.Lease.Progress.RecordIssue(receipt, issue));
            }
        }

        internal void ReportExternalCursorDispatch(
            ExternalReplayCursorReceipt receipt, ReplayController replay, long callbackGeneration,
            ReplayCursorDispatchPath path, int messageCount, long finishedAt)
        {
            lock (_playbackControlLock)
            {
                if (!ExternalCursorAdmission.BelongsToLiveReplay(receipt))
                    return;

                receipt.Lease.TryExecuteIfActive(() =>
                {
                    if (replay.IsReplayCallbackCurrent(callbackGeneration))
                        receipt.Lease.Progress.RecordDispatch(receipt, path, messageCount, finishedAt);
                });
            }
        }
    }
}
