using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_25Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-25 Tests ---");
            _passed = 0;

            VerifyManagerEditorCachesSerializedPropertiesAndUrls();
            VerifyManagerEditorCachesRuntimeSnapshotsPerRepaint();
            VerifyR2fuProviderOwnsSelectorDirectly();
            VerifyPointCloudEditorCachesSerializedProperties();
            VerifyRegistry();

            Console.WriteLine("Phase 164-25: " + _passed + " checks passed.\n");
        }

        private static void VerifyManagerEditorCachesSerializedPropertiesAndUrls()
        {
            // 164-25A-4 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyManagerEditorCachesRuntimeSnapshotsPerRepaint()
        {
            // 164-25B-3 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyR2fuProviderOwnsSelectorDirectly()
        {
            // Type.GetType and GetMethod checks migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
            var providerDrawer = Read(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs");

            Check(providerDrawer.Length > 0
                  && PhaseValidationSourceHelpers
                      .InvocationCount(
                          providerDrawer,
                          "DrawActiveRuntimeSelector") == 0,
                "164-25C-2: the unconstrained setup drawer avoids reflection and native-drawer duplication");
        }

        private static void VerifyPointCloudEditorCachesSerializedProperties()
        {
            // 164-25E-1, 164-25E-4, and 164-25F-2 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests and ManagerMcapCodecAndBoundaryContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-25F-1 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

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
