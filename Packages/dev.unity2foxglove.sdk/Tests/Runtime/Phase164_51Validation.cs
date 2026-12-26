using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_51Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-51 Tests ---");
            _passed = 0;

            VerifyDataLoaderBuildsChannelIndexesInOnePass();
            VerifyDataLoaderUsesNullFilterSentinels();
            VerifyDecodedIteratorUsesCachedRegistry();
            VerifyR2fuRuntimeSelectionCachesPackageScans();
            VerifyRegistry();

            Console.WriteLine("Phase 164-51: " + _passed + " checks passed.\n");
        }

        private static void VerifyDataLoaderBuildsChannelIndexesInOnePass()
        {
            // 164-51A-1..2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyDataLoaderUsesNullFilterSentinels()
        {
            // 164-51B-1 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyDecodedIteratorUsesCachedRegistry()
        {
            // 164-51C-1 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyR2fuRuntimeSelectionCachesPackageScans()
        {
            // 164-51D-2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-51E-1 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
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
