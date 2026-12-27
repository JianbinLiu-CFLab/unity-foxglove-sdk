// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 130 MarkerArray RViz2 acceptance kit validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase130Validation.
    /// </summary>
    /// <remarks>Phase192 source sections: VerifyReleaseValidatorAcceptsV1SampleSet.cs</remarks>
    public static partial class Phase130Validation
    {
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string SampleName = "RViz2 MarkerArray Acceptance";
        private const string SamplePath = OptionalPackage + "/Samples~/RViz2 MarkerArray Acceptance";
        private const string SampleReadmePath = SamplePath + "/README.md";
        private const string SmokeScriptPath = SamplePath + "/Phase130Rviz2MarkerArraySmoke.cs";
        private const string BuilderScriptPath = SamplePath + "/Phase130MarkerArrayMessageBuilder.cs";
        private const string RvizConfigPath = SamplePath + "/rviz2_phase130_markerarray.rviz";
        private const string EvidenceTemplatePath = SamplePath + "/phase130_markerarray_evidence_template.md";
        private const string AcceptanceScriptPath = "Scripts/smoke/ros2/phase130_markerarray_acceptance.py";
        private const string RvizLauncherPath = "Scripts/smoke/ros2/launch_phase130_rviz2.py";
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
            Console.WriteLine("=== Phase 130: MarkerArray Scene Mapping v1 ===");
            _passed = 0;

            VerifyPackageSampleMetadata();
            VerifySampleFiles();
            VerifySmokeScript();
            VerifyMarkerArrayBuilder();
            VerifyRvizConfig();
            VerifyAcceptanceHelper();
            VerifyDocsAndEvidenceTemplate();
            VerifyReleaseValidatorAcceptsV1SampleSet();
            VerifyCoreAndOptionalRuntimeBoundaries();
            VerifyValidationWiring();

            Console.WriteLine($"Phase 130: {_passed} checks passed.");
        }

        private static void VerifyPackageSampleMetadata()
        {
            using var document = JsonDocument.Parse(ReadRepoText(OptionalPackage + "/package.json"));
            var root = document.RootElement;
            Check(root.TryGetProperty("samples", out var samples) && samples.ValueKind == JsonValueKind.Array,
                "130A-1: optional package declares package samples");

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

            Check(sample.HasValue, "130A-2: optional package sample entry exists for MarkerArray acceptance");
            if (!sample.HasValue)
                return;

            var value = sample.Value;
            Check(value.TryGetProperty("path", out var path)
                  && path.GetString() == "Samples~/RViz2 MarkerArray Acceptance",
                "130A-3: optional package sample entry points at the MarkerArray acceptance sample");
            Check(value.TryGetProperty("description", out var description)
                  && (description.GetString() ?? string.Empty).Contains("visualization_msgs/msg/MarkerArray", StringComparison.Ordinal)
                  && (description.GetString() ?? string.Empty).Contains("/markers", StringComparison.Ordinal)
                  && (description.GetString() ?? string.Empty).Contains("/tf", StringComparison.Ordinal),
                "130A-4: optional package sample description names MarkerArray, /markers, and minimal /tf");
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
                Check(RepoFileExists(path), "130B-1: Phase130 file exists: " + path);
            }
        }

        private static void VerifySmokeScript()
        {
            var script = ReadRepoText(SmokeScriptPath);

            Check(AllR2fuReferencesAreGuarded(script),
                "130C-1: smoke script guards ROS2 For Unity and generated message references");
            // 130C-2..5 migrated to MarkerArrayHumbleAndBridgeBoundaryContractsTests.
        }

        private static void VerifyMarkerArrayBuilder()
        {
            var builder = ReadRepoText(BuilderScriptPath);

            Check(AllR2fuReferencesAreGuarded(builder),
                "130D-1: MarkerArray builder guards generated ROS2 message references");
            Check(!ContainsAny(builder, new[]
                  {
                      ".WithPose(",
                      ".WithScale(",
                      ".WithColor(",
                      "WithPose(this",
                      "WithScale(this",
                      "WithColor(this",
                      "IdentityPose()",
                      "OneScale()",
                      "WhiteColor()"
                  }),
                "130D-6: ADD builder avoids mutating fluent helpers");
        }

        private static void VerifyRvizConfig()
        {
            var rviz = ReadRepoText(RvizConfigPath);
            Check(!ContainsAny(rviz, new[]
                  {
                      "rviz_default_plugins/TF",
                      "LaserScan",
                      "PointCloud2",
                      "CameraInfo",
                      "rviz_default_plugins/Image",
                      "MCAP",
                      "rosbag2"
                  }),
                "130E-2: RViz2 config avoids unrelated displays and workflows");
        }

        private static void VerifyAcceptanceHelper()
        {
            var script = ReadRepoText(AcceptanceScriptPath);

            // 130F-6 migrated to MarkerArrayHumbleAndBridgeBoundaryContractsTests.
            Check(!ContainsAny(script, new[]
                  {
                      "def build_ros_env(",
                      "def validate_ros2_root(",
                      "def run_ros2(",
                      "def probe_node_list(",
                      "def probe_topic_info(",
                      "def wait_for_publisher(",
                      "def echo_once(",
                      "def launch_rviz("
                  }),
                "130F-8: helper reuses the shared ROS2 Windows module instead of carrying local copies");
        }

        private static void VerifyDocsAndEvidenceTemplate()
        {
            var optionalReadme = ReadRepoText(OptionalPackage + "/README.md");
            var sampleReadme = ReadRepoText(SampleReadmePath);
            var evidence = ReadRepoText(EvidenceTemplatePath);
            var combined = optionalReadme + "\n" + sampleReadme + "\n" + evidence;

            // 130G-1..4 migrated to MarkerArrayHumbleAndBridgeBoundaryContractsTests.
            Check(!ContainsAny(combined, new[]
                  {
                      "supports arbitrary marker types",
                      "supports mesh resources",
                      "supports text markers",
                      "supports interactive markers",
                      "supports PointCloud2 subscription",
                      "supports CameraInfo",
                      "supports Image",
                      "supports MCAP replay fanout",
                      "supports rosbag2"
                  }),
                "130G-5: docs do not over-claim deferred MarkerArray or ROS2 workflows");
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
                "130I-1: core SDK production surface has no hard R2FU or standard ROS2 message references"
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
                "130I-2: optional package Runtime keeps R2FU/message references behind compile guards"
                + (optionalRuntimeHits.Count == 0 ? string.Empty : " (" + string.Join(", ", optionalRuntimeHits) + ")"));
        }
}
}
