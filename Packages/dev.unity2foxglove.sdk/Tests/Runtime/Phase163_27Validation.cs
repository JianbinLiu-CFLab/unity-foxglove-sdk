// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-27 validation for R2FU runtime selection and play-mode guards.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_27Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-27: R2FU Runtime Selection and Guards ===");
            _passed = 0;

            RuntimeSelectionKeepsManifestWritesStable();
            RuntimeSelectionDetectsZenohAcrossPluginLayouts();
            RuntimeSelectorInspectorAvoidsFalseSelectionAndExtraManifestReads();
            PlayModeGuardClearsCompilationState();
            ProviderTeardownIsObservableAndSessionDisposeIsTerminal();
            ProviderSelectorDependencyMatchesAsmdef();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-27: {_passed} checks passed.");
        }

        private static void RuntimeSelectionKeepsManifestWritesStable()
        {
            // 163-27A-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void RuntimeSelectionDetectsZenohAcrossPluginLayouts()
        {
        }

        private static void RuntimeSelectorInspectorAvoidsFalseSelectionAndExtraManifestReads()
        {
            // 163-27C-2 and 163-27C-3 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void PlayModeGuardClearsCompilationState()
        {
        }

        private static void ProviderTeardownIsObservableAndSessionDisposeIsTerminal()
        {
        }

        private static void ProviderSelectorDependencyMatchesAsmdef()
        {
            // 163-27F-1 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 163-27G-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
