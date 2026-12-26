// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-26 regression coverage for R2FU adapter sample queue bounds.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_26Validation.
    /// </summary>
    public static class Phase134_26Validation
    {
        private const string ContextPath =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 For Unity External Adapter/Phase110Ros2ForUnityContext.cs";
        private const string Phase128SmokePath =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs";

        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-26: R2FU Adapter Samples I ===");
            _passed = 0;

            VerifyContextStatusReads();
            VerifyPhase128SetupGuard();

            Console.WriteLine($"Phase 134-26: {_passed} checks passed.");
        }

        private static void VerifyContextStatusReads()
        {
            // 134-26C-1 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static void VerifyPhase128SetupGuard()
        {
            // 134-26D-3 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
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
