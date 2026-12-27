using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_17Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-17 Tests ---");
            _passed = 0;

            VerifyQoSReducerReusesSamplingStateAndLayout();
            VerifyLaserScanJsonUsesCapacityHintedCopies();
            VerifyRegistry();

            Console.WriteLine("Phase 164-17: " + _passed + " checks passed.\n");
        }

        private static void VerifyQoSReducerReusesSamplingStateAndLayout()
        {
            // 164-17A..D migrated to FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyLaserScanJsonUsesCapacityHintedCopies()
        {
            // 164-17C-1 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-17D-1 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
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
