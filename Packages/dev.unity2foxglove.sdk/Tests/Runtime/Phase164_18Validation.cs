using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_18Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-18 Tests ---");
            _passed = 0;

            VerifyRigidWorldToLocalHelperIsUsed();
            VerifySpinningScanPatternPrecomputesTrigTables();
            VerifySchedulerAvoidsPerTickCrossingList();
            VerifyBuildJobUsesDirectPerRayMetadataReads();
            VerifyRegistry();

            Console.WriteLine("Phase 164-18: " + _passed + " checks passed.\n");
        }

        private static void VerifyRigidWorldToLocalHelperIsUsed()
        {
            var converter = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs");
            var scheduler = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var lidar = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");

            Check(!converter.Contains("math.inverse(", StringComparison.Ordinal),
                "164-18A-1: coordinate converter avoids math.inverse");
            Check(!scheduler.Contains("Matrix4x4\r\n                    .TRS(worldPos, worldRot, Vector3.one)", StringComparison.Ordinal)
                  && !scheduler.Contains("Matrix4x4\n                    .TRS(worldPos, worldRot, Vector3.one)", StringComparison.Ordinal),
                "164-18A-2: LiDAR pending scan scheduling avoids managed Matrix4x4 inverse construction");
            Check(!lidar.Contains("Matrix4x4\r\n                .TRS(transform.position, transform.rotation, Vector3.one)", StringComparison.Ordinal)
                  && !lidar.Contains("Matrix4x4\n                .TRS(transform.position, transform.rotation, Vector3.one)", StringComparison.Ordinal),
                "164-18A-3: LiDAR scan start avoids managed Matrix4x4 inverse construction");
        }

        private static void VerifySpinningScanPatternPrecomputesTrigTables()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/SpinningScanPattern.cs");
            var tryGetRay = PhaseValidationSourceHelpers.SourceMethod(source, "public bool TryGetRay");

            Check(!tryGetRay.Contains("Math.Sin(", StringComparison.Ordinal)
                  && !tryGetRay.Contains("Math.Cos(", StringComparison.Ordinal),
                "164-18B-3: spinning scan ray lookup avoids per-ray transcendental calls");
        }

        private static void VerifySchedulerAvoidsPerTickCrossingList()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            Check(!source.Contains("using System.Collections.Generic;", StringComparison.Ordinal),
                "164-18C-1: LiDAR scheduler avoids System.Collections.Generic List<int> storage");
            Check(!source.Contains("_scanCrossings.Clear();", StringComparison.Ordinal),
                "164-18C-2: LiDAR scheduler does not clear crossings as a List");
        }

        private static void VerifyBuildJobUsesDirectPerRayMetadataReads()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs");
            Check(!source.Contains("index < RayTimeOffsets.Length ? RayTimeOffsets[index] : 0f", StringComparison.Ordinal)
                  && !source.Contains("index < RayRings.Length ? RayRings[index] : (ushort)0", StringComparison.Ordinal),
                "164-18D-1: LiDAR build job avoids redundant metadata bounds branches");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-18\"", StringComparison.Ordinal), "164-18F-1: validation registry exposes Phase164-18");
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
