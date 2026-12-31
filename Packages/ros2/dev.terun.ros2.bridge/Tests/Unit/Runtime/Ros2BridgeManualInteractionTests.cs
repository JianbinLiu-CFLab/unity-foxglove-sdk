// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity2Foxglove.ManualAcceptance;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed class Ros2BridgeManualInteractionTests
    {
        [Fact]
        public void ManualStepsAdvanceOnlyThroughExternalAThenBThenPeerEvidence()
        {
            var state = new Ros2BridgeManualInteractionState();

            Assert.Equal(
                Ros2BridgeManualStep.WaitingForProviderOrExternalA,
                Evaluate(state).Step);

            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 0,
                appliedAfterTick: 1,
                hasObservedExternalInput: true);
            var publish = Evaluate(state);
            Assert.Equal(Ros2BridgeManualStep.ReadyToPublishLocalB, publish.Step);
            Assert.True(state.TryRequestLocalB(publish));

            Assert.Equal(
                Ros2BridgeManualStep.WaitingForAutomatedBAndPeerEvidence,
                Evaluate(state).Step);

            var complete = Evaluate(state, canComplete: true);
            Assert.Equal(Ros2BridgeManualStep.ReadyToComplete, complete.Step);
            Assert.True(state.TryRequestComplete(complete));

            Assert.Equal(
                Ros2BridgeManualStep.CompletedKeepPlayRunning,
                Evaluate(state, canComplete: true).Step);
        }

        [Theory]
        [InlineData(false, true, false, true, true, true)]
        [InlineData(true, false, false, true, true, true)]
        [InlineData(true, true, true, true, true, true)]
        [InlineData(true, true, false, false, true, true)]
        [InlineData(true, true, false, true, false, true)]
        [InlineData(true, true, false, true, true, false)]
        public void LocalBRejectsEveryMissingPrerequisite(
            bool manual,
            bool contextValid,
            bool terminal,
            bool publishReady,
            bool subscribeReady,
            bool observeExternalA)
        {
            var state = new Ros2BridgeManualInteractionState();
            state.ObserveGeneratedTick(
                manual: manual,
                appliedBeforeTick: 0,
                appliedAfterTick: observeExternalA ? 1 : 0,
                hasObservedExternalInput: observeExternalA);

            var interaction = state.Evaluate(
                manual,
                contextValid,
                terminal,
                publishReady,
                subscribeReady,
                canComplete: false);

            Assert.False(interaction.CanRequestLocalB);
            Assert.False(state.TryRequestLocalB(interaction));
            Assert.False(state.LocalBRequested);
        }

        [Fact]
        public void LocalBRequestIsUnchangedByEarlyAndDuplicateActions()
        {
            var state = new Ros2BridgeManualInteractionState();

            Assert.False(state.TryRequestLocalB(Evaluate(state)));
            Assert.False(state.LocalBRequested);

            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 0,
                appliedAfterTick: 1,
                hasObservedExternalInput: true);
            var ready = Evaluate(state);
            Assert.True(state.TryRequestLocalB(ready));
            Assert.True(state.LocalBRequested);

            Assert.False(state.TryRequestLocalB(Evaluate(state)));
            Assert.True(state.LocalBRequested);
        }

        [Fact]
        public void CompleteUsesPostBEvidenceAndIsOneShot()
        {
            var state = new Ros2BridgeManualInteractionState();
            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 0,
                appliedAfterTick: 1,
                hasObservedExternalInput: true);
            Assert.True(state.TryRequestLocalB(Evaluate(state)));

            Assert.False(state.TryRequestComplete(Evaluate(state)));
            Assert.False(state.CompleteRequested);

            var ready = Evaluate(state, canComplete: true);
            Assert.True(state.TryRequestComplete(ready));
            Assert.True(state.CompleteRequested);

            Assert.False(state.TryRequestComplete(Evaluate(state, canComplete: true)));
            Assert.True(state.CompleteRequested);
        }

        [Fact]
        public void ExternalAOnlyLatchesAfterAnObservedAppliedManualTickAndResets()
        {
            var state = new Ros2BridgeManualInteractionState();

            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 0,
                appliedAfterTick: 0,
                hasObservedExternalInput: true);
            Assert.False(state.ExternalAObserved);

            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 0,
                appliedAfterTick: 1,
                hasObservedExternalInput: false);
            Assert.False(state.ExternalAObserved);

            state.ObserveGeneratedTick(
                manual: false,
                appliedBeforeTick: 0,
                appliedAfterTick: 1,
                hasObservedExternalInput: true);
            Assert.False(state.ExternalAObserved);

            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 1,
                appliedAfterTick: 1,
                hasObservedExternalInput: true);
            Assert.False(state.ExternalAObserved);

            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 1,
                appliedAfterTick: 2,
                hasObservedExternalInput: true);
            Assert.True(state.ExternalAObserved);

            state.ObserveGeneratedTick(
                manual: true,
                appliedBeforeTick: 2,
                appliedAfterTick: 2,
                hasObservedExternalInput: false);
            Assert.True(state.ExternalAObserved);

            state.ResetForRun();
            Assert.False(state.ExternalAObserved);
            Assert.False(state.LocalBRequested);
            Assert.False(state.CompleteRequested);
        }

        [Theory]
        [InlineData("phase186:0123456789ab:7:external-a", true)]
        [InlineData("prefix:external-a:suffix", false)]
        [InlineData("phase186:0123456789ab:7:not-external-a", false)]
        [InlineData("phase186:ffffffffffff:7:external-a", false)]
        [InlineData("phase186:0123456789ab:not-a-sequence:external-a", false)]
        public void ExternalInputRequiresExactTokenScopedWireValue(
            string message,
            bool expected)
        {
            Assert.Equal(
                expected,
                Ros2BridgeManualInteractionState.IsExpectedExternalInput(
                    message,
                    "0123456789abcdef0123456789abcdef"));
        }

        [Fact]
        public void FanoutFailureEvidenceRejectsProviderThatWasNeverReady()
        {
            var observation = new Ros2BridgeFanoutFailureObservation();

            observation.Observe(
                failureInjected: false,
                providerReady: false);
            observation.Observe(
                failureInjected: true,
                providerReady: false);

            Assert.False(observation.ReadyBeforeInjection);
            Assert.False(observation.FailureObservedAfterInjection);
        }

        [Fact]
        public void FanoutFailureEvidenceRequiresReadyThenPostInjectionFailure()
        {
            var observation = new Ros2BridgeFanoutFailureObservation();

            observation.Observe(
                failureInjected: false,
                providerReady: true);
            observation.Observe(
                failureInjected: true,
                providerReady: true);
            Assert.True(observation.ReadyBeforeInjection);
            Assert.False(observation.FailureObservedAfterInjection);

            observation.Observe(
                failureInjected: true,
                providerReady: false);
            Assert.True(observation.FailureObservedAfterInjection);

            observation.ResetForRun();
            Assert.False(observation.ReadyBeforeInjection);
            Assert.False(observation.FailureObservedAfterInjection);
        }

        private static Ros2BridgeManualInteraction Evaluate(
            Ros2BridgeManualInteractionState state,
            bool canComplete = false)
            => state.Evaluate(
                manual: true,
                contextValid: true,
                terminal: false,
                publishReady: true,
                subscribeReady: true,
                canComplete: canComplete);
    }
}
