// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-33 validation for R2FU sample and RViz acceptance hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_33Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-33: R2FU Sample and RViz Acceptance Hardening ===");
            _passed = 0;

            VirtualLidarBuilderFilenameMatchesItsClass();
            TransformBridgeWarnsWhenRosTimeSecondsClamp();
            Phase160RvizUsesSensorDataQosForPointCloud2();
            LyricalZenohConfigMirrorsAreDocumentedAndChecked();
            Ros2SampleReviewFalsePositivesRemainGuarded();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-33: {_passed} checks passed.");
        }

        private static void VirtualLidarBuilderFilenameMatchesItsClass()
        {
            foreach (var root in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/Virtual LiDAR PointCloud2 Digital Twin",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/Virtual LiDAR PointCloud2 Digital Twin",
            })
            {
                Check(File.Exists(RepoPath(root + "/Phase138CPointCloud2MessageBuilder.cs"))
                      && File.Exists(RepoPath(root + "/Phase138CPointCloud2MessageBuilder.cs.meta"))
                      && !File.Exists(RepoPath(root + "/Phase129PointCloud2MessageBuilder.cs"))
                      && !File.Exists(RepoPath(root + "/Phase129PointCloud2MessageBuilder.cs.meta")),
                    "163-33A: Phase138c virtual LiDAR builder file name matches its Phase138C class in " + root);
            }
        }

        private static void TransformBridgeWarnsWhenRosTimeSecondsClamp()
        {
            // Migrated to Ros2SmokeBridgeAndSchemaRegistryStructuralContractTests.R2fuTransformClampAndSampleHardeningContractsHold.
        }

        private static void Phase160RvizUsesSensorDataQosForPointCloud2()
        {
            var script = ReadRepoText("Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance.py");
            var display = ExtractPythonFunction(script, "pointcloud_display");

            // Positive checks (163-33D) migrated to test_ros2_smoke_rviz_and_bridge_script_contracts.py.
            Check(!string.IsNullOrEmpty(display)
                  && !display.Contains("Reliability Policy: Reliable", StringComparison.Ordinal),
                "163-33D: Phase160 RViz PointCloud2 display matches R2FU sensor-data QoS");
        }

        private static void LyricalZenohConfigMirrorsAreDocumentedAndChecked()
        {
            // 163-33E migrated to test_ros2_smoke_rviz_and_bridge_script_contracts.py;
            // 163-33F (Lyrical README + builder byte-identical mirror contract) migrated to SchemaGeneratorMcapConformanceAndRos2ValidatorContractsTests.
        }

        private static void Ros2SampleReviewFalsePositivesRemainGuarded()
        {
            var ros2BridgeSample = RepoPath("Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample");
            Check(File.Exists(Path.Combine(ros2BridgeSample, "README.md"))
                  && File.Exists(Path.Combine(ros2BridgeSample, "Scenes", "Ros2BridgeSample.unity"))
                  && File.Exists(Path.Combine(ros2BridgeSample, "Scripts", "Ros2BridgeSampleController.cs")),
                "163-33G: Ros2BridgeSample is populated and not an empty package sample");

            var phase132Readme = ReadRepoText(
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 Standard Message Expansion/README.md");
            Check(phase132Readme.Contains("This sample does not publish `/tf`", StringComparison.Ordinal)
                  && phase132Readme.Contains("not the pass/fail gate", StringComparison.Ordinal)
                  && phase132Readme.Contains("No transform", StringComparison.Ordinal),
                "163-33H: Phase132 documents the no-TF RViz helper boundary");

            // 163-33I migrated to test_ros2_smoke_rviz_and_bridge_script_contracts.py.
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase163-33\", \"Phase 163-33: validation for R2FU sample and RViz acceptance hardening\", Phase163_33Validation.Validate", StringComparison.Ordinal),
                "163-33K: validation registry exposes --phase163-33");
        }

        private static string ExtractPythonFunction(string source, string name)
        {
            var marker = "def " + name + "(";
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var startLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length >= marker.Length
                    && string.Equals(lines[i].Substring(0, marker.Length), marker, StringComparison.Ordinal))
                {
                    startLine = i;
                    break;
                }
            }
            if (startLine < 0)
                return string.Empty;

            var endLine = lines.Length;
            for (var i = startLine + 1; i < lines.Length; i++)
            {
                if (lines[i].Length >= 4
                    && string.Equals(lines[i].Substring(0, 4), "def ", StringComparison.Ordinal))
                {
                    endLine = i;
                    break;
                }
            }
            return string.Join("\n", lines, startLine, endLine - startLine);
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = RepoPath(relativePath);
            return relativePath.EndsWith(".py", StringComparison.Ordinal)
                ? PhaseValidationSourceHelpers.ReadSplitPythonSourcePath(path)
                : File.ReadAllText(path);
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
