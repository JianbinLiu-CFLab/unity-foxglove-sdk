// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-30 regression coverage for R2FU smoke/build script path hygiene.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_30Validation.
    /// </summary>
    public static class Phase134_30Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-30: R2FU Smoke Build Scripts ===");
            _passed = 0;

            VerifyPhase138BBuildDefaults();
            VerifyLegacyR2fuHelpersUseSharedRos2Environment();
            VerifyPhase128LauncherUsesSharedRvizPath();
            VerifyRvizAcceptancePayloadGuards();
            VerifyPhase138BBuildScriptHardening();

            Console.WriteLine($"Phase 134-30: {_passed} checks passed.");
        }

        private static void VerifyPhase138BBuildDefaults()
        {
            // 134-30A-3 migrated to SmokeScriptsRuntimeCoreAndSensorBoundaryContractsTests.
        }

        private static void VerifyLegacyR2fuHelpersUseSharedRos2Environment()
        {
            foreach (var script in new[]
                     {
                         "Scripts/smoke/ros2/phase110_string_smoke_acceptance.py",
                         "Scripts/smoke/ros2/phase127_r2fu_real_project_acceptance.py",
                     })
            {
                var pyLines = ReadRepoText(script).Replace("\r\n", "\n").Split('\n')
                    .Select(line => line.Trim())
                    .ToArray();
                Check(pyLines.Any(line => string.Equals(line, "import _ros2_windows_env as ros2env", StringComparison.Ordinal))
                      && pyLines.Any(line => line.EndsWith("= ros2env.build_ros_env(ros2_root, args.rmw, args.discovery_range, args.domain_id, ros_distro=\"jazzy\")", StringComparison.Ordinal))
                      && pyLines.Any(line => line.EndsWith("= ros2env.validate_ros2_root(ros2_root)", StringComparison.Ordinal))
                      && pyLines.Any(line => line.EndsWith("= ros2env.run_ros2(", StringComparison.Ordinal)),
                    $"134-30C shared ROS2 env: {script}");
                Check(!pyLines.Any(line => line.StartsWith("def build_ros_env(", StringComparison.Ordinal))
                      && !pyLines.Any(line => line.StartsWith("def validate_ros2_root(", StringComparison.Ordinal))
                      && !pyLines.Any(line => line.StartsWith("def run_ros2(", StringComparison.Ordinal))
                      && !pyLines.Any(line => line.EndsWith("ROS_AUTOMATIC_DISCOVERY_RANGE\"] = \"SUBNET\"", StringComparison.Ordinal)),
                    $"134-30D no local env duplication or forced SUBNET: {script}");
                Check(pyLines.Any(line => line.StartsWith("def has_positive_subscription_count(", StringComparison.Ordinal))
                      && pyLines.Any(line => string.Equals(line, "match = re.search(r\"(?m)^Subscription count:\\s*([1-9][0-9]*)\\s*$\", output)", StringComparison.Ordinal))
                      && !pyLines.Any(line => line.Split(new[] { '"', '\'' }).Any(seg => string.Equals(seg, "Subscription count: 1", StringComparison.Ordinal))),
                    $"134-30E accepts positive subscription counts: {script}");
            }
        }

        private static void VerifyPhase128LauncherUsesSharedRvizPath()
        {
            // 134-30G migrated to SmokeScriptsRuntimeCoreAndSensorBoundaryContractsTests.
        }

        private static void VerifyRvizAcceptancePayloadGuards()
        {
            // 134-30H and 134-30J migrated to SmokeScriptsRuntimeCoreAndSensorBoundaryContractsTests.
        }

        private static void VerifyPhase138BBuildScriptHardening()
        {
            // 134-30M, N, and O migrated to SmokeScriptsRuntimeCoreAndSensorBoundaryContractsTests.
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
