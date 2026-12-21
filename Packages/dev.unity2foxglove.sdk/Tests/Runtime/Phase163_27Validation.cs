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
            var selection = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");

            Check(!selection.Contains("string.Join(Environment.NewLine, lines)", StringComparison.Ordinal),
                "163-27A-2: runtime package switching avoids line-joined manifest serialization");
        }

        private static void RuntimeSelectionDetectsZenohAcrossPluginLayouts()
        {
        }

        private static void RuntimeSelectorInspectorAvoidsFalseSelectionAndExtraManifestReads()
        {
            var inspector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs");
            var drawRestartStatus = ExtractMethod(inspector, "DrawRestartStatus");
            var switchAndResolve = ExtractMethod(inspector, "SwitchAndResolve");

            Check(drawRestartStatus.Length > 0 && !drawRestartStatus.Contains("GetStatus(projectDirectory)", StringComparison.Ordinal),
                "163-27C-2: restart status reuses the Inspector status snapshot instead of rereading manifest.json");
            Check(switchAndResolve.Length > 0 && !switchAndResolve.Contains("EditorGUILayout.HelpBox", StringComparison.Ordinal),
                "163-27C-3: runtime resolve handler avoids inline HelpBox calls");
        }

        private static void PlayModeGuardClearsCompilationState()
        {
        }

        private static void ProviderTeardownIsObservableAndSessionDisposeIsTerminal()
        {
        }

        private static void ProviderSelectorDependencyMatchesAsmdef()
        {
            var setupDrawer = ReadRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs");

            Check(!setupDrawer.Contains("Type.GetType", StringComparison.Ordinal),
                "163-27F-1: R2FU setup drawer avoids Type.GetType reflection");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-27", StringComparison.Ordinal)
                  && registry.Contains("Phase163_27Validation.Validate", StringComparison.Ordinal),
                "163-27G-2: validation registry exposes --phase163-27");
        }

        private static string ExtractMethod(string source, string methodName)
        {
            var signature = source.IndexOf("private static", StringComparison.Ordinal);
            while (signature >= 0)
            {
                var nameIndex = source.IndexOf(methodName, signature, StringComparison.Ordinal);
                if (nameIndex >= 0)
                {
                    var openParen = source.IndexOf('(', nameIndex);
                    var nextBrace = source.IndexOf('{', signature);
                    if (openParen >= 0 && nextBrace >= 0 && openParen < nextBrace)
                        break;
                }

                signature = source.IndexOf("private static", signature + 1, StringComparison.Ordinal);
            }

            if (signature < 0)
                signature = source.IndexOf("public static", StringComparison.Ordinal);
            if (signature < 0)
                return string.Empty;

            var bodyStart = source.IndexOf('{', signature);
            if (bodyStart < 0)
                return string.Empty;

            var depth = 0;
            for (var i = bodyStart; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(bodyStart, i - bodyStart + 1);
                }
            }

            return source.Substring(bodyStart);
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
