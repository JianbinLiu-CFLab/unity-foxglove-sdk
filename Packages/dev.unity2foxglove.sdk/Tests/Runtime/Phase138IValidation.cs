// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 138I validation for full-fidelity OS-2-128 10Hz point-cloud throughput.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Sensors.Lidar;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Regression checks for the Phase 138I full-fidelity OS-2-128 throughput path.
    /// </summary>
    public static class Phase138IValidation
    {
        private static readonly Dictionary<string, string> SourceCache = new Dictionary<string, string>();

        private const int FullFidelityPointCount = 128 * 2048;
        private const string VirtualLidarRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs";
        private const string VirtualLidarScanSchedulerRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs";
        private const string VirtualLidarScanFramePublisherRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs";
        private const string PointCloudPublisherRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs";
        private const string PointCloudQoSReducerRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs";
        private const string PointCloudPublisherEditorRelativePath =
            "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs";
        private const string TransformPublisherRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs";
        private const string DemoEditorRelativePath =
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs";
        private const string DemoBootstrapRelativePath =
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs";
        private const string DemoVehicleRelativePath =
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs";
        private const string DemoReadmeRelativePath =
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/README.md";
        private const string ImportedDemoEditorRelativePath =
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.7/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs";
        private const string ImportedDemoBootstrapRelativePath =
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.7/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs";
        private const string ImportedDemoVehicleRelativePath =
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.7/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs";
        private const string SmokeSceneRelativePath =
            "Unity2Foxglove/Assets/Scenes/Phase138_Foxglove_MCAP_Smoke.unity";

        /// <summary>Run all Phase 138I checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 138I: Full-Fidelity OS-2-128 10Hz PointCloud Throughput ===");

            VerifyOs2128FullFidelityPattern();
            VerifyVirtualLidarIgnoresDemoVehicleSelfHits();
            VerifyOptInDiagnostics();
            VerifyAsyncRaycastStateMachine();
            VerifyDracoDocumentationIsCurrent();
            VerifyValidationWiring();
            VerifyUnityDebugAliases();
            VerifyVirtualLidarMainThreadIsolation();
            VerifyTransformPublisherUsesSensorClock();
            VerifyVirtualLidarStableSourceRateCap();
            VerifyVirtualLidarPointSnapshotAsmdefBoundary();
            VerifyMetadataOnlyNativeDracoFrameCountsValidPoints();
            VerifyVirtualLidarNativeDracoPublishRateCap();
            VerifyManagedDracoRejectsMetadataOnlyFramesBeforePinning();

            Console.WriteLine("Phase 138I: all checks passed.");
            Console.WriteLine();
        }

        private static void VerifyOs2128FullFidelityPattern()
        {
            Check(LidarModelRegistry.TryGet(LidarVendor.Ouster, "OS-2-128", out var spec),
                "138I-1: OS-2-128 resolves from the model registry");

            var fullPattern = LidarScanPatternFactory.Create(spec, "2048x10", 1);
            Check(fullPattern.RayCount == FullFidelityPointCount,
                "138I-2: OS-2-128 2048x10 columnStep=1 produces 262144 rays");
            Check(Math.Abs(fullPattern.ScanRateHz - 10.0) < 0.0001,
                "138I-3: OS-2-128 2048x10 scan mode runs at 10Hz");

            var reducedPattern = LidarScanPatternFactory.Create(spec, "2048x10", 4);
            Check(reducedPattern.RayCount < FullFidelityPointCount,
                "138I-4: validation catches the old columnStep=4 reduced-fidelity path");
        }

        private static void VerifyVirtualLidarIgnoresDemoVehicleSelfHits()
        {
            // 138I-35 migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.
        }

        private static void VerifyOptInDiagnostics()
        {
            // 138I-14 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138ILidarThroughputAndDracoContractsHold.
        }

        private static void VerifyAsyncRaycastStateMachine()
        {
            // 138I-17 and 138I-18 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138ILidarThroughputAndDracoContractsHold.
        }

        private static void VerifyDracoDocumentationIsCurrent()
        {
            // 138I-19 and 138I-20 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138ILidarThroughputAndDracoContractsHold.
        }

        private static void VerifyValidationWiring()
        {
            // 138I-21 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase139RemoteMcapSmokeAndRegistryContractsHold.
        }

        private static void VerifyUnityDebugAliases()
        {
            // 138I-23 migrated to PointCloudAndMazeDemoContractTests and RuntimePhase138And139SensorAndReplayContractsTests.
        }

        private static void VerifyVirtualLidarMainThreadIsolation()
        {
            // 138I-24 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138ILidarThroughputAndDracoContractsHold.
        }

        private static void VerifyTransformPublisherUsesSensorClock()
        {
            // 138I-36 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138ILidarThroughputAndDracoContractsHold.
        }

        private static void VerifyVirtualLidarStableSourceRateCap()
        {
            // 138I-25 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138ILidarThroughputAndDracoContractsHold.
        }

        private static void VerifyVirtualLidarPointSnapshotAsmdefBoundary()
        {
            // 138I-27 migrated to PointCloudAndMazeDemoContractTests and RuntimePhase138And139SensorAndReplayContractsTests.
        }

        private static void VerifyMetadataOnlyNativeDracoFrameCountsValidPoints()
        {
            var metadataOnlyFrame = new PointCloudFrame
            {
                FrameId = "os_lidar",
                ValidCount = 123
            };

            Check(metadataOnlyFrame.GetPointCount() == 123,
                "138I-28: metadata-only native Draco frames count ValidCount without managed points");
            Check(!DracoPointCloudNativeEncoder.TryEncode(metadataOnlyFrame, out _, out var encodeError)
                  && encodeError.Contains("requires managed Points", StringComparison.Ordinal)
                  && encodeError.Contains("TryEncodeVirtualLidarPoints", StringComparison.Ordinal),
                "138I-28B: metadata-only native Draco frames get an actionable managed-points diagnostic");
        }

        private static void VerifyVirtualLidarNativeDracoPublishRateCap()
        {
            // 138I-29..31 migrated to PointCloudAndMazeDemoContractTests and RuntimePhase138And139SensorAndReplayContractsTests.
        }

        private static void VerifyManagedDracoRejectsMetadataOnlyFramesBeforePinning()
        {
            var metadataOnlyFrame = new PointCloudFrame
            {
                FrameId = "os_lidar",
                ValidCount = 123
            };

            Check(!DracoPointCloudNativeEncoder.TryEncode(metadataOnlyFrame, out _, out var error)
                  && error.Contains("requires managed Points", StringComparison.Ordinal)
                  && error.Contains("TryEncodeVirtualLidarPoints", StringComparison.Ordinal),
                "138I-32: managed Draco encoder rejects metadata-only frames before indexing managed points");
        }

        private static string ReadRepoText(string relativePath)
        {
            if (SourceCache.TryGetValue(relativePath, out var cached))
                return cached;

            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException(
                    "Phase 138I cannot find the repository root while reading " + relativePath + ".");
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new InvalidOperationException($"Phase 138I cannot find expected file: {path}");
            var text = File.ReadAllText(path);
            SourceCache[relativePath] = text;
            return text;
        }

        private static string ReadPointCloudPublisherSources()
        {
            const string cacheKey = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher*.cs";
            if (SourceCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Phase 138I cannot find the repository root while reading point-cloud publisher partial sources.");

            var directory = Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.sdk",
                "Runtime",
                "Schemas",
                "Proto",
                "Publishers");
            var files = Directory.GetFiles(directory, "FoxglovePointCloudPublisher*.cs");
            Array.Sort(files, StringComparer.Ordinal);

            var text = string.Join(Environment.NewLine, Array.ConvertAll(files, File.ReadAllText));
            SourceCache[cacheKey] = text;
            return text;
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException($"Phase 138I validation failed: {label}");
            Console.WriteLine($"[PASS] {label}");
        }
    }
}
