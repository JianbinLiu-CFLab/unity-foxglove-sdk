using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_44Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-44 Tests ---");
            _passed = 0;

            VerifyRegistryDispatchUsesFlagIndex();
            VerifySharedHelpersAvoidExtraLookupsAndAllocations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-44: " + _passed + " checks passed.\n");
        }

        private static void VerifyRegistryDispatchUsesFlagIndex()
        {
            // 164-44A-1..3 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifySharedHelpersAvoidExtraLookupsAndAllocations()
        {
            // 164-44C-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-44D-1..2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests and RuntimeHarnessAndValidationCacheContractsTests.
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
