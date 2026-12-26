using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_19Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-19 Tests ---");
            _passed = 0;

            VerifyCdrWriterHotPathOptimizations();
            VerifyGeneratedSerializersUseCapacityHints();
            VerifyGeometryWritersExposeUncheckedInternalPath();
            VerifyRegistry();

            Console.WriteLine("Phase 164-19: " + _passed + " checks passed.\n");
        }

        private static void VerifyCdrWriterHotPathOptimizations()
        {
            // 164-19A-1..3 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyGeneratedSerializersUseCapacityHints()
        {
            // 164-19B-1..3 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests, test_cdr_capacity_hint_contracts.py, and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyGeometryWritersExposeUncheckedInternalPath()
        {
            // 164-19C-1..2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.CdrWriterCapacityHintAndUncheckedGeometryContractsHold.
        }

        private static void VerifyRegistry()
        {
            // 164-19D-1..2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests and HarnessCdrTimelineAndDataLoaderStructuralContractTests.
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
