using System;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_22Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-22 Tests ---");
            _passed = 0;

            VerifyTopicMetadataHasherIsReused();
            VerifyCanonicalTypesFlowToEmitter();
            VerifySourceFileWriteSkipsLengthMismatches();
            VerifyRegistry();

            Console.WriteLine("Phase 164-22: " + _passed + " checks passed.\n");
        }

        private static void VerifyTopicMetadataHasherIsReused()
        {
            // 164-22A-2 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyCanonicalTypesFlowToEmitter()
        {
            // 164-22C-2 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifySourceFileWriteSkipsLengthMismatches()
        {
            // 164-22D-1 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyRegistry()
        {
            // Source registry string check migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
            Check(PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase164-22"),
                "164-22E-1: validation registry executes Phase164-22 in the default lane");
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
