// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-28 regression coverage for runtime package builder extraction safety.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_28Validation.
    /// </summary>
    public static class Phase134_28Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-28: Release Validators and Package Builders ===");
            _passed = 0;

            VerifyReleaseValidatorRobustness();
            VerifyReleaseBuilderCompatibility();
            VerifyCiCoversR2fuValidators();

            Console.WriteLine($"Phase 134-28: {_passed} checks passed.");
        }

        private static void VerifyReleaseValidatorRobustness()
        {
            var optionalValidator = PhaseValidationSourceHelpers.ReadSplitPythonSource(
                "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package.py");
            Check(!optionalValidator.Contains("(PACKAGE / \"Compliance\" / \"ros2-for-unity-adoption-manifest.json\").read_text", StringComparison.Ordinal),
                "134-28C-3: optional package validator guards missing adoption manifest reads");
        }

        private static void VerifyReleaseBuilderCompatibility()
        {
            var builder = PhaseValidationSourceHelpers.ReadSplitPythonSource("Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py");
            Check(!builder.Contains("source.write_text(text.replace(UPSTREAM_PATH_BLOCK, PACKAGE_PATH_BLOCK)", StringComparison.Ordinal),
                "134-28D-3: ROS2ForUnity patch write path uses stable LF helper");
        }

        private static void VerifyCiCoversR2fuValidators()
        {
            var workflow = ReadRepoText(".github/workflows/package-check.yml");
            Check(workflow.Contains("python3 Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package.py", StringComparison.Ordinal)
                  && workflow.Contains("python3 Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package.py", StringComparison.Ordinal),
                "134-28E-1: package CI runs R2FU runtime and adapter package validators");
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return File.ReadAllText(fullPath);
        }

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
