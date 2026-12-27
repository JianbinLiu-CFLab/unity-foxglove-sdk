// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 129 generic PointCloud2 RViz2 acceptance kit validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase129Validation.
    /// </summary>
    /// <remarks>Phase192 source sections: VerifyReleaseValidatorAcceptsV1SampleSet.cs</remarks>
    public static partial class Phase129Validation
    {
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string SampleName = "RViz2 PointCloud2 Acceptance";
        private const string SamplePath = OptionalPackage + "/Samples~/RViz2 PointCloud2 Acceptance";
        private const string SampleReadmePath = SamplePath + "/README.md";
        private const string SmokeScriptPath = SamplePath + "/Phase129Rviz2PointCloud2Smoke.cs";
        private const string BuilderScriptPath = SamplePath + "/Phase129PointCloud2MessageBuilder.cs";
        private const string RvizConfigPath = SamplePath + "/rviz2_phase129_pointcloud2.rviz";
        private const string EvidenceTemplatePath = SamplePath + "/phase129_pointcloud2_evidence_template.md";
        private const string AcceptanceScriptPath = "Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py";
        private const string RvizLauncherPath = "Scripts/smoke/ros2/launch_phase129_rviz2.py";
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
            Console.WriteLine("=== Phase 129: Generic PointCloud2 Standard Mapping v1 ===");
            _passed = 0;

            VerifyPackageSampleMetadata();
            VerifySampleFiles();
            VerifySmokeScript();
            VerifyPointCloud2Builder();
            VerifyRvizConfig();
            VerifyAcceptanceHelper();
            VerifyDocsAndEvidenceTemplate();
            VerifyReleaseValidatorAcceptsV1SampleSet();
            VerifyCoreAndOptionalRuntimeBoundaries();
            VerifyValidationWiring();

            Console.WriteLine($"Phase 129: {_passed} checks passed.");
        }

        private static void VerifyPackageSampleMetadata()
        {
            using var document = JsonDocument.Parse(ReadRepoText(OptionalPackage + "/package.json"));
            var root = document.RootElement;
            Check(root.TryGetProperty("samples", out var samples) && samples.ValueKind == JsonValueKind.Array,
                "129A-1: optional package declares package samples");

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

            Check(sample.HasValue, "129A-2: optional package sample entry exists for PointCloud2 acceptance");
            if (!sample.HasValue)
                return;

            var value = sample.Value;
            Check(value.TryGetProperty("path", out var path)
                  && path.GetString() == "Samples~/RViz2 PointCloud2 Acceptance",
                "129A-3: optional package sample entry points at the PointCloud2 acceptance sample");
            Check(value.TryGetProperty("description", out var description)
                  && (description.GetString() ?? string.Empty).Contains("sensor_msgs/msg/PointCloud2", StringComparison.Ordinal)
                  && (description.GetString() ?? string.Empty).Contains("/points", StringComparison.Ordinal),
                "129A-4: optional package sample description names PointCloud2 and /points");
        }

        private static void VerifySampleFiles()
        {
            foreach (var path in new[]
                     {
                         SampleReadmePath,
                         SmokeScriptPath,
                         BuilderScriptPath,
                         RvizConfigPath,
                         EvidenceTemplatePath,
                         AcceptanceScriptPath,
                         RvizLauncherPath,
                         SharedHelperPath
                     })
            {
                Check(RepoFileExists(path), "129B-1: Phase129 file exists: " + path);
            }
        }

        private static void VerifySmokeScript()
        {
            var script = ReadRepoText(SmokeScriptPath);

            Check(AllR2fuReferencesAreGuarded(script),
                "129C-1: smoke script guards ROS2 For Unity and generated message references");
            // 129C-5 and 129C-8 migrated to R2fuExternalAdapterAndPointCloudAcceptanceContractsTests.
            Check(!ContainsAny(script, new[]
                  {
                      "IPhase129PointCloudFrameSource",
                      "FindObject",
                      "GetComponents<",
                      "provider hook",
                      "source hook"
                  }),
                "129C-7: smoke script stays synthetic-only without a live source-provider hook");
        }

        private static void VerifyPointCloud2Builder()
        {
            var builder = ReadRepoText(BuilderScriptPath);

            Check(AllR2fuReferencesAreGuarded(builder),
                "129D-1: PointCloud2 builder guards generated ROS2 message references");
            // 129D-5 migrated to R2fuExternalAdapterAndPointCloudAcceptanceContractsTests.
        }

        private static void VerifyRvizConfig()
        {
            var rviz = ReadRepoText(RvizConfigPath);
            Check(!ContainsAny(rviz, new[]
                  {
                      "MarkerArray",
                      "CameraInfo",
                      "rviz_default_plugins/Image",
                      "sensor_msgs/msg/Image",
                      "MCAP",
                      "rosbag2"
                  }),
                "129E-2: RViz2 config avoids deferred displays and workflows");
        }

        private static void VerifyAcceptanceHelper()
        {
            // 129F-6 migrated to R2fuExternalAdapterAndPointCloudAcceptanceContractsTests.
        }

        private static void VerifyDocsAndEvidenceTemplate()
        {
            var optionalReadme = ReadRepoText(OptionalPackage + "/README.md");
            var sampleReadme = ReadRepoText(SampleReadmePath);
            var evidence = ReadRepoText(EvidenceTemplatePath);
            var combined = optionalReadme + "\n" + sampleReadme + "\n" + evidence;

            // 129G-1..4 migrated to R2fuExternalAdapterAndPointCloudAcceptanceContractsTests.
            Check(!ContainsAny(combined, new[]
                  {
                      "supports all LiDAR vendors",
                      "supports organized point clouds",
                      "supports PointCloud2 subscription",
                      "supports vendor-specific metadata",
                      "supports MarkerArray",
                      "supports CameraInfo",
                      "supports Image",
                      "supports MCAP replay fanout",
                      "supports rosbag2"
                  }),
                "129G-5: docs do not over-claim deferred PointCloud2 or ROS2 workflows");
        }
        private static void VerifyCoreAndOptionalRuntimeBoundaries()
        {
            var coreProductionRoots = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime",
                "Packages/dev.unity2foxglove.sdk/Editor",
                "Packages/dev.unity2foxglove.sdk/Samples~"
            };

            var coreHits = coreProductionRoots
                .SelectMany(ExistingTextFilesOrSingleFile)
                .SelectMany(path =>
                {
                    var text = File.ReadAllText(path);
                    var forbidden = Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase)
                        ? PhaseRos2ForUnityValidationHelpers.FindHardR2fuCSharpIdentifiers(text, CoreProductionForbiddenTokens())
                        : CoreProductionForbiddenTokens().Where(token => text.Contains(token, StringComparison.Ordinal));
                    return forbidden
                        .Select(token => Rel(path) + " -> " + token);
                })
                .ToList();

            Check(coreHits.Count == 0,
                "129I-1: core SDK production surface has no hard R2FU or standard ROS2 message references"
                + (coreHits.Count == 0 ? string.Empty : " (" + string.Join(", ", coreHits) + ")"));

            var optionalRuntimeHits = ExistingTextFilesOrSingleFile(OptionalPackage + "/Runtime")
                .Where(path =>
                {
                    var text = File.ReadAllText(path);
                    return OptionalRuntimeForbiddenTokens().Any(token => text.Contains(token, StringComparison.Ordinal))
                           && !AllR2fuReferencesAreGuarded(text);
                })
                .Select(Rel)
                .ToList();

            Check(optionalRuntimeHits.Count == 0,
                "129I-2: optional package Runtime keeps R2FU/message references behind compile guards"
                + (optionalRuntimeHits.Count == 0 ? string.Empty : " (" + string.Join(", ", optionalRuntimeHits) + ")"));
        }
}
}
