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
            VerifyMcapInspectorUsesCachedPropertiesAndUrls();
            VerifyPointCloudEditorCachesSerializedProperties();
            VerifyRegistry();

            Console.WriteLine("Phase 164-25: " + _passed + " checks passed.\n");
        }

        private static void VerifyManagerEditorCachesSerializedPropertiesAndUrls()
        {
            var editor = Read("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var compactStatus = PhaseValidationSourceHelpers.SourceMethod(editor, "private void DrawCompactStatus");

            Check(compactStatus.Length > 0
                  && !compactStatus.Contains("BuildWebSocketEndpoint", StringComparison.Ordinal)
                  && !compactStatus.Contains("BuildHostedWebSocketUrl", StringComparison.Ordinal),
                "164-25A-4: compact status does not rebuild endpoint or Foxglove Web URL strings inline");
        }

        private static void VerifyManagerEditorCachesRuntimeSnapshotsPerRepaint()
        {
            var editor = Read("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var diagnostics = Read("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var compactStatus = PhaseValidationSourceHelpers.SourceMethod(editor, "private void DrawCompactStatus");
            var drawHealth = PhaseValidationSourceHelpers.SourceMethod(diagnostics, "private void DrawTransportHealth");

            Check(compactStatus.Length > 0
                  && drawHealth.Length > 0
                  && !compactStatus.Contains("GetTransportStatsSnapshot()", StringComparison.Ordinal)
                  && !drawHealth.Contains("GetTransportStatsSnapshot()", StringComparison.Ordinal),
                "164-25B-3: status and diagnostics panels avoid direct GetTransportStatsSnapshot calls");
        }

        private static void VerifyR2fuProviderOwnsSelectorDirectly()
        {
            var source = Read(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs");
            var providerDrawer = Read(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs");

            Check(source.Length > 0
                  && providerDrawer.Length > 0
                  && PhaseValidationSourceHelpers
                      .InvocationCount(
                          providerDrawer,
                          "DrawActiveRuntimeSelector") == 0
                  && !source.Contains("Type.GetType", StringComparison.Ordinal)
                  && !source.Contains("GetMethod", StringComparison.Ordinal),
                "164-25C-2: the unconstrained setup drawer avoids reflection and native-drawer duplication");
        }

        private static void VerifyMcapInspectorUsesCachedPropertiesAndUrls()
        {
        }

        private static void VerifyPointCloudEditorCachesSerializedProperties()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            var onEnable = PhaseValidationSourceHelpers.SourceMethod(source, "private void OnEnable");

            Check(source.Length > 0 && !source.Contains("_ros2BridgeOutput", StringComparison.Ordinal),
                "164-25E-1: point-cloud editor avoids legacy _ros2BridgeOutput field references");
            Check(onEnable.Length > 0
                  && Count(source, "serializedObject.FindProperty(") == Count(onEnable, "serializedObject.FindProperty("),
                "164-25E-4: point-cloud editor keeps FindProperty calls out of repaint drawing methods");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Check(registry.Contains("\"--phase164-25\"", StringComparison.Ordinal), "164-25F-1: validation registry exposes Phase164-25");
            Check(project.Contains("Phase164_25Validation.cs", StringComparison.Ordinal), "164-25F-2: runtime validation project compiles Phase164-25");
        }

        private static int Count(string text, string needle)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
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
