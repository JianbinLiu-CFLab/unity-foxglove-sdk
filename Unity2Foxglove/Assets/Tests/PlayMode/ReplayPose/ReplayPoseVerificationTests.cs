using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("ReplayPoseVerification")]
    public sealed class ReplayPoseVerificationTests
    {
        private ReplayPoseFixture _fixture;

        [UnityTearDown]
        public IEnumerator ReleaseReplayPoseFixture()
        {
            if (_fixture != null)
                yield return _fixture.StopReplayPoseScene();
            _fixture = null;
        }

        [UnityTest]
        public IEnumerator CursorBridgeProvidesScopedIdleStateBeforeFirstSeek()
        {
            yield return StartFixture(entryCheck: true);
            var state = _fixture.Cursor.State;
            Assert.That(state.sceneProgress.scope, Is.Not.Empty);
            Assert.That(state.sceneProgress.latestAccepted?.id, Is.Null.Or.Empty);
            Assert.That(state.sceneProgress.lastDispatched?.id, Is.Null.Or.Empty);
        }

        [UnityTest]
        public IEnumerator SparseExactAndClampedSeeksRecoverNamedLocalPoses()
        {
            yield return StartFixture();
            foreach (var rowName in new[] { "gap", "exact", "clamped" })
            {
                var row = _fixture.Reference.Row(rowName);
                var attempt = new ReplayPoseAttempt(_fixture, rowName);
                yield return attempt.Observe();
                Assert.That(attempt.Verdict, Is.EqualTo(ReplayPoseVerdict.Matched), attempt.Reason);
                Assert.That(attempt.Claim.Value.TargetNs, Is.EqualTo(row.effectiveNs));
                Assert.That(attempt.BatchCount, Is.EqualTo(1));
                Assert.That(attempt.Errors.Count, Is.EqualTo(2 * row.targets.Length));

                if (rowName == "gap")
                {
                    var expected = row.targets[0].rotation;
                    var oppositeSign = new Quaternion(-expected.x, -expected.y, -expected.z, -expected.w);
                    var observed = attempt.Frames[0].Poses[0].Rotation;
                    Assert.That(ReplayPoseError.AngleDegrees(expected, observed),
                        Is.LessThanOrEqualTo(ReplayPoseError.RotationLimitDegrees));
                    Assert.That(ReplayPoseError.AngleDegrees(oppositeSign, observed),
                        Is.LessThanOrEqualTo(ReplayPoseError.RotationLimitDegrees));
                }
            }

            var missing = new ReplayPoseAttempt(_fixture, "missing");
            yield return missing.Observe();
            Assert.That(missing.Verdict, Is.EqualTo(ReplayPoseVerdict.Inconclusive));
            Assert.That(missing.Reason, Does.Contain("Missing reference"));
            Assert.That(missing.BatchCount, Is.EqualTo(1));
            Assert.That(missing.ClosingState.sceneProgress.lastDispatched.messageCount, Is.Positive);
        }

        [UnityTest]
        public IEnumerator RepeatedTargetRequiresNewAdmissionAndRestoresBothSentinelsAgain()
        {
            yield return StartFixture();
            var first = new ReplayPoseAttempt(_fixture, "gap");
            yield return first.Observe();
            Assert.That(first.Verdict, Is.EqualTo(ReplayPoseVerdict.Matched), first.Reason);

            var second = new ReplayPoseAttempt(_fixture, "gap");
            yield return second.Observe(ReplayPoseControl.HoldUnsent);
            Assert.That(second.Verdict, Is.EqualTo(ReplayPoseVerdict.Matched), second.Reason);
            Assert.That(second.Claim.Value.Scope, Is.EqualTo(first.Claim.Value.Scope));
            Assert.That(second.Claim.Value.TargetNs, Is.EqualTo(first.Claim.Value.TargetNs));
            Assert.That(second.Claim.Value.Id, Is.GreaterThan(first.Claim.Value.Id));
            Assert.That(second.FrameSeen, Is.GreaterThan(first.Frames[1].Frame));
        }

        [UnityTest]
        public IEnumerator DriftAfterDispatchIsDetectedInTheSecondOrderedFrame()
        {
            yield return StartFixture();
            var attempt = new ReplayPoseAttempt(_fixture, "gap");
            yield return attempt.Observe(ReplayPoseControl.DriftAtSecondFrame);
            Assert.That(attempt.Verdict, Is.EqualTo(ReplayPoseVerdict.Different), attempt.Reason);
            var outside = attempt.Errors.Where(reading => !reading.Error.IsWithinTolerance).ToArray();
            Assert.That(outside.Length, Is.EqualTo(1));
            Assert.That(outside[0].Frame, Is.EqualTo(attempt.FrameSeen + 2));
            Assert.That(outside[0].TargetIndex, Is.Zero);
            Assert.That(outside[0].Error.PositionMetres, Is.EqualTo(0.020d).Within(0.00001d));
            Assert.That(attempt.Claim.Value.DispatchProblem(attempt.ClosingState.sceneProgress), Is.Null);
        }

        [UnityTest]
        public IEnumerator SnapshotWithWrongBindingLeavesTheNamedTargetDifferent()
        {
            yield return StartFixture(bindDecoy: true);
            var attempt = new ReplayPoseAttempt(_fixture, "gap");
            yield return attempt.Observe();
            Assert.That(attempt.Verdict, Is.EqualTo(ReplayPoseVerdict.Different), attempt.Reason);
            Assert.That(attempt.Errors.Count, Is.EqualTo(4));
            var sentinel = attempt.SentinelForTarget(0);
            foreach (var frame in attempt.Frames)
            {
                var namedPose = frame.Poses[0];
                Assert.That(ReplayPoseError.Measure(sentinel.Position, sentinel.Rotation, namedPose).IsWithinTolerance,
                    Is.True, $"Named target changed from its sentinel at frame {frame.Frame}.");
            }
            foreach (var reading in attempt.Errors)
            {
                if (reading.TargetIndex == 0)
                    Assert.That(reading.Error.ExceedsBothTolerances, Is.True);
                else
                    Assert.That(reading.Error.IsWithinTolerance, Is.True);
            }
        }

        [UnityTest]
        public IEnumerator LocalSeekInvalidatesTheWindowEvenWhenTheReceiptStaysVisible()
        {
            yield return StartFixture();
            var attempt = new ReplayPoseAttempt(_fixture, "gap");
            yield return attempt.Observe(ReplayPoseControl.CompetingLocalSeek);
            Assert.That(attempt.Verdict, Is.EqualTo(ReplayPoseVerdict.Inconclusive));
            Assert.That(attempt.Reason, Does.Contain("observed 2 scene batches"));
            Assert.That(attempt.ClosingState.playing, Is.False);
            Assert.That(attempt.Claim.Value.DispatchProblem(attempt.ClosingState.sceneProgress), Is.Null);
            foreach (var batch in _fixture.Batches)
            {
                Assert.That(batch.Source, Is.EqualTo("Snapshot"));
                Assert.That(batch.BatchLogTimeNs, Is.EqualTo((ulong)attempt.Claim.Value.TargetNs));
            }
        }

        [UnityTest]
        public IEnumerator SupersedingSeekAtTheSameTimeCannotCertifyTheFirstObservation()
        {
            yield return StartFixture();
            var attempt = new ReplayPoseAttempt(_fixture, "gap");
            yield return attempt.Observe(ReplayPoseControl.SupersedingSeek);
            Assert.That(attempt.Errors.Count, Is.EqualTo(4));
            Assert.That(attempt.Errors.All(reading => reading.Error.IsWithinTolerance), Is.True);
            Assert.That(attempt.Verdict, Is.EqualTo(ReplayPoseVerdict.Inconclusive));
            Assert.That(attempt.Reason, Does.Contain("superseded"));
            var closing = attempt.ClosingState.sceneProgress.latestAccepted;
            Assert.That(closing.TryServerId(out var newerId), Is.True);
            Assert.That(newerId, Is.GreaterThan(attempt.Claim.Value.Id));
            Assert.That(closing.targetTime.IsAt(attempt.Claim.Value.TargetNs), Is.True);
        }

        [UnityTest]
        public IEnumerator SameFileReloadRetiresAnAlreadyMeasuredObservation()
        {
            yield return StartFixture();
            var attempt = new ReplayPoseAttempt(_fixture, "gap");
            yield return attempt.Observe(ReplayPoseControl.ReloadBeforeClosing);
            Assert.That(attempt.Errors.Count, Is.EqualTo(4));
            Assert.That(attempt.Errors.All(reading => reading.Error.IsWithinTolerance), Is.True);
            Assert.That(attempt.Verdict, Is.EqualTo(ReplayPoseVerdict.Inconclusive));
            Assert.That(attempt.Reason, Does.Contain("generation"));
            Assert.That(attempt.ClosingState.sceneProgress.scope, Is.Not.EqualTo(attempt.Claim.Value.Scope));
        }

        [UnityTest]
        public IEnumerator SimulationDrivenObjectIsOutsideTheObservationContract()
        {
            yield return StartFixture(addPhysics: true);
            var attempt = new ReplayPoseAttempt(_fixture, "gap");
            yield return attempt.Observe();
            Assert.That(attempt.Verdict, Is.EqualTo(ReplayPoseVerdict.Inconclusive));
            Assert.That(attempt.Reason, Does.Contain("Unsupported transform writer"));
            Assert.That(attempt.Frames, Is.Empty);
        }

        [TestCase("olderDispatch", "Matching dispatch is missing")]
        [TestCase("nullProgress", "Replay scope changed")]
        [TestCase("emptySnapshot", "nonempty snapshot")]
        [TestCase("receiptIssue", "Receipt issue")]
        public void ScriptedProgressCannotConfirmAnIncompleteReceipt(string scenario, string expectedReason)
        {
            const ulong claimedId = 9_007_199_254_740_993;
            const ulong sequence = 8;
            const long targetNs = 12_500_000_000;
            var current = new ReplayPoseCursorRecord
            {
                id = "9007199254740993",
                sequence = "8",
                targetTime = new ReplayPoseWireTime(targetNs),
                path = "snapshot",
                messageCount = 2
            };
            var progress = new ReplayPoseCursorProgress { scope = "fixture", latestAccepted = current, lastDispatched = current };
            Assert.That(ReplayPoseClaim.TryClaim(progress, "fixture", claimedId - 1, sequence, targetNs, out var claim),
                Is.True);
            Assert.That(claim.DispatchProblem(progress), Is.Null);

            switch (scenario)
            {
                case "olderDispatch":
                    progress.lastDispatched = new ReplayPoseCursorRecord
                    {
                        id = "9007199254740992",
                        sequence = "7",
                        targetTime = new ReplayPoseWireTime(targetNs),
                        path = "snapshot",
                        messageCount = 2
                    };
                    break;
                case "nullProgress":
                    progress = null;
                    break;
                case "emptySnapshot":
                    current.messageCount = 0;
                    break;
                case "receiptIssue":
                    progress.issue = new ReplayPoseCursorIssue { id = current.id, code = "queueFull" };
                    break;
            }
            Assert.That(claim.DispatchProblem(progress), Does.Contain(expectedReason));
        }

        [Test]
        public void QuaternionComparisonPreservesNearBoundaryPrecision()
        {
            var inside = Quaternion.AngleAxis(0.0999f, Vector3.up);
            var outside = Quaternion.AngleAxis(0.1001f, Vector3.up);
            Assert.That(ReplayPoseError.AngleDegrees(Quaternion.identity, inside),
                Is.LessThanOrEqualTo(ReplayPoseError.RotationLimitDegrees));
            Assert.That(ReplayPoseError.AngleDegrees(Quaternion.identity, outside),
                Is.GreaterThan(ReplayPoseError.RotationLimitDegrees));
            Assert.That(double.IsNaN(ReplayPoseError.AngleDegrees(Quaternion.identity, default)), Is.True);
        }

        [Test]
        public void RotationOnlyMismatchCannotPassPoseTolerance()
        {
            var inside = ReplayPoseError.Measure(
                Vector3.zero,
                Quaternion.identity,
                Vector3.zero,
                Quaternion.AngleAxis(0.0999f, Vector3.up));

            var outside = ReplayPoseError.Measure(
                Vector3.zero,
                Quaternion.identity,
                Vector3.zero,
                Quaternion.AngleAxis(0.1001f, Vector3.up));

            Assert.That(inside.IsWithinTolerance, Is.True);
            Assert.That(outside.IsValid, Is.True);
            Assert.That(outside.PositionMetres, Is.Zero);
            Assert.That(outside.IsWithinTolerance, Is.False);
        }

        [Test]
        public void RepeatedFrameAndMissingWriterStampAreIncompleteEvidence()
        {
            var first = new ReplayPoseFrame(13, 13, 1, 2, null);
            var second = new ReplayPoseFrame(14, 14, 3, 4, null);
            var missingWriter = new ReplayPoseFrame(14, -1, 0, 4, null);
            Assert.That(ReplayPoseFrame.IsOrderedPair(new[] { first, second }, 12), Is.True);
            Assert.That(ReplayPoseFrame.IsOrderedPair(new[] { first, first }, 12), Is.False);
            Assert.That(ReplayPoseFrame.IsOrderedPair(new[] { first, missingWriter }, 12), Is.False);
        }

        private IEnumerator StartFixture(bool entryCheck = false, bool bindDecoy = false, bool addPhysics = false)
        {
            _fixture = new ReplayPoseFixture();
            yield return _fixture.StartReplayPoseScene(bindDecoy, addPhysics);
            if (_fixture.StartupProblem == null)
                yield break;
            if (entryCheck)
                Assert.Fail(_fixture.StartupProblem);
            Assert.Ignore($"NOT_RUN: {_fixture.StartupProblem}");
        }
    }
}
