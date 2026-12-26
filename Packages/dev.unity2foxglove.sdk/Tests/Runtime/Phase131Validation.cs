// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 131 ROS2 standard visualization productization gate validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase131Validation.
    /// </summary>
    public static class Phase131Validation
    {
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string SampleName = "RViz2 Standard Visualization v1";
        private const string SamplePath = OptionalPackage + "/Samples~/RViz2 Standard Visualization v1";
        private const string SampleReadmePath = SamplePath + "/README.md";
        private const string RvizConfigPath = SamplePath + "/rviz2_phase131_standard_visualization.rviz";
        private const string EvidenceTemplatePath = SamplePath + "/phase131_standard_visualization_evidence_template.md";
        private const string AcceptanceScriptPath = "Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py";
        private const string RvizLauncherScriptPath = "Scripts/smoke/ros2/launch_phase131_rviz2.py";
        private const string SharedHelperPath = "Scripts/smoke/ros2/_ros2_windows_env.py";
        private const string Define = "UNITY2FOXGLOVE_ROS2_FOR_UNITY";

        private static int _passed;
        private static string _repoRoot;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 131: ROS2 Standard Visualization Productization Gate ===");
            _passed = 0;

            VerifyPackageSampleMetadata();
            VerifyConsolidatedKitFiles();
            VerifyAcceptanceHelper();
            VerifyReadmeAndEvidenceTemplate();

            Console.WriteLine($"Phase 131: {_passed} checks passed.");
        }

        private static void VerifyPackageSampleMetadata()
        {
            using var document = JsonDocument.Parse(ReadRepoText(OptionalPackage + "/package.json"));
            var root = document.RootElement;
            Check(root.TryGetProperty("samples", out var samples) && samples.ValueKind == JsonValueKind.Array,
                "131A-1: optional package declares package samples");

            JsonElement? sample = null;
            foreach (var entry in samples.EnumerateArray())
            {
                if (entry.TryGetProperty("displayName", out var displayName)
                    && displayName.GetString() == SampleName)
                {
                    sample = entry;
                    break;
                }
            }

            Check(sample.HasValue, "131A-2: optional package sample entry exists for RViz2 v1 kit");
            if (!sample.HasValue)
                return;

            var value = sample.Value;
            Check(value.TryGetProperty("path", out var path)
                  && path.GetString() == "Samples~/RViz2 Standard Visualization v1",
                "131A-3: optional package sample entry points at the RViz2 v1 kit");
        }

        private static void VerifyConsolidatedKitFiles()
        {
            foreach (var path in new[]
                     {
                         SampleReadmePath,
                         RvizConfigPath,
                         EvidenceTemplatePath,
                         AcceptanceScriptPath,
                         RvizLauncherScriptPath,
                         SharedHelperPath
                     })
            {
                Check(RepoFileExists(path), "131B-1: Phase131 file exists: " + path);
            }
        }

        private static void VerifyAcceptanceHelper()
        {
            // 131D-5 migrated to RuntimeR2fuDocsAcceptanceAndRvizContractsTests.
            Check(RepoFileExists(RvizLauncherScriptPath),
                "131D-5b: RViz2 launcher script exists");
        }

        private static void VerifyReadmeAndEvidenceTemplate()
        {
            // 131E-2, 131E-3, 131E-5, 131E-6, and 131E-8 migrated to RuntimeR2fuDocsAcceptanceAndRvizContractsTests.
        }

        private static bool RepoFileExists(string relativePath)
        {
            return File.Exists(RepoPath(relativePath));
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            return Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string RepoRoot()
        {
            if (_repoRoot != null)
                return _repoRoot;
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");
            _repoRoot = root;
            return _repoRoot;
        }

        private static void Check(bool condition, string description)
        {
            if (!condition)
                throw new InvalidOperationException(description);

            _passed++;
            Console.WriteLine("[PASS] " + description);
        }
    }
}
