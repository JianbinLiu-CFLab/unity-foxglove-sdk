using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_35Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-35 Tests ---");
            _passed = 0;

            VerifyImuSchemaRegistrationCachesByRegistry();
            VerifyImuNativeHandlerSnapshotStaysOutsideDrainLoop();
            VerifyLidarCrossingsUseFixedArray();
            VerifyPointCloudSmokeKeepsFreshFramesForPendingSlotSafety();
            VerifyManualAcceptanceStatusUpdatesAtPublishCadence();
            VerifySmokeLoaderRestoresOnlyInsertedPaths();
            VerifyRegistry();

            Console.WriteLine("Phase 164-35: " + _passed + " checks passed.\n");
        }

        private static void VerifyImuSchemaRegistrationCachesByRegistry()
        {
            // 164-35A-1..4 migrated to SensorCameraAndDemoSceneAssetContractsTests.
        }

        private static void VerifyImuNativeHandlerSnapshotStaysOutsideDrainLoop()
        {
            // 164-35B-1 migrated to SensorCameraAndDemoSceneAssetContractsTests.
        }

        private static void VerifyLidarCrossingsUseFixedArray()
        {
            // 164-35C-1..2 migrated to SensorCameraAndDemoSceneAssetContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyPointCloudSmokeKeepsFreshFramesForPendingSlotSafety()
        {
            // 164-35D-1..2 migrated to SensorCameraAndDemoSceneAssetContractsTests.
        }

        private static void VerifyManualAcceptanceStatusUpdatesAtPublishCadence()
        {
            // 164-35E-1..2 migrated to SensorCameraAndDemoSceneAssetContractsTests.
        }

        private static void VerifySmokeLoaderRestoresOnlyInsertedPaths()
        {
            // 164-35F-1 and 164-35F-2 are covered behaviorally by VideoSidecarPipelineAndSmokeLoaderContractTests.SmokeModuleLoaderRestoresOnlyInsertedSysPathsBehaviorally.
        }

        private static void VerifyRegistry()
        {
            // 164-35G-1..2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests and SensorCameraAndDemoSceneAssetContractsTests.
        }

        private static string Read(string relativePath)
            => relativePath.EndsWith(".py", StringComparison.Ordinal)
                ? PhaseValidationSourceHelpers.ReadSplitPythonSource(relativePath)
                : PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
