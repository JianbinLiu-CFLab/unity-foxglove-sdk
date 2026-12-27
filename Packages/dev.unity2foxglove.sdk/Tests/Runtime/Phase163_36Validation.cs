// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-36 Unity demo scene and project-settings review closure.

using System;
using System.IO;
using System.Text;
using YamlDotNet.RepresentationModel;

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
            var projectName = ReadYamlScalar(repoRoot, "Unity2Foxglove/ProjectSettings/ProjectSettings.asset", "PlayerSettings", "projectName");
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

        internal static string ReadYamlScalar(string repoRoot, string relativePath, string sectionKey, string key)
        {
            var path = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var sb = new StringBuilder();
            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith("%YAML", StringComparison.Ordinal) || line.StartsWith("%TAG", StringComparison.Ordinal))
                    continue;
                if (line.StartsWith("--- ", StringComparison.Ordinal))
                {
                    sb.AppendLine("---");
                    continue;
                }
                sb.AppendLine(line);
            }

            var yaml = new YamlStream();
            using (var reader = new StringReader(sb.ToString()))
                yaml.Load(reader);

            var sectionNode = new YamlScalarNode(sectionKey);
            var keyNode = new YamlScalarNode(key);
            foreach (var document in yaml.Documents)
            {
                if (document.RootNode is YamlMappingNode root
                    && root.Children.TryGetValue(sectionNode, out var sectionValue)
                    && sectionValue is YamlMappingNode sectionMap
                    && sectionMap.Children.TryGetValue(keyNode, out var scalarNode)
                    && scalarNode is YamlScalarNode scalar)
                {
                    return scalar.Value ?? string.Empty;
                }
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
