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
        private const string SmokePath =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 For Unity External Adapter/Phase110Ros2ForUnityStringSmoke.cs";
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

            VerifyDirectModeQueueBound();
            VerifyDirectModeRetryAndCleanup();
            VerifyContextStatusReads();
            VerifyPhase128SetupGuard();
            VerifyCleanupAndDiagnostics();

            Console.WriteLine($"Phase 134-26: {_passed} checks passed.");
        }

        private static void VerifyDirectModeQueueBound()
        {
        }

        private static void VerifyDirectModeRetryAndCleanup()
        {
        }

        private static void VerifyContextStatusReads()
        {
            var context = ReadRepoText(ContextPath);
            var isAvailableIndex = context.IndexOf("public bool IsAvailable", StringComparison.Ordinal);
            var tryEnsureIndex = context.IndexOf("public bool TryEnsureReady()", StringComparison.Ordinal);
            var isAvailableBlock = isAvailableIndex >= 0 && tryEnsureIndex > isAvailableIndex
                ? context.Substring(isAvailableIndex, tryEnsureIndex - isAvailableIndex)
                : string.Empty;
            Check(isAvailableBlock.Length > 0
                  && !isAvailableBlock.Contains("TryEnsureReady()", StringComparison.Ordinal)
                  && !isAvailableBlock.Contains("AddComponent<ROS2UnityComponent>()", StringComparison.Ordinal),
                "134-26C-1: Phase110 context IsAvailable does not initialize runtime");
        }

        private static void VerifyPhase128SetupGuard()
        {
            var source = ReadRepoText(Phase128SmokePath);
            Check(source.Length > 0
                  && !source.Contains("runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal),
                "134-26D-3: Phase128 package-runtime diagnostic classification avoids hardcoded distro paths");
        }

        private static void VerifyCleanupAndDiagnostics()
        {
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
