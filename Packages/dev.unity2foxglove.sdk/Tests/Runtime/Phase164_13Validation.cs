using System;
using Unity.FoxgloveSDK.Protocol;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_13Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-13 Tests ---");
            _passed = 0;

            VerifyRos1ServiceEncodingIsCached();
            VerifyPointCloudBuildersRemainDeferredToPointCloudPhase();
            VerifyTimeUtilityAvoidsPerCallUtcNow();
            VerifyRegistry();

            Console.WriteLine("Phase 164-13: " + _passed + " checks passed.\n");
        }

        private static void VerifyRos1ServiceEncodingIsCached()
        {
            // 164-13B-1 migrated to SensorLidarCameraAndImuBridgeContractsTests.
            var ros1Response = BinaryEncoding.EncodeServerServiceCallResponse(1, 2, "ros1", new byte[] { 3 });
            Check(BinaryEncoding.ReadU32LE(ros1Response, 9) == 4u,
                "164-13B-2: cached ros1 encoding writes the correct encoding length");
            Check(ros1Response[13] == (byte)'r' && ros1Response[14] == (byte)'o'
                  && ros1Response[15] == (byte)'s' && ros1Response[16] == (byte)'1'
                  && ros1Response[17] == 3,
                "164-13B-3: cached ros1 encoding preserves the service response wire bytes");
        }

        private static void VerifyPointCloudBuildersRemainDeferredToPointCloudPhase()
        {
            // 164-13C-1 migrated to SensorLidarCameraAndImuBridgeContractsTests.
        }

        private static void VerifyTimeUtilityAvoidsPerCallUtcNow()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs");
            var now = PhaseValidationSourceHelpers.SourceMethod(source, "public static ulong NowUnixTimeNs");

            // Positive Stopwatch check in 164-13D-1 migrated to SensorLidarCameraAndImuBridgeContractsTests.
            Check(!now.Contains("DateTimeOffset.UtcNow", StringComparison.Ordinal)
                  && !now.Contains("DateTime.UtcNow", StringComparison.Ordinal),
                "164-13D-1: timestamp hot path avoids per-call UTC lookup");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-13\"", StringComparison.Ordinal), "164-13E-1: validation registry exposes Phase164-13");
            // 164-13E-2 migrated to SensorLidarCameraAndImuBridgeContractsTests.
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
