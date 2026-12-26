// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-32 validation for Lyrical runtime selection and Zenoh package hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_32Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-32: Lyrical Runtime Selection Hardening ===");
            _passed = 0;

            RuntimeSelectorEditsManifestThroughJsonAst();
            RuntimeSelectorScopesCommunicationModePerRuntime();
            RuntimeSelectorSurfacesMissingZenohPayload();
            LyricalRuntimeCapturesSourcedDistroBeforeStandalonePatch();
            LyricalRuntimeAvoidsDuplicateWindowsStandaloneSetup();
            LyricalRuntimeLifecycleLogsAvoidEditorStackTraceExtraction();
            LyricalRuntimeDoesNotRestartAfterSharedShutdown();
            LyricalZenohPlayModeRequiresRunningRouter();
            LyricalZenohSessionDefaultsAreUnitySafe();
            LyricalValidationUsesRepoRootDiscovery();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-32: {_passed} checks passed.");
        }

        private static void RuntimeSelectorEditsManifestThroughJsonAst()
        {
            // 163-32A-1 and 163-32A-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void RuntimeSelectorScopesCommunicationModePerRuntime()
        {
        }

        private static void RuntimeSelectorSurfacesMissingZenohPayload()
        {
            // 163-32C-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void LyricalRuntimeCapturesSourcedDistroBeforeStandalonePatch()
        {
        }

        private static void LyricalRuntimeLifecycleLogsAvoidEditorStackTraceExtraction()
        {
            // 163-32D-3 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void LyricalRuntimeAvoidsDuplicateWindowsStandaloneSetup()
        {
            // 163-32D-4 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void LyricalRuntimeDoesNotRestartAfterSharedShutdown()
        {
            // 163-32E-1 migrated to Ros2ForUnityLifecycleAndBridgeCatalogContractsTests.
        }

        private static void LyricalZenohPlayModeRequiresRunningRouter()
        {
        }

        private static void LyricalZenohSessionDefaultsAreUnitySafe()
        {
            foreach (var relativePath in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
            })
            {
                Check(R2fuLyricalRuntimePackageValidation.ZenohSessionDefaultsMatch(ReadRepoText(relativePath)),
                    "163-32G-session: Lyrical Zenoh session defaults are non-fatal, bounded, and adminspace-off for " + relativePath);
            }
        }

        private static void LyricalValidationUsesRepoRootDiscovery()
        {
            // 163-32I migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 163-32J-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static string ExtractCSharpMethod(string source, string methodName)
            => PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                source,
                methodName,
                "UNITY_EDITOR");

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
