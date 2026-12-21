using System;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_21Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-21 Tests ---");
            _passed = 0;

            VerifyPendingRegistrationsUseSetAndDrainBuffer();
            VerifySchedulerUsesCachedTopicMetadata();
            VerifyUpdateUsesSingleMonoBehaviourCast();
            VerifyRegistry();

            Console.WriteLine("Phase 164-21: " + _passed + " checks passed.\n");
        }

        private static void VerifyPendingRegistrationsUseSetAndDrainBuffer()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var register = PhaseValidationSourceHelpers.SourceMethod(source, "public static void RegisterSource");

            Check(!register.Contains("Pending.Contains(source)", StringComparison.Ordinal),
                "164-21A-2: FoxRun source registration avoids linear Pending.Contains lookup");
        }

        private static void VerifySchedulerUsesCachedTopicMetadata()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var tryPublish = PhaseValidationSourceHelpers.SourceMethod(source, "private void TryPublishScheduled");

            Check(!tryPublish.Contains("source.FoxgloveLog_GetTopic(topicIndex)", StringComparison.Ordinal),
                "164-21B-2: scheduled publish path avoids uncached FoxgloveLog_GetTopic lookup");
        }

        private static void VerifyUpdateUsesSingleMonoBehaviourCast()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var update = PhaseValidationSourceHelpers.SourceMethod(source, "private void Update");

            Check(Count(update, "is MonoBehaviour") <= 1,
                "164-21C-1: Update performs at most one direct MonoBehaviour type-test per source");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var defaultFlags = PhaseValidationRegistry.DefaultValidations(false)
                .Select(item => item.Flag)
                .ToHashSet(StringComparer.Ordinal);
            Check(registry.Contains("\"--phase164-21\"", StringComparison.Ordinal)
                  && defaultFlags.Contains("--phase164-14")
                  && defaultFlags.Contains("--phase164-21"),
                "164-21D-1: both maintained publish selectors execute in the default validation lane");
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
