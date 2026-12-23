using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_17Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-17 Tests ---");
            _passed = 0;

            VerifyQoSReducerReusesSamplingStateAndLayout();
            VerifyLaserScanJsonUsesCapacityHintedCopies();
            VerifyRegistry();

            Console.WriteLine("Phase 164-17: " + _passed + " checks passed.\n");
        }

        private static void VerifyQoSReducerReusesSamplingStateAndLayout()
        {
            var reducer = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs");
            var prepare = PhaseValidationSourceHelpers.SourceMethod(reducer, "internal PointCloudFrame PrepareFrameForQoS");

            // 164-17A-1, 164-17B-1, 164-17B-2, positive 164-17B-3/B-4/C-2, and 164-17D-2 migrated to FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests.PointCloudSamplingReuseAndLaserScanCopyContractsHold.
            Check(!prepare.Contains("copy.Points.Capacity = Math.Min(pointCount, pointBudget);\r\n\r\n            if (useVoxelGrid)", StringComparison.Ordinal)
                  && !prepare.Contains("copy.Points.Capacity = Math.Min(pointCount, pointBudget);\n\n            if (useVoxelGrid)", StringComparison.Ordinal),
                "164-17B-3: QoS reducer pre-sizes copied point lists after the final sampling path is known");
            Check(!prepare.Contains("packedLayout = PointCloudPackedDataBuilder.BuildLayout(copy);", StringComparison.Ordinal),
                "164-17B-4: QoS reducer reuses the source layout for sampled copies");
        }

        private static void VerifyLaserScanJsonUsesCapacityHintedCopies()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs");
            var mutable = PhaseValidationSourceHelpers.SourceMethod(source, "private static List<double> ToMutableList");

            Check(!source.Contains("using System.Linq;", StringComparison.Ordinal)
                  && !mutable.Contains("values.ToList()", StringComparison.Ordinal),
                "164-17C-1: LaserScan JSON builder avoids LINQ ToList on the publish path");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-17\"", StringComparison.Ordinal), "164-17D-1: validation registry exposes Phase164-17");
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
