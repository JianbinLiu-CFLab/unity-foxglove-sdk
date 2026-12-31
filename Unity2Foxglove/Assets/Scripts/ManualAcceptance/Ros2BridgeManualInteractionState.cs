// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;

namespace Unity2Foxglove.ManualAcceptance
{
    internal enum Ros2BridgeManualStep
    {
        WaitingForProviderOrExternalA,
        ReadyToPublishLocalB,
        WaitingForAutomatedBAndPeerEvidence,
        ReadyToComplete,
        CompletedKeepPlayRunning,
    }

    internal readonly struct Ros2BridgeManualInteraction
    {
        internal Ros2BridgeManualInteraction(
            Ros2BridgeManualStep step,
            bool canRequestLocalB,
            bool canRequestComplete)
        {
            Step = step;
            CanRequestLocalB = canRequestLocalB;
            CanRequestComplete = canRequestComplete;
        }

        internal Ros2BridgeManualStep Step { get; }
        internal bool CanRequestLocalB { get; }
        internal bool CanRequestComplete { get; }
    }

    internal sealed class Ros2BridgeFanoutFailureObservation
    {
        internal bool ReadyBeforeInjection { get; private set; }
        internal bool FailureObservedAfterInjection { get; private set; }

        internal void ResetForRun()
        {
            ReadyBeforeInjection = false;
            FailureObservedAfterInjection = false;
        }

        internal void Observe(
            bool failureInjected,
            bool providerReady)
        {
            if (!failureInjected)
            {
                if (providerReady)
                    ReadyBeforeInjection = true;
                return;
            }

            if (ReadyBeforeInjection && !providerReady)
                FailureObservedAfterInjection = true;
        }
    }

    internal sealed class Ros2BridgeManualInteractionState
    {
        internal bool ExternalAObserved { get; private set; }
        internal bool LocalBRequested { get; private set; }
        internal bool CompleteRequested { get; private set; }

        internal static bool IsExpectedExternalInput(
            string message,
            string tokenHash)
        {
            if (string.IsNullOrEmpty(message)
                || string.IsNullOrEmpty(tokenHash)
                || tokenHash.Length < 12)
            {
                return false;
            }

            var prefix = "phase186:" + tokenHash.Substring(0, 12) + ":";
            const string suffix = ":external-a";
            if (!message.StartsWith(prefix, StringComparison.Ordinal)
                || !message.EndsWith(suffix, StringComparison.Ordinal))
            {
                return false;
            }

            var sequenceLength =
                message.Length - prefix.Length - suffix.Length;
            return sequenceLength > 0
                   && long.TryParse(
                       message.Substring(prefix.Length, sequenceLength),
                       NumberStyles.None,
                       CultureInfo.InvariantCulture,
                       out _);
        }

        internal void ResetForRun()
        {
            ExternalAObserved = false;
            LocalBRequested = false;
            CompleteRequested = false;
        }

        internal void ObserveGeneratedTick(
            bool manual,
            long appliedBeforeTick,
            long appliedAfterTick,
            bool hasObservedExternalInput)
        {
            if (manual
                && appliedAfterTick > appliedBeforeTick
                && hasObservedExternalInput)
            {
                ExternalAObserved = true;
            }
        }

        internal Ros2BridgeManualInteraction Evaluate(
            bool manual,
            bool contextValid,
            bool terminal,
            bool publishReady,
            bool subscribeReady,
            bool canComplete)
        {
            if (terminal || CompleteRequested)
            {
                return new Ros2BridgeManualInteraction(
                    Ros2BridgeManualStep.CompletedKeepPlayRunning,
                    canRequestLocalB: false,
                    canRequestComplete: false);
            }

            var readyForLocalB = manual
                                 && contextValid
                                 && publishReady
                                 && subscribeReady
                                 && ExternalAObserved
                                 && !LocalBRequested;
            if (readyForLocalB)
            {
                return new Ros2BridgeManualInteraction(
                    Ros2BridgeManualStep.ReadyToPublishLocalB,
                    canRequestLocalB: true,
                    canRequestComplete: false);
            }

            if (manual && contextValid && LocalBRequested && canComplete)
            {
                return new Ros2BridgeManualInteraction(
                    Ros2BridgeManualStep.ReadyToComplete,
                    canRequestLocalB: false,
                    canRequestComplete: true);
            }

            return new Ros2BridgeManualInteraction(
                manual && contextValid && LocalBRequested
                    ? Ros2BridgeManualStep.WaitingForAutomatedBAndPeerEvidence
                    : Ros2BridgeManualStep.WaitingForProviderOrExternalA,
                canRequestLocalB: false,
                canRequestComplete: false);
        }

        internal bool TryRequestLocalB(Ros2BridgeManualInteraction interaction)
        {
            if (!interaction.CanRequestLocalB || LocalBRequested)
                return false;
            LocalBRequested = true;
            return true;
        }

        internal bool TryRequestComplete(Ros2BridgeManualInteraction interaction)
        {
            if (!interaction.CanRequestComplete || CompleteRequested)
                return false;
            CompleteRequested = true;
            return true;
        }
    }
}
