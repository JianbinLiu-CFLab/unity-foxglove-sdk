using System;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_36Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-36 Tests ---");
            _passed = 0;

            VerifyEditorSceneLoadAvoidsForcedGc();
            VerifyRenderPipelineAvoidsOpaqueCopy();
            VerifyBuildStrippingForUnusedLightingVariants();
            VerifySmokeScenesAvoidUnusedLightingWork();
            VerifyDeferredMaterialExtractionBoundary();
            VerifyRegistry();

            Console.WriteLine("Phase 164-36: " + _passed + " checks passed.\n");
        }

        private static void VerifyEditorSceneLoadAvoidsForcedGc()
        {
            // 164-36A-1 migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.
        }

        private static void VerifyRenderPipelineAvoidsOpaqueCopy()
        {
            // 164-36B-1 migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.
        }

        private static void VerifyBuildStrippingForUnusedLightingVariants()
        {
            // 164-36C-1 and 164-36C-2 migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.
        }

        private static void VerifySmokeScenesAvoidUnusedLightingWork()
        {
            foreach (var scenePath in SmokeScenePaths)
            {
                var sceneLines = Read(scenePath).Replace("\r\n", "\n").Split('\n')
                    .Select(line => line.Trim())
                    .ToArray();
                Check(sceneLines.Any(line => string.Equals(line, "m_AmbientMode: 3", StringComparison.Ordinal)),
                    "164-36D-1: " + scenePath + " uses color ambient instead of skybox ambient");
                Check(sceneLines.Any(line => string.Equals(line, "m_EnableBakedLightmaps: 0", StringComparison.Ordinal)),
                    "164-36D-2: " + scenePath + " disables baked lightmaps without lighting data");
                Check(sceneLines.Any(line => string.Equals(line, "m_LightingDataAsset: {fileID: 20201, guid: 0000000000000000f000000000000000, type: 0}", StringComparison.Ordinal)),
                    "164-36D-3: " + scenePath + " still has no baked lighting data asset");
            }
        }

        private static void VerifyDeferredMaterialExtractionBoundary()
        {
            // 164-36E-1 migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-36\"", StringComparison.Ordinal), "164-36F-1: validation registry exposes Phase164-36");
            // 164-36F-2 migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.
        }

        private static readonly string[] SmokeScenePaths =
        {
            "Unity2Foxglove/Assets/Scenes/Phase138_Foxglove_MCAP_Smoke.unity",
            "Unity2Foxglove/Assets/Scenes/Phase110Acceptance.unity",
            "Unity2Foxglove/Assets/Scenes/RViz2_Smokes.unity"
        };

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
