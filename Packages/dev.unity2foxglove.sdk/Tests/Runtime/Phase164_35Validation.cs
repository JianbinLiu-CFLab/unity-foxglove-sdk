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
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");

            // 164-35C-1 migrated to SensorCameraAndDemoSceneAssetContractsTests.
            Check(!source.Contains("List<int> _scanCrossings", StringComparison.Ordinal)
                  && !source.Contains("_scanCrossings.Add(", StringComparison.Ordinal)
                  && !source.Contains("crossed more revolutions than the fixed crossing buffer supports", StringComparison.Ordinal),
                "164-35C-2: LiDAR scheduler does not use List add/clear or fixed crossing-cap throws on the hot path");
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
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-35\"", StringComparison.Ordinal), "164-35G-1: validation registry exposes Phase164-35");
            // 164-35G-2 migrated to SensorCameraAndDemoSceneAssetContractsTests.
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
