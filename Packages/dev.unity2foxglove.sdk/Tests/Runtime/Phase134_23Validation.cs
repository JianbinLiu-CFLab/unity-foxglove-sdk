// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-23 validation for split SDK and Provider sample import boundaries.

using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_23Validation.
    /// </summary>
    public static class Phase134_23Validation
    {
        private const string PackageRoot = "Packages/dev.unity2foxglove.sdk";
        private const string SamplesRoot = PackageRoot + "/Samples~";
        private const string BridgePackageRoot = "Packages/dev.unity2foxglove.ros2bridge";
        private const string BridgeSamplesRoot = BridgePackageRoot + "/Samples~";
        private const string ReleaseValidator = "Scripts/package/validate_unity_package.py";

        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            _passed = 0;

            VerifyPackageSampleDeclarations();
            VerifySampleImportAssets();
            VerifySampleMetaCoverage();
            VerifySampleScriptBoundaries();
            VerifyDeepWikiSampleFindingsAreClosed();

            Console.WriteLine($"Phase134_23Validation: PASS ({_passed} checks)");
        }

        private static void VerifyPackageSampleDeclarations()
        {
            var packageJson = JObject.Parse(ReadRepoFile(PackageRoot + "/package.json"));
            var samples = packageJson["samples"] as JArray
                          ?? throw new InvalidOperationException("package.json samples must be an array");
            var bridgePackageJson = JObject.Parse(ReadRepoFile(BridgePackageRoot + "/package.json"));
            var bridgeSamples = bridgePackageJson["samples"] as JArray
                                ?? throw new InvalidOperationException("Bridge package.json samples must be an array");

            Check(samples.Count == 3 && bridgeSamples.Count == 1,
                "134-23-A1: core declares three neutral samples and Bridge declares its one Provider sample");
            VerifySampleDeclaration(samples, PackageRoot, "Basic Visualization", "Samples~/BasicVisualization");
            VerifySampleDeclaration(samples, PackageRoot, "Full Demo Visualization", "Samples~/FullDemoVisualization");
            VerifySampleDeclaration(bridgeSamples, BridgePackageRoot, "ROS2 Bridge Sample", "Samples~/Ros2BridgeSample");
            VerifySampleDeclaration(samples, PackageRoot, "Virtual LiDAR Maze Demo", "Samples~/Virtual LiDAR Maze Demo");
        }

        private static void VerifySampleImportAssets()
        {
            RequireSampleFile(SamplesRoot, "BasicVisualization/FoxgloveSimpleLayout.json", "134-23-B1: Basic sample layout asset exists");
            RequireSampleFile(SamplesRoot, "BasicVisualization/Scenes/BasicVisualization.unity", "134-23-B2: Basic sample scene exists");
            RequireSampleFile(SamplesRoot, "FullDemoVisualization/FoxgloveFullLayout.json", "134-23-B3: Full demo layout asset exists");
            RequireSampleFile(SamplesRoot, "FullDemoVisualization/Scenes/FullDemoVisualization.unity", "134-23-B5: Full demo scene exists");
            RequireSampleFile(SamplesRoot, "FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs", "134-23-B6: Full demo setup script exists");
            RequireSampleFile(BridgeSamplesRoot, "Ros2BridgeSample/FoxgloveRos2BridgeLayout.json", "134-23-B7: ROS2 bridge sample layout asset exists");
            RequireSampleFile(BridgeSamplesRoot, "Ros2BridgeSample/Scenes/Ros2BridgeSample.unity", "134-23-B8: ROS2 bridge sample scene exists");
            RequireSampleFile(BridgeSamplesRoot, "Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs", "134-23-B9: ROS2 bridge sample controller exists");
            RequireSampleFile(BridgeSamplesRoot, "Ros2BridgeSample/Scripts/Ros2BridgeSamplePointCloud.cs", "134-23-B10: ROS2 bridge point cloud helper exists");
            RequireSampleFile(BridgeSamplesRoot, "Ros2BridgeSample/Scripts/Ros2BridgeSampleLaserScan.cs", "134-23-B11: ROS2 bridge laser scan helper exists");
        }

        private static void VerifySampleMetaCoverage()
        {
            VerifyMetaSidecar(SamplesRoot, "BasicVisualization/FoxgloveSimpleLayout.json", "134-23-C1: Basic layout has Unity meta sidecar");
            VerifyMetaSidecar(SamplesRoot, "BasicVisualization/Scenes/BasicVisualization.unity", "134-23-C2: Basic scene has Unity meta sidecar");
            VerifyMetaSidecar(SamplesRoot, "FullDemoVisualization/FoxgloveFullLayout.json", "134-23-C3: Full demo layout has Unity meta sidecar");
            VerifyMetaSidecar(SamplesRoot, "FullDemoVisualization/Scenes/FullDemoVisualization.unity", "134-23-C5: Full demo scene has Unity meta sidecar");
            VerifyMetaSidecar(SamplesRoot, "FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs", "134-23-C6: Full demo setup has Unity meta sidecar");
            VerifyMetaSidecar(BridgeSamplesRoot, "Ros2BridgeSample/FoxgloveRos2BridgeLayout.json", "134-23-C7: ROS2 bridge layout has Unity meta sidecar");
            VerifyMetaSidecar(BridgeSamplesRoot, "Ros2BridgeSample/Scenes/Ros2BridgeSample.unity", "134-23-C8: ROS2 bridge scene has Unity meta sidecar");
            VerifyMetaSidecar(BridgeSamplesRoot, "Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs", "134-23-C9: ROS2 bridge controller has Unity meta sidecar");
            VerifyMetaSidecar(BridgeSamplesRoot, "Ros2BridgeSample/Scripts/Ros2BridgeSamplePointCloud.cs", "134-23-C10: ROS2 bridge point cloud helper has Unity meta sidecar");
            VerifyMetaSidecar(BridgeSamplesRoot, "Ros2BridgeSample/Scripts/Ros2BridgeSampleLaserScan.cs", "134-23-C11: ROS2 bridge laser scan helper has Unity meta sidecar");
        }

        private static void VerifySampleScriptBoundaries()
        {
            var demoSetup = ReadRepoFile(SamplesRoot + "/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs");
            Check(!demoSetup.Contains("_resetSvcId", StringComparison.Ordinal),
                "134-23-E1: Full demo setup omits legacy _resetSvcId field");
        }

        private static void VerifyDeepWikiSampleFindingsAreClosed()
        {
            var demoSetup = ReadRepoFile(SamplesRoot + "/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs");
            Check(!demoSetup.Contains("Session.OnClientMessage += OnClientMessageReceived", StringComparison.Ordinal),
                "134-23-F1: Full demo avoids background Session.OnClientMessage subscription");
            Check(!demoSetup.Contains("Encoding.UTF8.GetString(payload)", StringComparison.Ordinal),
                "134-23-F2: Full demo avoids lenient Encoding.UTF8.GetString(payload)");
            Check(!demoSetup.Contains("FindGameObjectWithTag(\"Player\")", StringComparison.Ordinal)
                  && !demoSetup.Contains("using Player-tagged fallback object", StringComparison.Ordinal),
                "134-23-F5: Full demo stays inside its own Cube object boundary");

            var testLog = ReadRepoFile(SamplesRoot + "/FullDemoVisualization/Scripts/TestLog.cs");
            Check(!testLog.Contains("public Vector3 position;", StringComparison.Ordinal),
                "134-23-F14: Full demo FoxRun telemetry fields stay private");

            var triggerSmoke = ReadRepoFile(SamplesRoot + "/FullDemoVisualization/Scripts/FoxRunTriggerTelemetrySmoke.cs");
            Check(!triggerSmoke.Contains("Debug.Log($\"[FoxRunTriggerSmoke]", StringComparison.Ordinal),
                "134-23-F15: FoxRun trigger sample logs are editor/development-only");
        }

        private static void VerifySampleDeclaration(
            JArray samples,
            string packageRoot,
            string displayName,
            string expectedPath)
        {
            foreach (var item in samples)
            {
                if (string.Equals((string)item["displayName"], displayName, StringComparison.Ordinal))
                {
                    Check(string.Equals((string)item["path"], expectedPath, StringComparison.Ordinal),
                        "134-23-A2: package.json sample path is stable for " + displayName);
                    Check(Directory.Exists(RepoPath(packageRoot + "/" + expectedPath)),
                        "134-23-A3: package.json sample directory exists for " + displayName);
                    return;
                }
            }

            throw new InvalidOperationException("Missing package.json sample declaration: " + displayName);
        }

        private static void RequireSampleFile(
            string samplesRoot,
            string relativePath,
            string checkName)
        {
            Check(File.Exists(RepoPath(samplesRoot + "/" + relativePath)), checkName);
        }

        private static void VerifyMetaSidecar(
            string samplesRoot,
            string relativePath,
            string checkName)
        {
            Check(File.Exists(RepoPath(samplesRoot + "/" + relativePath + ".meta")), checkName);
        }

        private static string ReadRepoFile(string relativePath)
        {
            var path = RepoPath(relativePath);
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing repository file: " + relativePath, path);
            return File.ReadAllText(path);
        }

        private static string RepoPath(string relativePath)
        {
            return Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);
            _passed++;
            Console.WriteLine(name);
        }
    }
}
