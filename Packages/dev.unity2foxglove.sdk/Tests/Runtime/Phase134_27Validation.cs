// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-27 regression coverage for ROS2 For Unity sample sync and smoke hardening.

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_27Validation.
    /// </summary>
    public static class Phase134_27Validation
    {
        private const string Phase130BuilderPath =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/Phase130MarkerArrayMessageBuilder.cs";
        private const string Phase132SmokePath =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/Phase132StandardMessagesSmoke.cs";
        private const string Phase132CameraPath =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/Phase132StandardCameraSource.cs";
        private const string SyncScriptPath = "Scripts/samples/sync_ros2_samples.py";

        private const string PackageSamplesRoot = "Packages/dev.unity2foxglove.ros2forunity/Samples~";
        private const string ImportedSamplesRoot =
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1";

        private static readonly HashSet<string> AllowedImportedDrift = new(StringComparer.Ordinal)
        {
            "ROS2 For Unity External Adapter/Phase110Ros2ForUnityStringSmoke.cs"
        };

        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-27: R2FU Adapter Samples II ===");
            _passed = 0;

            VerifyPhase132TimestampCarry();
            VerifyPhase132CameraAndCleanup();
            VerifyPhase132RuntimeRootEvidence();
            VerifyMarkerArrayDeleteAllAndFrameOverride();
            VerifyImportedSamplesAreSynchronized();

            Console.WriteLine($"Phase 134-27: {_passed} checks passed.");
        }

        private static void VerifyPhase132TimestampCarry()
        {
            var source = ReadRepoText(Phase132SmokePath);
            Check(!source.Contains("Math.Min(999999999d", StringComparison.Ordinal)
                  && !source.Contains("nanosec == 1000000000u", StringComparison.Ordinal),
                "134-27A-2: Phase132 timestamp carry branch is no longer made unreachable by clamping");
        }

        private static void VerifyPhase132CameraAndCleanup()
        {
            var camera = ReadRepoText(Phase132CameraPath);
            Check(!camera.Contains("data.Length != expectedLength", StringComparison.Ordinal),
                "134-27B-2: Phase132 camera source no longer contains the dead post-allocation length check");
        }

        private static void VerifyPhase132RuntimeRootEvidence()
        {
            var source = ReadRepoText(Phase132SmokePath);
            Check(!source.Contains("GetDirectories(packagesRoot", StringComparison.Ordinal)
                  && !source.Contains("dev.unity2foxglove.ros2forunity.runtime.", StringComparison.Ordinal),
                "134-27C-2: Phase132 runtime-root evidence no longer scans package runtime directories");
        }

        private static void VerifyMarkerArrayDeleteAllAndFrameOverride()
        {
            var source = ReadRepoText(Phase130BuilderPath);
            Check(!source.Contains("CreateBaseMarker(\"delete_all\"", StringComparison.Ordinal),
                "134-27D-1: MarkerArray DELETEALL uses ignored namespace/id values explicitly");
        }

        private static void VerifyImportedSamplesAreSynchronized()
        {
            var packageRoot = RepoPath(PackageSamplesRoot);
            var importedRoot = RepoPath(ImportedSamplesRoot);
            foreach (var packageFile in Directory.EnumerateFiles(packageRoot, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(packageRoot, packageFile).Replace('\\', '/');
                if (relative.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) || AllowedImportedDrift.Contains(relative))
                    continue;

                var importedFile = Path.Combine(importedRoot, relative.Replace('/', Path.DirectorySeparatorChar));
                Check(File.Exists(importedFile), "134-27F-1: imported sample file exists for " + relative);
                Check(File.ReadAllBytes(packageFile).AsSpan().SequenceEqual(File.ReadAllBytes(importedFile)),
                    "134-27F-2: imported sample file matches package source for " + relative);
            }
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = RepoPath(relativePath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return File.ReadAllText(fullPath);
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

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
