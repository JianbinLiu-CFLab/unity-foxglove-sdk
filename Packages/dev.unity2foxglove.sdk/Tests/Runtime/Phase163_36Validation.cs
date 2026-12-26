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
            // 163-36A-1 migrated to SensorCameraAndDemoSceneAssetContractsTests and R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests.
        }

        private static void VerifySampleSceneDefaults(string repoRoot)
        {
            var sampleScene = Read(repoRoot, "Unity2Foxglove/Assets/Scenes/SampleScene.unity");

            // 163-36B-1 and positive scene defaults migrated to SensorCameraAndDemoSceneAssetContractsTests and R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests.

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
            // Player identity fields and README prose migrated to SensorCameraAndDemoSceneAssetContractsTests
            // and R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests.
            // Preserve the structured YAML key check for Unity Cloud projectName so --phase163-36
            // keeps reporting the pre-existing ProjectSettings.asset projectName drift.
            var projectName = ReadYamlScalar(repoRoot, "Unity2Foxglove/ProjectSettings/ProjectSettings.asset", "projectName");
            Check(!string.Equals(projectName, "Untiy2Foxglove", StringComparison.Ordinal),
                "163-36D-1: demo project identity no longer uses template or misspelled values");
        }

        private static void VerifyValidationWiring(string repoRoot)
        {
            // 163-36E-1 and 163-36E-2 migrated to SensorCameraAndDemoSceneAssetContractsTests.
            var entry = PhaseValidationRegistry.Find(new[] { "--phase163-36" });
            Check(entry != null
                  && entry.Category == ValidationCategory.CiSafe
                  && entry.Run?.Method.DeclaringType == typeof(Phase163_36Validation)
                  && string.Equals(entry.Run.Method.Name, nameof(Validate), StringComparison.Ordinal),
                "163-36E-3: validation registry exposes --phase163-36");
        }

        private static string ReadYamlScalar(string repoRoot, string relativePath, string key)
        {
            var path = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            foreach (var raw in File.ReadAllLines(path))
            {
                var trimmed = raw.Trim();
                var colon = trimmed.IndexOf(':');
                if (colon <= 0)
                    continue;
                if (string.Equals(trimmed.Substring(0, colon).Trim(), key, StringComparison.Ordinal))
                    return trimmed.Substring(colon + 1).Trim();
            }
            return string.Empty;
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
