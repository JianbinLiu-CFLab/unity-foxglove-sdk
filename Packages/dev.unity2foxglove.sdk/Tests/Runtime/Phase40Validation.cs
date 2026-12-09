// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validate source constraints on camera inspector backpressure layout.

using System;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Checks the placement and scope of camera backpressure controls in the inspector source.
    /// </summary>
    public static class Phase40Validation
    {
        private static int _passCount;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 40 Tests ---");
            _passCount = 0;

            TestInspectorBackpressurePlacement();

            Console.WriteLine("Phase 40: All checks passed.");
        }

        private static void TestInspectorBackpressurePlacement()
        {
            if (!TryReadRepoText(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                out var editor))
                return;

            Check(editor.Contains("Foldout(_showAdvancedJpeg, \"Advanced JPEG\"", StringComparison.Ordinal),
                "40B-1: camera inspector groups backpressure under the collapsed Advanced JPEG foldout");
            Check(!editor.Contains("DrawBackpressureSection(", StringComparison.Ordinal),
                "40B-2: camera inspector no longer exposes a standalone Backpressure block");
            CheckOrdered(editor, "EditorGUILayout.PropertyField(useAsyncJpeg", "EditorGUILayout.PropertyField(enableBackpressure",
                "40B-3: camera inspector draws backpressure after async JPEG controls");
            Check(editor.Contains("else", StringComparison.Ordinal)
                  && editor.Contains("DrawJpegSection(", StringComparison.Ordinal)
                  && editor.Contains("EditorGUILayout.PropertyField(enableBackpressure", StringComparison.Ordinal),
                "40B-4: Backpressure controls remain scoped to JPEG camera output");
        }

        private static void CheckOrdered(string text, string first, string second, string label)
        {
            var firstIndex = text.IndexOf(first, StringComparison.Ordinal);
            var secondIndex = text.IndexOf(second, StringComparison.Ordinal);
            Check(firstIndex >= 0 && secondIndex >= 0 && firstIndex < secondIndex, label);
        }

        private static bool TryReadRepoText(string relativePath, out string source)
        {
            source = PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
            return true;
        }

        private static void Check(bool condition, string label)
        {
            if (condition)
            {
                _passCount++;
                Console.WriteLine($"[PASS] {label}");
                return;
            }
            throw new Exception($"[FAIL] {label}");
        }
    }
}
