// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Unity.Profiling;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    internal sealed class ReplayPoseReadinessTrial
    {
        private readonly ReplayPoseFixture _fixture;
        private readonly ReplayPoseFrameObserver _scorer;
        private readonly ReplayPoseRow _row;
        private readonly int _generation;
        private ReplayPoseReading[] _sentinels;
        private ReplayPoseClaim? _claim;
        private ulong _highWater;
        private int _driftFrame = -1;

        internal ReplayPoseReadinessTrial(ReplayPoseFixture fixture, ReplayPoseFrameObserver scorer,
            string workload, string row)
        {
            _fixture = fixture;
            _scorer = scorer;
            _row = fixture.Reference.Row(row);
            _generation = fixture.Generation;
            Trace = new ReplayPoseReadinessTrace
            {
                workload = workload,
                row = row,
                fixtureSha256 = fixture.VerifiedDigest,
                fixtureGeneration = _generation,
                requestedNs = _row.requestedNs,
                targetNs = Math.Min(Math.Max(_row.requestedNs, fixture.Reference.startNs), fixture.Reference.endNs),
                pollIntervalMs = 20,
                writerWorkMs = workload == "heavy" ? 12 : 0,
                postDelayMs = workload == "held-post" ? 1250 : 0
            };
        }

        internal ReplayPoseReadinessTrace Trace { get; }

        internal IEnumerator Observe()
        {
            var cursor = _fixture.Cursor;
            var clock = Stopwatch.StartNew();
            _fixture.BeginReplayPoseTrace();
            yield return cursor.ReadState(clock);
            Trace.RecordExchange("baseline", cursor);
            var baseline = cursor.State;
            Trace.identityProblem = BaselineProblem(baseline);
            if (Trace.identityProblem != null)
                yield break;

            Trace.scope = baseline.sceneProgress.scope;
            var sequence = _fixture.NextReplayPoseSequence();
            Trace.sequence = checked((long)sequence);

            using var mainThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            using var gcAllocated = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            _fixture.Writer.SetReplayReadinessWriter(WriteFrame);
            _scorer.ObserveReplayReadinessFrames(_fixture.Writer, _fixture.Targets, frame =>
                Trace.frames.Add(new ReplayPoseReadinessFrame(frame, Time.unscaledDeltaTime * 1000d,
                    LastSample(mainThread), LastSample(gcAllocated))));
            try
            {
                clock.Restart();
                yield return cursor.Seek(sequence, Trace.requestedNs, _fixture.Reference, clock, Trace.postDelayMs);
                Trace.RecordExchange("post", cursor, cursor.LastSeekPayload);
                Trace.postTick = cursor.RequestTimestamp;
                Trace.deadlineTick = Trace.postTick + (long)(ReplayPoseCursor.BudgetSeconds * Stopwatch.Frequency);
                Trace.declarationTicks[0] = Trace.postTick + Stopwatch.Frequency / 2;
                Trace.postPendingAtM0 = cursor.ResponseTimestamp == 0 || cursor.ResponseTimestamp > Trace.declarationTicks[0];
                if (cursor.Status == 202 && cursor.ResponseTimestamp <= Trace.deadlineTick)
                    Trace.declarationTicks[1] = cursor.ResponseTimestamp;

                yield return WaitForDispatch(clock, sequence);
                if (Trace.dispatchSeenFrame >= 0)
                    yield return VerifyCandidate(clock, sequence);

                var latest = Math.Max(Trace.declarationTicks[0],
                    Math.Max(Trace.declarationTicks[1], Math.Max(Trace.declarationTicks[2], Trace.declarationTicks[3])));
                while (InBudget(clock) && (Trace.frames.Count < 2 || Trace.frames[Trace.frames.Count - 2].tick <= latest))
                    yield return null;

                yield return cursor.ReadState(clock);
                Trace.RecordExchange("score-close", cursor);
                CompleteIdentity(cursor.State, sequence);
            }
            finally
            {
                _scorer.StopReplayPoseObservation();
                _fixture.Observer.StopReplayPoseObservation();
                _fixture.Writer.SetReplayReadinessWriter(null);
            }
        }

        private IEnumerator WaitForDispatch(Stopwatch clock, ulong sequence)
        {
            var cursor = _fixture.Cursor;
            while (InBudget(clock))
            {
                yield return cursor.ReadState(clock);
                var observed = Trace.RecordExchange("poll", cursor);
                if (observed >= Trace.deadlineTick)
                    yield break;
                var state = cursor.State;
                if (state != null && CheckReceipt(state, sequence) && _claim.HasValue)
                {
                    var claim = _claim.Value;
                    if (state.sceneProgress.lastDispatched?.Identifies(claim.Id, sequence, Trace.targetNs) == true)
                    {
                        Trace.declarationTicks[2] = observed;
                        Trace.dispatchSeenFrame = Time.frameCount;
                        if (Trace.workload == "script-follow")
                            _driftFrame = Trace.dispatchSeenFrame + 2;
                        yield break;
                    }
                }
                if (Trace.identity == "superseded" || (state != null && _claim.HasValue
                    && state.sceneProgress?.issue?.Concerns(_claim.Value.Id) == true))
                    yield break;

                var nextPoll = cursor.RequestTimestamp + Trace.pollIntervalMs * Stopwatch.Frequency / 1000;
                do
                {
                    yield return null;
                } while (InBudget(clock) && Stopwatch.GetTimestamp() < nextPoll);
            }
        }

        private IEnumerator VerifyCandidate(Stopwatch clock, ulong sequence)
        {
            var cursor = _fixture.Cursor;
            var messageCount = cursor.State.sceneProgress.lastDispatched.messageCount;
            Trace.verificationProblem = _claim.Value.DispatchProblem(cursor.State.sceneProgress);
            if (Trace.verificationProblem != null)
                yield break;

            _fixture.Observer.ArmReplayPoseObservation(Trace.dispatchSeenFrame, _fixture.Writer, _fixture.Targets, null);
            while (InBudget(clock) && Time.frameCount <= Trace.dispatchSeenFrame + 2
                   && _fixture.Observer.Frames.Count < 2)
                yield return null;

            var frames = _fixture.Observer.Frames;
            foreach (var sample in frames)
                Trace.verificationFrames.Add(new ReplayPoseReadinessFrame(sample));
            _fixture.Observer.StopReplayPoseObservation();
            if (!ReplayPoseFrame.IsOrderedPair(frames, Trace.dispatchSeenFrame))
            {
                Trace.verificationProblem = "The two verification frames were incomplete.";
                yield break;
            }

            foreach (var sample in frames)
            {
                for (var i = 0; i < sample.Poses.Length; i++)
                {
                    var target = _row.targets[i];
                    if (!target.hasReference || !sample.Poses[i].SharesBinding(_sentinels[i])
                        || !ReplayPoseError.Measure(target.position, target.rotation, sample.Poses[i]).IsWithinTolerance)
                    {
                        Trace.verificationProblem = $"The verification pose failed for {target.child} in frame {sample.Frame}.";
                        yield break;
                    }
                }
            }

            yield return cursor.ReadState(clock);
            var closed = Trace.RecordExchange("verification-close", cursor);
            if (cursor.State == null || !CheckReceipt(cursor.State, sequence))
                Trace.verificationProblem = Trace.identityProblem ?? "Verification closing GET was unavailable.";
            else
                Trace.verificationProblem = _claim.Value.DispatchProblem(cursor.State.sceneProgress, messageCount) ?? BatchProblem();
            if (Trace.verificationProblem == null && closed < Trace.deadlineTick)
                Trace.declarationTicks[3] = closed;
        }

        private string BaselineProblem(ReplayPoseCursorState baseline)
        {
            if (baseline == null)
                return "Baseline GET was unavailable.";
            var pausedProblem = baseline.PausedStateProblem(_fixture.Reference);
            if (pausedProblem != null)
                return pausedProblem;
            var prior = baseline.sceneProgress.latestAccepted;
            if (!string.IsNullOrEmpty(prior?.id) && !prior.TryServerId(out _highWater))
                return "Baseline server ID was invalid.";
            if (Trace.targetNs != _row.effectiveNs)
                return "The clamped time did not match the reference row.";

            _sentinels = new ReplayPoseReading[_fixture.Targets.Length];
            for (var i = 0; i < _sentinels.Length; i++)
            {
                var target = _fixture.Targets[i];
                var expected = _row.targets[i];
                if (!expected.hasReference || !ReplayPoseReading.BelongsToControlledHierarchy(target)
                    || target.name != expected.child || target.parent == null || target.parent.name != expected.parent)
                    return $"Missing reference or unsupported binding for {expected.child}.";
                target.SetLocalPositionAndRotation(expected.position + Vector3.right * 0.100f,
                    expected.rotation * Quaternion.AngleAxis(15f, Vector3.forward));
                _sentinels[i] = new ReplayPoseReading(target);
                if (!ReplayPoseError.Measure(expected.position, expected.rotation, _sentinels[i]).ExceedsBothTolerances)
                    return $"Sentinel did not displace both pose components for {expected.child}.";
            }
            Trace.sentinels = Array.ConvertAll(_sentinels, pose => new ReplayPoseReadinessPose(pose));
            return _fixture.Batches.Count == 0 ? null : "A scene batch arrived before the measured POST.";
        }

        private bool CheckReceipt(ReplayPoseCursorState state, ulong sequence)
        {
            if (_fixture.Generation != _generation || state.sceneProgress?.scope != Trace.scope)
            {
                Trace.identity = "superseded";
                Trace.identityProblem = "Replay scope or fixture generation changed.";
                return false;
            }
            var issue = state.PausedStateProblem(_fixture.Reference);
            if (issue != null)
            {
                Trace.identityProblem = issue;
                return false;
            }

            if (!_claim.HasValue && ReplayPoseClaim.TryClaim(state.sceneProgress, Trace.scope, _highWater,
                    sequence, Trace.targetNs, out var claimed))
            {
                _claim = claimed;
                Trace.admissionId = claimed.Id.ToString(CultureInfo.InvariantCulture);
            }
            var latest = state.sceneProgress.latestAccepted;
            if ((_claim.HasValue && latest?.Identifies(_claim.Value.Id, sequence, Trace.targetNs) != true)
                || (!_claim.HasValue && latest != null && latest.TryServerId(out var id) && id > _highWater))
            {
                Trace.identity = "superseded";
                Trace.identityProblem = "The measured request was superseded within its scope.";
                return false;
            }
            return true;
        }

        private void CompleteIdentity(ReplayPoseCursorState state, ulong sequence)
        {
            Trace.batchCount = _fixture.Batches.Count;
            if (Trace.identity == "superseded")
                return;
            if (state == null)
            {
                Trace.identityProblem ??= "Scoring closing GET was unavailable.";
                return;
            }
            if (!CheckReceipt(state, sequence))
                return;
            if (!_claim.HasValue)
            {
                Trace.identityProblem = "No new admission ID matched the request.";
                return;
            }
            var batchProblem = Trace.batchCount == 0 ? null : BatchProblem();
            if (batchProblem != null)
            {
                Trace.identityProblem = batchProblem;
                if (_fixture.Batches.Count > 1)
                    Trace.identity = "superseded";
                return;
            }
            if (Trace.batchCount == 1)
                Trace.replaySession = _fixture.Batches[0].ReplaySessionId.ToString(CultureInfo.InvariantCulture);
            for (var i = 0; i < _fixture.Targets.Length; i++)
            {
                var target = _fixture.Targets[i];
                if (!ReplayPoseReading.BelongsToControlledHierarchy(target)
                    || !new ReplayPoseReading(target).SharesBinding(_sentinels[i]))
                {
                    Trace.identityProblem = $"Closing binding changed for {_row.targets[i].child}.";
                    return;
                }
            }
            Trace.identity = "claimed";
            Trace.identityProblem = null;
        }

        private string BatchProblem()
        {
            if (_fixture.Batches.Count != 1)
                return $"Expected one scene batch, observed {_fixture.Batches.Count}.";
            var batch = _fixture.Batches[0];
            return batch.Source == "Snapshot" && batch.BatchLogTimeNs == (ulong)Trace.targetNs
                   && batch.MessageCount > 0 && batch.ReplaySessionId != 0
                ? null : "The scene batch did not match the claimed snapshot.";
        }

        private void WriteFrame(int frame)
        {
            if (Trace.writerWorkMs > 0)
            {
                var end = Stopwatch.GetTimestamp() + Trace.writerWorkMs * Stopwatch.Frequency / 1000;
                while (Stopwatch.GetTimestamp() < end)
                    Thread.SpinWait(64);
            }
            if (frame == _driftFrame)
            {
                _fixture.Targets[0].localPosition += Vector3.right * 0.020f;
                Trace.scriptDriftFrame = frame;
            }
        }

        private static bool InBudget(Stopwatch clock) => clock.Elapsed.TotalSeconds < ReplayPoseCursor.BudgetSeconds;

        private static long LastSample(ProfilerRecorder recorder) =>
            recorder.Valid && recorder.Count > 0 ? recorder.LastValue : -1;
    }
}
