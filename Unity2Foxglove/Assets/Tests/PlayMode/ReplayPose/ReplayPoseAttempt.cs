using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    internal enum ReplayPoseVerdict
    {
        Inconclusive,
        Matched,
        Different
    }

    internal enum ReplayPoseControl
    {
        None,
        HoldUnsent,
        DriftAtSecondFrame,
        CompetingLocalSeek,
        SupersedingSeek,
        ReloadBeforeClosing
    }

    internal sealed class ReplayPoseAttempt
    {
        private readonly ReplayPoseFixture _fixture;
        private readonly ReplayPoseRow _row;
        private readonly List<(int Frame, int TargetIndex, ReplayPoseError Error)> _errors = new();
        private ReplayPoseReading[] _sentinels;
        private string _openProblem;
        private int _messageCount;

        internal ReplayPoseAttempt(ReplayPoseFixture fixture, string row)
        {
            _fixture = fixture;
            _row = fixture.Reference.Row(row);
        }

        internal ReplayPoseVerdict Verdict { get; private set; }
        internal string Reason { get; private set; }
        internal ReplayPoseClaim? Claim { get; private set; }
        internal int FrameSeen { get; private set; }
        internal int BatchCount { get; private set; }
        internal ReplayPoseCursorState ClosingState { get; private set; }
        internal IReadOnlyList<ReplayPoseFrame> Frames { get; private set; } = Array.Empty<ReplayPoseFrame>();
        internal IReadOnlyList<(int Frame, int TargetIndex, ReplayPoseError Error)> Errors => _errors;
        internal ReplayPoseReading SentinelForTarget(int targetIndex) => _sentinels[targetIndex];

        internal IEnumerator Observe(ReplayPoseControl control = ReplayPoseControl.None)
        {
            var cursor = _fixture.Cursor;
            var clock = Stopwatch.StartNew();
            var generation = _fixture.Generation;
            var digest = _fixture.VerifiedDigest;
            _fixture.BeginReplayPoseTrace();

            yield return cursor.ReadState(clock);
            TestContext.WriteLine($"[{_row.name}] baseline GET {cursor.Status}: {cursor.Response}");
            var baseline = cursor.State;
            var baselineProblem = StatusProblem(baseline, "Baseline");
            if (baselineProblem != null)
            {
                FinishInconclusive(baselineProblem);
                yield break;
            }

            var scope = baseline.sceneProgress.scope;
            ulong highWater = 0;
            var prior = baseline.sceneProgress.latestAccepted;
            if (!string.IsNullOrEmpty(prior?.id) && !prior.TryServerId(out highWater))
            {
                FinishInconclusive("Baseline server ID is invalid.");
                yield break;
            }

            var effectiveNs = Math.Min(Math.Max(_row.requestedNs, _fixture.Reference.startNs), _fixture.Reference.endNs);
            if (effectiveNs != _row.effectiveNs)
            {
                FinishInconclusive("The golden time differs from the clamped request.");
                yield break;
            }

            TestContext.WriteLine($"requestedNs={_row.requestedNs} effectiveNs={effectiveNs}");
            var sentinelProblem = PerturbAndReadBack();
            if (sentinelProblem != null)
            {
                FinishInconclusive(sentinelProblem);
                yield break;
            }

            if (control == ReplayPoseControl.HoldUnsent)
            {
                yield return null;
                yield return null;
                var holdProblem = CheckUnsentSentinels();
                if (holdProblem != null)
                {
                    FinishInconclusive(holdProblem);
                    yield break;
                }
            }

            if (_fixture.Batches.Count != 0)
            {
                FinishInconclusive("A scene batch arrived before the measured POST.");
                yield break;
            }

            var sequence = _fixture.NextReplayPoseSequence();
            yield return cursor.Seek(sequence, _row.requestedNs, _fixture.Reference, clock);
            TestContext.WriteLine($"POST {cursor.LastSeekPayload} -> {cursor.Status}: {cursor.Response}");
            if (cursor.Status != 202)
            {
                FinishInconclusive("Measured POST did not receive a 202 response.");
                yield break;
            }

            yield return WaitForDispatch(clock, scope, highWater, sequence, effectiveNs, control);
            if (_openProblem != null)
            {
                FinishInconclusive(_openProblem);
                yield break;
            }

            while (_fixture.Observer.Frames.Count < 2 && Time.frameCount <= FrameSeen + 2
                   && clock.Elapsed.TotalSeconds < ReplayPoseCursor.BudgetSeconds)
                yield return null;

            Frames = new List<ReplayPoseFrame>(_fixture.Observer.Frames);
            _fixture.Observer.StopReplayPoseObservation();
            if (!ReplayPoseFrame.IsOrderedPair(Frames, FrameSeen))
            {
                FinishInconclusive("The two ordered observation frames were incomplete.");
                yield break;
            }

            var readProblem = RecordFrameErrors();
            if (control == ReplayPoseControl.SupersedingSeek)
            {
                var newerSequence = _fixture.NextReplayPoseSequence();
                yield return cursor.Seek(newerSequence, _row.requestedNs, _fixture.Reference, clock);
                TestContext.WriteLine($"Control POST {cursor.LastSeekPayload} -> {cursor.Status}: {cursor.Response}");
                if (cursor.Status != 202)
                {
                    FinishInconclusive("Control POST did not receive a 202 response.");
                    yield break;
                }
                yield return cursor.ReadState(clock);
                TestContext.WriteLine($"Control admission GET {cursor.Status}: {cursor.Response}");
                if (!ReplayPoseClaim.TryClaim(cursor.State?.sceneProgress, scope, Claim.Value.Id,
                        newerSequence, effectiveNs, out _))
                {
                    FinishInconclusive("The control request did not supply a fresh admission.");
                    yield break;
                }
            }
            else if (control == ReplayPoseControl.ReloadBeforeClosing)
            {
                _fixture.ReloadStagedReplay();
                yield return null;
            }

            yield return cursor.ReadState(clock);
            ClosingState = cursor.State;
            TestContext.WriteLine($"Closing GET {cursor.Status}: {cursor.Response}");
            LogBatches();
            var windowProblem = StatusProblem(ClosingState, "Closing");
            if (generation != _fixture.Generation || digest != _fixture.VerifiedDigest)
                windowProblem = "Replay fixture generation or digest changed.";

            windowProblem ??= Claim.Value.DispatchProblem(ClosingState?.sceneProgress, _messageCount);
            windowProblem ??= BatchProblem(effectiveNs);
            windowProblem ??= ClosingBindingProblem();
            windowProblem ??= readProblem;
            if (windowProblem != null || clock.Elapsed.TotalSeconds >= ReplayPoseCursor.BudgetSeconds)
            {
                FinishInconclusive(windowProblem ?? "The observation deadline expired.");
                yield break;
            }

            Verdict = _errors.Exists(sample => !sample.Error.IsWithinTolerance)
                ? ReplayPoseVerdict.Different : ReplayPoseVerdict.Matched;
            TestContext.WriteLine($"Verdict {Verdict.ToString().ToLowerInvariant()} for {Claim.Value}");
        }

        private string PerturbAndReadBack()
        {
            var targets = _fixture.Targets;
            var expected = _row.targets;
            var sentinelPositions = new Vector3[targets.Length];
            var sentinelRotations = new Quaternion[targets.Length];
            _sentinels = new ReplayPoseReading[targets.Length];
            for (var i = 0; i < targets.Length; i++)
            {
                var target = targets[i];
                if (!ReplayPoseReading.BelongsToControlledHierarchy(target))
                    return $"Unsupported transform writer or missing target {expected[i].child}.";
                if (target.name != expected[i].child || target.parent == null || target.parent.name != expected[i].parent)
                    return $"Unexpected fixture binding for {expected[i].child}.";

                var referencePosition = expected[i].hasReference ? expected[i].position : target.localPosition;
                var referenceRotation = expected[i].hasReference ? expected[i].rotation : target.localRotation;
                sentinelPositions[i] = referencePosition + Vector3.right * 0.100f;
                sentinelRotations[i] = referenceRotation * Quaternion.AngleAxis(15f, Vector3.forward);
                target.SetLocalPositionAndRotation(sentinelPositions[i], sentinelRotations[i]);
            }

            for (var i = 0; i < targets.Length; i++)
            {
                _sentinels[i] = new ReplayPoseReading(targets[i]);
                var readback = ReplayPoseError.Measure(sentinelPositions[i], sentinelRotations[i], _sentinels[i]);
                var error = ReplayPoseError.Measure(expected[i].position, expected[i].rotation, _sentinels[i]);
                TestContext.WriteLine($"sentinel {expected[i].child} target={_sentinels[i].TargetId} parent={_sentinels[i].ParentId}"
                    + $" pose={PoseText(_sentinels[i].Position, _sentinels[i].Rotation)}"
                    + (expected[i].hasReference ? $" error={ErrorText(error)}" : " no reference at target"));
                if (!readback.IsWithinTolerance || (expected[i].hasReference && !error.ExceedsBothTolerances))
                    return $"Sentinel did not differ from both expected components for {expected[i].child}.";
            }

            return null;
        }

        private string CheckUnsentSentinels()
        {
            if (_fixture.Batches.Count != 0)
                return "An unsent seek already had scene activity.";
            for (var i = 0; i < _fixture.Targets.Length; i++)
            {
                var current = new ReplayPoseReading(_fixture.Targets[i]);
                var sentinel = _sentinels[i];
                if (!current.SharesBinding(sentinel)
                    || !ReplayPoseError.Measure(sentinel.Position, sentinel.Rotation, current).IsWithinTolerance)
                    return $"Unsent seek lost the sentinel for {_row.targets[i].child}.";
                TestContext.WriteLine($"unsent wait preserved {_row.targets[i].child} "
                    + PoseText(current.Position, current.Rotation));
            }
            return null;
        }

        private IEnumerator WaitForDispatch(Stopwatch clock, string scope, ulong highWater, ulong sequence,
            long effectiveNs, ReplayPoseControl control)
        {
            var cursor = _fixture.Cursor;
            while (clock.Elapsed.TotalSeconds < ReplayPoseCursor.BudgetSeconds)
            {
                yield return cursor.ReadState(clock);
                var state = cursor.State;
                _openProblem = StatusProblem(state, "Opening");
                if (_openProblem != null)
                    yield break;

                if (state.sceneProgress.scope != scope)
                {
                    _openProblem = "Replay scope changed while awaiting dispatch.";
                    yield break;
                }

                if (!Claim.HasValue && ReplayPoseClaim.TryClaim(state.sceneProgress, scope, highWater,
                        sequence, effectiveNs, out var claimed))
                {
                    Claim = claimed;
                    TestContext.WriteLine($"Claim GET {cursor.Status}: {cursor.Response}");
                }

                if (Claim.HasValue)
                {
                    _openProblem = Claim.Value.AdmissionProblem(state.sceneProgress);
                    if (_openProblem != null)
                        yield break;

                    var dispatch = state.sceneProgress.lastDispatched;
                    if (dispatch?.Identifies(Claim.Value.Id, sequence, effectiveNs) == true)
                    {
                        _openProblem = Claim.Value.DispatchProblem(state.sceneProgress);
                        if (_openProblem == null)
                            ArmObservation(dispatch.messageCount, effectiveNs, control);
                        TestContext.WriteLine($"Opening GET {cursor.Status}: {cursor.Response}");
                        yield break;
                    }
                }

                yield return null;
            }

            _openProblem = $"Matching dispatch was not observed within the budget. Last GET {cursor.Status}: {cursor.Response}";
        }

        private void ArmObservation(int messageCount, long effectiveNs, ReplayPoseControl control)
        {
            _messageCount = messageCount;
            FrameSeen = Time.frameCount;
            TestContext.WriteLine($"Fseen={FrameSeen} {Claim.Value}");
            var driftTarget = control == ReplayPoseControl.DriftAtSecondFrame ? _fixture.Targets[0] : null;
            Action afterFirstRead = control == ReplayPoseControl.CompetingLocalSeek
                ? () => _fixture.Manager.Runtime.ReplaySeek((ulong)effectiveNs)
                : null;

            _fixture.Writer.ArmReplayPoseFrames(FrameSeen + 1, driftTarget);
            _fixture.Observer.ArmReplayPoseObservation(FrameSeen, _fixture.Writer, _fixture.Targets, afterFirstRead);
        }

        private string RecordFrameErrors()
        {
            string problem = null;
            foreach (var frame in Frames)
            {
                for (var i = 0; i < frame.Poses.Length; i++)
                {
                    var expected = _row.targets[i];
                    var pose = frame.Poses[i];
                    var checkpoint = $"afterFixtureLateUpdate frame={frame.Frame} writerFrame={frame.WriterFrame}"
                        + $" writerStamp={frame.WriterStamp} observerStamp={frame.ObserverStamp} child={expected.child}"
                        + $" target={pose.TargetId} parent={pose.ParentId} channel={expected.channelId} topic={expected.topic}";
                    if (!pose.SharesBinding(_sentinels[i]))
                        problem ??= $"Transform binding changed for {expected.child}.";
                    if (!expected.hasReference)
                    {
                        TestContext.WriteLine($"{checkpoint} observed={PoseText(pose.Position, pose.Rotation)} reference missing");
                        problem ??= $"Missing reference for {expected.child}.";
                        continue;
                    }

                    var error = ReplayPoseError.Measure(expected.position, expected.rotation, pose);
                    _errors.Add((frame.Frame, i, error));
                    TestContext.WriteLine($"{checkpoint} sourceNs={expected.sourceNs}"
                        + $" expected={PoseText(expected.position, expected.rotation)}"
                        + $" observed={PoseText(pose.Position, pose.Rotation)} error={ErrorText(error)}");
                    if (!error.IsValid)
                        problem ??= $"Invalid pose measurement for {expected.child}.";
                }
            }
            return problem;
        }

        private string ClosingBindingProblem()
        {
            for (var i = 0; i < _fixture.Targets.Length; i++)
            {
                var target = _fixture.Targets[i];
                if (!ReplayPoseReading.BelongsToControlledHierarchy(target) || target.parent == null
                    || target.GetInstanceID() != _sentinels[i].TargetId
                    || target.parent.GetInstanceID() != _sentinels[i].ParentId)
                    return $"Closing transform binding or writer changed for {_row.targets[i].child}.";
            }
            return null;
        }

        private void LogBatches()
        {
            BatchCount = _fixture.Batches.Count;
            foreach (var batch in _fixture.Batches)
                TestContext.WriteLine($"Scene batch source={batch.Source} timeNs={batch.BatchLogTimeNs}"
                    + $" session={batch.ReplaySessionId} messages={batch.MessageCount}");
        }

        private string BatchProblem(long effectiveNs)
        {
            if (BatchCount != 1)
                return $"Expected one scene snapshot, observed {BatchCount} scene batches.";
            var batch = _fixture.Batches[0];
            return batch.Source == "Snapshot" && batch.BatchLogTimeNs == (ulong)effectiveNs
                   && batch.MessageCount == _messageCount
                ? null : "Scene batch does not identify the receipt's snapshot.";
        }

        private string StatusProblem(ReplayPoseCursorState state, string stage) =>
            state == null ? $"{stage} GET unavailable: {_fixture.Cursor.Response}" : state.PausedStateProblem(_fixture.Reference);

        private void FinishInconclusive(string reason)
        {
            Reason = reason;
            TestContext.WriteLine($"Verdict inconclusive: {reason}");
        }

        private static string PoseText(Vector3 position, Quaternion rotation) =>
            $"p={position.ToString("F6")} q={rotation.ToString("F6")}";

        private static string ErrorText(ReplayPoseError error) =>
            FormattableString.Invariant($"{error.PositionMetres:F6} m / {error.RotationDegrees:F6} deg");
    }
}
