using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_46Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-46 Tests ---");
            _passed = 0;

            VerifySessionOptimizationContracts();
            VerifyRegistry();

            Console.WriteLine("Phase 164-46: " + _passed + " checks passed.\n");
        }

        private static void VerifySessionOptimizationContracts()
        {
            // 164-46A-1..4 and 164-46C-2 migrated to McapReplayRemoteAndDecodeRegistryContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-46C-1 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.RequiredSourceMethod(source, signature);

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
