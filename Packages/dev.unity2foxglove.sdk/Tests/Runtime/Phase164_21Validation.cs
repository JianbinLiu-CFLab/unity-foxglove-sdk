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
            // 164-21A-2 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifySchedulerUsesCachedTopicMetadata()
        {
            // 164-21B-2 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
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
            // Source registry string check migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
            var defaultFlags = PhaseValidationRegistry.DefaultValidations(false)
                .Select(item => item.Flag)
                .ToHashSet(StringComparer.Ordinal);
            Check(defaultFlags.Contains("--phase164-14")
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
