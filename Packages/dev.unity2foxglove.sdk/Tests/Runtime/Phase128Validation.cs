// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 128 RViz2 standard visualization acceptance kit validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase128Validation.
    /// </summary>
    public static class Phase128Validation
    {
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string RuntimePackage = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string SampleName = "RViz2 Standard Visualization Acceptance";
        private const string SamplePath = OptionalPackage + "/Samples~/RViz2 Standard Visualization Acceptance";
        private const string SampleReadmePath = SamplePath + "/README.md";
        private const string SampleScriptPath = SamplePath + "/Phase128Rviz2TfLaserScanSmoke.cs";
        private const string RvizConfigPath = SamplePath + "/rviz2_phase128_tf_laserscan.rviz";
        private const string EvidenceTemplatePath = SamplePath + "/phase128_rviz2_evidence_template.md";
        private const string AcceptanceScriptPath = "Scripts/smoke/ros2/phase128_rviz2_acceptance.py";
        private const string RvizLauncherPath = "Scripts/smoke/ros2/launch_phase128_rviz2.py";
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
            Console.WriteLine("=== Phase 128: RViz2 Standard Visualization Acceptance v1 ===");
            _passed = 0;

            VerifyPackageSampleMetadata();
            VerifySampleFiles();
            VerifySampleScript();
            VerifyRvizConfig();
            VerifyAcceptanceHelper();
            VerifyDocsAndEvidenceTemplate();
            VerifyCoreAndOptionalRuntimeBoundaries();
            VerifyValidationWiring();
            VerifyRuntimePackageIdentityStillPresent();

            Console.WriteLine($"Phase 128: {_passed} checks passed.");
        }

        private static void VerifyPackageSampleMetadata()
        {
            using var document = JsonDocument.Parse(ReadRepoText(OptionalPackage + "/package.json"));
            var root = document.RootElement;
            Check(root.TryGetProperty("samples", out var samples) && samples.ValueKind == JsonValueKind.Array,
                "128A-1: optional package declares package samples");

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

            Check(sample.HasValue, "128A-2: optional package sample entry exists for RViz2 acceptance");
            if (!sample.HasValue)
                return;

            var value = sample.Value;
            Check(value.TryGetProperty("path", out var path)
                  && path.GetString() == "Samples~/RViz2 Standard Visualization Acceptance",
                "128A-3: optional package sample entry points at the RViz2 acceptance sample");
            Check(value.TryGetProperty("description", out var description)
                  && (description.GetString() ?? string.Empty).Contains("/tf", StringComparison.Ordinal)
                  && (description.GetString() ?? string.Empty).Contains("/scan", StringComparison.Ordinal),
                "128A-4: optional package sample description names /tf and /scan");
        }

        private static void VerifySampleFiles()
        {
            foreach (var path in new[] { SampleReadmePath, SampleScriptPath, RvizConfigPath, EvidenceTemplatePath })
                Check(RepoFileExists(path), "128B-1: sample file exists: " + path);
        }

        private static void VerifySampleScript()
        {
            var script = ReadRepoText(SampleScriptPath);

            Check(AllR2fuReferencesAreGuarded(script),
                "128C-1: sample script guards ROS2 For Unity and generated message references");
            Check(!script.Contains("QualityOfServiceProfile", StringComparison.Ordinal),
                "128C-4: sample script does not override default R2FU QoS");
            Check(!script.Contains("\"/clock\"", StringComparison.Ordinal),
                "128C-7: sample script does not publish /clock");
        }

        private static void VerifyRvizConfig()
        {
            var rviz = ReadRepoText(RvizConfigPath);
            Check(!ContainsAny(rviz, new[]
                  {
                      "PointCloud2",
                      "MarkerArray",
                      "CameraInfo",
                      "rviz_default_plugins/Image",
                      "sensor_msgs/msg/Image"
                  }),
                "128D-2: RViz2 config avoids deferred displays");
        }

        private static void VerifyAcceptanceHelper()
        {
            var script = ReadRepoText(AcceptanceScriptPath);

            Check(!script.Contains("\"run\", \"rviz2\"", StringComparison.Ordinal),
                "128E-6: helper avoids ros2 run rviz2");
            Check(!script.Contains("env[\"ROS_AUTOMATIC_DISCOVERY_RANGE\"] = \"SUBNET\"", StringComparison.Ordinal),
                "128E-8: helper does not force SUBNET discovery by default");
        }

        private static void VerifyDocsAndEvidenceTemplate()
        {
            var optionalReadme = ReadRepoText(OptionalPackage + "/README.md");
            var sampleReadme = ReadRepoText(SampleReadmePath);
            var evidence = ReadRepoText(EvidenceTemplatePath);
            var combined = optionalReadme + "\n" + sampleReadme + "\n" + evidence;

            Check(optionalReadme.Contains("RViz2 Standard Visualization Acceptance", StringComparison.Ordinal)
                  && optionalReadme.Contains("/tf", StringComparison.Ordinal)
                  && optionalReadme.Contains("/scan", StringComparison.Ordinal),
                "128F-1: optional package README mentions the RViz2 acceptance kit");
            Check(sampleReadme.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal)
                  && sampleReadme.Contains("external ROS2 For Unity", StringComparison.OrdinalIgnoreCase)
                  && sampleReadme.Contains("python Scripts\\smoke\\ros2\\phase128_rviz2_acceptance.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("--ros2-root ros2-windows\\ros2_jazzy", StringComparison.Ordinal)
                  && sampleReadme.Contains("--rviz-config", StringComparison.Ordinal)
                  && sampleReadme.Contains("ROS_AUTOMATIC_DISCOVERY_RANGE", StringComparison.Ordinal)
                  && sampleReadme.Contains("launch_phase128_rviz2.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("ros2-script.py", StringComparison.Ordinal)
                  && !sampleReadme.Contains("\nros2 topic", StringComparison.Ordinal),
                "128F-2: sample README gives Python helper/launcher paths and does not make bare ros2 primary");
            Check(evidence.Contains("OS", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("Unity version", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("ROS2 distro", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("RMW implementation", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("ROS2 For Unity version/source", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("runtime mode", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("runtime root", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("Assets/Ros2ForUnity", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("node list", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("topic info -v /tf", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("topic info -v /scan", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("/tf echo", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("/scan echo", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("RViz2 TF observation", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("RViz2 LaserScan observation", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("screenshot", StringComparison.OrdinalIgnoreCase)
                  && evidence.Contains("verdict", StringComparison.OrdinalIgnoreCase),
                "128F-3: evidence template captures CLI, runtime, RViz2, screenshot, and verdict evidence");
            Check(!ContainsAny(combined, new[]
                  {
                      "supports PointCloud2",
                      "supports MarkerArray",
                      "supports CameraInfo",
                      "supports Image",
                      "supports MCAP replay fanout",
                      "supports rosbag2"
                  }),
                "128F-4: docs do not over-claim deferred ROS2 standard visualization support");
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
                "128G-1: core SDK production surface has no hard R2FU or standard ROS2 message references"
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
                "128G-2: optional package Runtime keeps R2FU/message references behind compile guards"
                + (optionalRuntimeHits.Count == 0 ? string.Empty : " (" + string.Join(", ", optionalRuntimeHits) + ")"));
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase128\"", StringComparison.Ordinal)
                  && registry.Contains("Phase128Validation.Validate", StringComparison.Ordinal),
                "128H-1: validation registry wires --phase128");
        }

        private static void VerifyRuntimePackageIdentityStillPresent()
        {
            using var package = JsonDocument.Parse(ReadRepoText(RuntimePackage + "/package.json"));
            using var manifest = JsonDocument.Parse(ReadRepoText(RuntimePackage + "/RuntimeSupport/runtime-manifest.json"));
            using var inventory = JsonDocument.Parse(ReadRepoText(OptionalPackage + "/Compliance/r2fu-jazzy-win64-runtime-inventory.json"));
            var digest = inventory.RootElement.GetProperty("sha256").GetString();
            Check(package.RootElement.GetProperty("name").GetString() == "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
                  && digest?.Length == 64 && manifest.RootElement.GetProperty("artifactSha256").GetString() == digest,
                "128I-1: selected Jazzy runtime matches the verified artifact inventory");
        }

        private static IEnumerable<string> CoreProductionForbiddenTokens()
        {
            return new[]
            {
                "using ROS2;",
                "ROS2UnityComponent",
                "ROS2Node",
                "IPublisher<",
                "tf2_msgs.msg",
                "sensor_msgs.msg"
            };
        }

        private static IEnumerable<string> OptionalRuntimeForbiddenTokens()
        {
            return new[]
            {
                "using ROS2;",
                "namespace ROS2",
                "ROS2UnityComponent",
                "ROS2Node",
                "IPublisher<",
                "ISubscription<",
                "tf2_msgs",
                "sensor_msgs"
            };
        }

        private static bool AllR2fuReferencesAreGuarded(string text)
        {
            return PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(
                text, Define, PhaseRos2ForUnityValidationHelpers.R2fuGuardTokens, out _);
        }

        private static bool ContainsAny(string text, IEnumerable<string> tokens)
        {
            return tokens.Any(token => text.Contains(token, StringComparison.OrdinalIgnoreCase));
        }

        private static IEnumerable<string> ExistingTextFilesOrSingleFile(string relativePath)
        {
            var path = RepoPath(relativePath);
            if (File.Exists(path))
                return new[] { path };
            if (!Directory.Exists(path))
                return Array.Empty<string>();

            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Where(IsTextFile)
                .ToArray();
        }

        private static bool IsTextFile(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);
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

        private static string Rel(string path)
        {
            return path.Replace(RepoRoot() + Path.DirectorySeparatorChar, string.Empty)
                .Replace('\\', '/');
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
