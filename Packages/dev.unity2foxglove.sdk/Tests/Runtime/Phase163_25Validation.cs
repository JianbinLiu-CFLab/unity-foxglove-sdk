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
            // 163-25A-3 and 173-023B migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void ManagerInspectorAvoidsSerializedPropertyUndoConflicts()
        {
            // 163-25C-1 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void CameraPublisherInspectorUsesInstanceState()
        {
            // 163-25E-1 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 163-25F-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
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
