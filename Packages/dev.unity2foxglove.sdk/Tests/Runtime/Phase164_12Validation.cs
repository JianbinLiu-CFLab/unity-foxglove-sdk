using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_12Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-12 Tests ---");
            _passed = 0;

            VerifyDescriptorBlobIsCached();
            VerifyProtobufRegistryAvoidsIntermediateRawContentClone();
            VerifyDescriptorMapAvoidsLinqOrdering();
            VerifyManifestUsesPrecomputedDescriptorHash();
            VerifyRegistry();

            Console.WriteLine("Phase 164-12: " + _passed + " checks passed.\n");
        }

        private static void VerifyDescriptorBlobIsCached()
        {
            // 164-12A-2 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyProtobufRegistryAvoidsIntermediateRawContentClone()
        {
            // 164-12B-1..2 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyDescriptorMapAvoidsLinqOrdering()
        {
            // 164-12C-1 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyManifestUsesPrecomputedDescriptorHash()
        {
            // 164-12D-1..2 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-12E-1..2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests and BinaryEncodingServicesReplayAndDescriptorContractsTests.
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
