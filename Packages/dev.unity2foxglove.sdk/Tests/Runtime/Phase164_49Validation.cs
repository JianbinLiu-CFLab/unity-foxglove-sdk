using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_49Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-49 Tests ---");
            _passed = 0;

            VerifySchemaRegistryCachesGeneratedSchemas();
            VerifySchemaInfoWriterCountsInSinglePass();
            VerifyGenerationValidatorMaterializesTopicGroups();
            VerifyRoslynReferenceCacheAndHasherOptimizations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-49: " + _passed + " checks passed.\n");
        }

        private static void VerifySchemaRegistryCachesGeneratedSchemas()
        {
            // 164-49A-1..2 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.FoxRunSchemaCacheCountingValidationAndHashingOptimizationsHold.
        }

        private static void VerifySchemaInfoWriterCountsInSinglePass()
        {
            // 164-49B-1 and 164-49B-3 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests and RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyGenerationValidatorMaterializesTopicGroups()
        {
            // 164-49C-1 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests and RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyRoslynReferenceCacheAndHasherOptimizations()
        {
            // 164-49D-1..2 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests and RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyRegistry()
        {
            // Source registry string check migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
            Check(PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase164-49"),
                "164-49E-1: validation registry executes Phase164-49 in the default lane");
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
