using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_18Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-18 Tests ---");
            _passed = 0;

            VerifyRigidWorldToLocalHelperIsUsed();
            VerifySpinningScanPatternPrecomputesTrigTables();
            VerifySchedulerAvoidsPerTickCrossingList();
            VerifyBuildJobUsesDirectPerRayMetadataReads();
            VerifyRegistry();

            Console.WriteLine("Phase 164-18: " + _passed + " checks passed.\n");
        }

        private static void VerifyRigidWorldToLocalHelperIsUsed()
        {
            // 164-18A-1..3 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifySpinningScanPatternPrecomputesTrigTables()
        {
            // 164-18B-3 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifySchedulerAvoidsPerTickCrossingList()
        {
            // 164-18C-1..2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyBuildJobUsesDirectPerRayMetadataReads()
        {
            // 164-18D-1 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-18F-1 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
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
