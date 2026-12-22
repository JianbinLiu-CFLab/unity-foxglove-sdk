// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-25 validation for Inspector UI lifecycle and state guards.

using System;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_25Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-25: Manager and Publisher Inspector UI ===");
            _passed = 0;

            McapReplayPreflightCleansEditorCallbacks();
            ManagerInspectorAvoidsSerializedPropertyUndoConflicts();
            CameraPublisherInspectorUsesInstanceState();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-25: {_passed} checks passed.");
        }

        private static void McapReplayPreflightCleansEditorCallbacks()
        {
            var drawer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/McapReplayPreflightDrawer.cs");
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");

            Check(!manager.Contains("_ros2BridgeHealthDrawer", StringComparison.Ordinal),
                "163-25A-3: core Manager owns MCAP cleanup while the Bridge package owns health-drawer cleanup");
            Check(!drawer.Contains("right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc)", StringComparison.Ordinal),
                "173-023B: latest recording search streams candidates and compares precomputed write timestamps");
        }

        private static void ManagerInspectorAvoidsSerializedPropertyUndoConflicts()
        {
            var mcap = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var replayBlock = PhaseValidationSourceHelpers.SourceMethod(mcap, "private void DrawReplayAutoPlayControl()");

            Check(!replayBlock.Contains("Undo.RecordObject", StringComparison.Ordinal)
                  && !replayBlock.Contains("EditorUtility.SetDirty", StringComparison.Ordinal),
                "163-25C-1: replay auto-play coercion relies on SerializedProperty apply without double undo");
        }

        private static void CameraPublisherInspectorUsesInstanceState()
        {
            var camera = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");

            Check(!camera.Contains("private static bool _showAdvancedJpeg", StringComparison.Ordinal)
                  && !camera.Contains("private static bool _showDiagnostics", StringComparison.Ordinal)
                  && !camera.Contains("_showRos2Outputs", StringComparison.Ordinal),
                "163-25E-1: camera publisher foldout state is instance-scoped");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-25", StringComparison.Ordinal)
                  && registry.Contains("Phase163_25Validation.Validate", StringComparison.Ordinal),
                "163-25F-2: validation registry exposes --phase163-25");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException(label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
