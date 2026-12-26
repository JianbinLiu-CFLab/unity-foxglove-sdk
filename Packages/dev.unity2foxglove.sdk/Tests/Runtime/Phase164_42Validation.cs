using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_42Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-42 Tests ---");
            _passed = 0;

            // 164-42A-1..4 migrated to CursorBridgeAndPublishPanelContractsTests (sdk-xunit).
            VerifyRegistry();

            Console.WriteLine("Phase 164-42: " + _passed + " checks passed.\n");
        }

        private static void VerifyRegistry()
        {
            // 164-42B-1..2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests and CursorBridgeAndPublishPanelContractsTests.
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
