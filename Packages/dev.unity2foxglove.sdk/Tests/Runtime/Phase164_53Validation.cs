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
            var source = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs");

            Check(!source.Contains("Directory.EnumerateDirectories(packagesDir, \"*\", SearchOption.AllDirectories)", StringComparison.Ordinal),
                "164-53B-2: Phase16 avoids wildcard directory scans under Packages");
        }

        private static void VerifyPhase105ScansLineWindowsWithoutJoining()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase105Validation.cs");
            var windowBefore = SourceMethod(source, "private static LineWindow WindowBefore(");

            Check(!windowBefore.Contains("string.Join", StringComparison.Ordinal)
                  && !windowBefore.Contains("lines.Skip", StringComparison.Ordinal),
                "164-53C-2: Phase105 scans cached line slices without allocating joined windows");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-53\"", StringComparison.Ordinal), "164-53E-1: validation registry exposes Phase164-53");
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
