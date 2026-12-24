using System;
using System.Linq;
using Unity.FoxgloveSDK.Util;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_14Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-14 Tests ---");
            _passed = 0;

            VerifyWarningDedupUsesIntegerKeysForFallbacks();
            VerifyFoxRunHubCachesTopicMetadata();
            VerifyRegistry();

            Console.WriteLine("Phase 164-14: " + _passed + " checks passed.\n");
        }

        private static void VerifyWarningDedupUsesIntegerKeysForFallbacks()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.Publishing.cs");
            var fallback = PhaseValidationSourceHelpers.SourceMethod(source, "private void WarnIfEncodingFallback");
            var mismatch = PhaseValidationSourceHelpers.SourceMethod(source, "private void WarnEncodingMismatch");

            Check(!fallback.Contains("$\"fallback:", StringComparison.Ordinal),
                "164-14B-2: encoding fallback dedupe avoids interpolated string keys");
            Check(!mismatch.Contains("$\"mismatch:", StringComparison.Ordinal),
                "164-14B-3: encoding mismatch dedupe avoids interpolated string keys");
        }

        private static void VerifyFoxRunHubCachesTopicMetadata()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var scheduled = PhaseValidationSourceHelpers.SourceMethod(source, "private void TryPublishScheduled");

            Check(!scheduled.Contains("FoxgloveLog_GetTopic(topicIndex)", StringComparison.Ordinal),
                "164-14C-3: scheduled FoxRun publish path avoids per-frame topic metadata dispatch");

            var state = default(FixedRatePublishState);
            var first = FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref state, false);
            var beforeDue = FixedRatePublishScheduler.ShouldPublish(0.05d, 10f, ref state, false);
            var due = FixedRatePublishScheduler.ShouldPublish(0.1d, 10f, ref state, false);
            Check(first && !beforeDue && due,
                "164-14C-6: fixed-rate cadence probe publishes on first use and at the due boundary");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var defaultFlags = PhaseValidationRegistry.DefaultValidations(false)
                .Select(item => item.Flag)
                .ToHashSet(StringComparer.Ordinal);
            Check(registry.Contains("\"--phase164-14\"", StringComparison.Ordinal)
                  && defaultFlags.Contains("--phase164-14"),
                "164-14E-1: Phase164-14 executes in the default validation lane");
        }

        private static int Count(string value, string needle)
        {
            var count = 0;
            var offset = 0;
            while ((offset = value.IndexOf(needle, offset, StringComparison.Ordinal)) >= 0)
            {
                count++;
                offset += needle.Length;
            }

            return count;
        }

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
