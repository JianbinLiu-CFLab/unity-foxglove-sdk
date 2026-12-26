using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_53Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-53 Tests ---");
            _passed = 0;

            VerifyPhase16UsesTargetedBuildOutputEnumeration();
            VerifyPhase105ScansLineWindowsWithoutJoining();
            VerifyRegistry();

            Console.WriteLine("Phase 164-53: " + _passed + " checks passed.\n");
        }

        private static void VerifyPhase16UsesTargetedBuildOutputEnumeration()
        {
            // 164-53B-2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyPhase105ScansLineWindowsWithoutJoining()
        {
            // 164-53C-2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-53E-1 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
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
