using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_47Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-47 Tests ---");
            _passed = 0;

            VerifyReplayEngineScratchState();
            VerifyReplayPropertyCacheConcurrentHits();
            VerifyMcapTestFixtureReuse();
            VerifyRegistry();

            Console.WriteLine("Phase 164-47: " + _passed + " checks passed.\n");
        }

        private static void VerifyReplayEngineScratchState()
        {
            // 164-47A-1..2 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyReplayPropertyCacheConcurrentHits()
        {
            // 164-47B-1 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyMcapTestFixtureReuse()
        {
            // 164-47C-1..2 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-47D-1..2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests and BinaryEncodingServicesReplayAndDescriptorContractsTests.
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.SourceMethod(source, signature);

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
