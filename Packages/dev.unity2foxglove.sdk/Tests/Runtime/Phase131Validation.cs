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
            var helper = ReadRepoText(AcceptanceScriptPath);

            Check(!helper.Contains("\"run\", \"rviz2\"", StringComparison.Ordinal),
                "131D-5: helper avoids bare run rviz2 invocation");
            Check(RepoFileExists(RvizLauncherScriptPath),
                "131D-5b: RViz2 launcher script exists");
        }

        private static void VerifyReadmeAndEvidenceTemplate()
        {
            var sampleReadme = ReadRepoText(SampleReadmePath);
            var evidence = ReadRepoText(EvidenceTemplatePath);
            var pointcloudReadme = ReadRepoText(OptionalPackage + "/Samples~/RViz2 PointCloud2 Acceptance/README.md");

            Check(sampleReadme.Contains("not a publisher sample by itself", StringComparison.Ordinal)
                  && sampleReadme.Contains("Import the three publisher samples", StringComparison.Ordinal)
                  && sampleReadme.Contains("RViz2 Standard Visualization Acceptance", StringComparison.Ordinal)
                  && sampleReadme.Contains("RViz2 PointCloud2 Acceptance", StringComparison.Ordinal)
                  && sampleReadme.Contains("RViz2 MarkerArray Acceptance", StringComparison.Ordinal),
                "131E-2: sample README explains consolidated kit boundary and required publisher imports");
            Check(sampleReadme.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal)
                  && sampleReadme.Contains("external ROS2 For Unity", StringComparison.OrdinalIgnoreCase)
                  && sampleReadme.Contains("python Scripts\\smoke\\ros2\\phase131_standard_visualization_acceptance.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("--ros2-root ros2-windows\\ros2_jazzy", StringComparison.Ordinal)
                  && sampleReadme.Contains("--no-launch-rviz", StringComparison.Ordinal)
                  && sampleReadme.Contains("timestamped RViz2 startup diagnostics", StringComparison.Ordinal)
                  && sampleReadme.Contains("ros2-script.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("rviz2.exe", StringComparison.Ordinal),
                "131E-3: sample README includes canonical Python helper command and Windows path rules");
            Check(sampleReadme.Contains("single owner", StringComparison.Ordinal)
                  && sampleReadme.Contains("map -> base_link", StringComparison.Ordinal)
                  && sampleReadme.Contains("Publish Shared Base Tf", StringComparison.Ordinal)
                  && pointcloudReadme.Contains("Publish Shared Base Tf", StringComparison.Ordinal),
                "131E-5: docs include the single-TF-owner rule and PointCloud2 shared-base toggle");
            Check(sampleReadme.Contains("This kit does not bump the package version", StringComparison.Ordinal)
                  && sampleReadme.Contains("release tag", StringComparison.Ordinal),
                "131E-6: docs state version/tag handling remains a separate release process");
            Check(!evidence.Contains("SKIPPED LIVE", StringComparison.Ordinal),
                "131E-8: evidence template avoids deprecated SKIPPED LIVE verdict");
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
