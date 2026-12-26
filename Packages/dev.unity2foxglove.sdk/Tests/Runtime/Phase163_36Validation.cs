// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-36 Unity demo scene and project-settings review closure.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_36Validation
    {
        private const string PlaceholderReplayAdapterGuid = "b3d0f1e2a4b5c6d7e8f9a0b1c2d3e4f5";

        public static void Validate()
        {
            var repoRoot = Phase16Validation.FindRepoRoot()
                           ?? throw new DirectoryNotFoundException("Could not locate repository root.");

            VerifyReplayAdapterGuid(repoRoot);
            VerifySampleSceneDefaults(repoRoot);
            VerifyAcceptanceSceneRunsSmokes(repoRoot);
            VerifyProjectIdentityAndDocs(repoRoot);
            VerifyValidationWiring(repoRoot);

            Console.WriteLine("Phase 163-36: Unity scene and project settings checks passed.");
        }

        private static void VerifyReplayAdapterGuid(string repoRoot)
        {
            var meta = Read(repoRoot, "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs.meta");
            // Positive GUID check migrated to SensorCameraAndDemoSceneAssetContractsTests.
            Check(!meta.Contains(PlaceholderReplayAdapterGuid, StringComparison.Ordinal),
                "163-36A-1: replay adapter script meta uses an opaque random GUID");
        }

        private static void VerifySampleSceneDefaults(string repoRoot)
        {
            var sampleScene = Read(repoRoot, "Unity2Foxglove/Assets/Scenes/SampleScene.unity");

            // Positive scene defaults and sun links migrated to SensorCameraAndDemoSceneAssetContractsTests.
            Check(!sampleScene.Contains("Randomized probe values.", StringComparison.Ordinal)
                  && !sampleScene.Contains("random 334", StringComparison.Ordinal),
                "163-36B-1: SampleScene manual probe stores deterministic reset defaults");

            foreach (var required in new[]
                     {
                         "Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxgloveCameraPublisher\r\n  _manager: {fileID: 346350281}\r\n  _topic: /unity/camera",
                         "Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxglovePointCloudPublisher\r\n  _manager: {fileID: 346350281}\r\n  _topic: /unity/point_cloud",
                         "Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveSceneCubePublisher\r\n  _manager: {fileID: 346350281}\r\n  _topic: /scene",
                         "Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveTransformPublisher\r\n  _manager: {fileID: 346350281}\r\n  _topic: /tf",
                         "Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveReplayObjectAdapter\r\n  _manager: {fileID: 346350281}"
                     })
            {
                Check(ContainsUnityBlock(sampleScene, required),
                    "163-36B-5: SampleScene has explicit manager/topic block for " + required.Split('\r')[0]);
            }
        }

        private static void VerifyAcceptanceSceneRunsSmokes(string repoRoot)
        {
            // 163-36C-1 migrated to SensorCameraAndDemoSceneAssetContractsTests.
        }

        private static void VerifyProjectIdentityAndDocs(string repoRoot)
        {
            var project = Read(repoRoot, "Unity2Foxglove/ProjectSettings/ProjectSettings.asset");
            // Positive identity and EnterPlayMode checks migrated to SensorCameraAndDemoSceneAssetContractsTests.
            Check(!project.Contains("Untiy2Foxglove", StringComparison.Ordinal)
                  && !project.Contains("DefaultCompany", StringComparison.Ordinal)
                  && !project.Contains("com.Unity-Technologies.com.unity.template", StringComparison.Ordinal),
                "163-36D-1: demo project identity no longer uses template or misspelled values");

            var readme = Read(repoRoot, "Unity2Foxglove/README.md");
            Check(readme.Contains("Lyrical Win64 runtime package", StringComparison.Ordinal)
                  && readme.Contains("To use Humble or Jazzy instead", StringComparison.Ordinal)
                  && readme.Contains("Only `Assets/Scenes/SampleScene.unity` is included", StringComparison.Ordinal)
                  && readme.Contains("Editor/manual smoke scenes", StringComparison.Ordinal),
                "163-36D-3: demo README documents ROS2 runtime default and build-scene boundary");
        }

        private static void VerifyValidationWiring(string repoRoot)
        {
            // 163-36E-1 and 163-36E-2 migrated to SensorCameraAndDemoSceneAssetContractsTests.
            var registry = Read(repoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("Ci(\"--phase163-36\", \"Phase 163-36: phase163-36 Unity demo scene and project-settings review closure\", Phase163_36Validation.Validate", StringComparison.Ordinal),
                "163-36E-3: validation registry exposes --phase163-36");
        }

        private static bool ContainsUnityBlock(string text, string block)
            => text.Contains(block, StringComparison.Ordinal)
               || text.Contains(block.Replace("\r\n", "\n"), StringComparison.Ordinal);

        private static string Read(string repoRoot, string relativePath)
            => File.ReadAllText(Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        private static void Check(bool condition, string description)
        {
            if (!condition)
                throw new Exception("[FAIL] " + description);

            Console.WriteLine("[PASS] " + description);
        }
    }
}
