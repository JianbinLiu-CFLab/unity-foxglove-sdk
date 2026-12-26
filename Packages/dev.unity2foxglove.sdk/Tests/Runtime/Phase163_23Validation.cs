// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-23 validation for source generator and analyzer behavior.

using System;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_23Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-23: Source Generator and Analyzer Behavior ===");
            _passed = 0;

            NullableNumericSinkJsonUsesNumberTokens();
            ConditionDiagnosticsUseStableIds();
            DescriptorCarrierChunksLargeJson();
            UnknownGeneratorDiagnosticsFailClosed();
            AnalyzerReleaseTrackingPreservesHistory();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-23: {_passed} checks passed.");
        }

        private static void NullableNumericSinkJsonUsesNumberTokens()
        {
            // Positive check in 163-23A-3 migrated to FoxRunDescriptorManifestAndServiceEditorContractsTests;
            // negative check migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static void ConditionDiagnosticsUseStableIds()
        {
            var validator = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModelValidator.cs");
            var invalidOnlyIf = FoxRunGenerationModelValidator.Validate(new FoxRunGenerationModel(new[]
            {
                new FoxRunGenerationType(
                    "Demo",
                    "ConditionalTelemetry",
                    new[]
                    {
                        new FoxRunGenerationMember(
                            "Demo", "ConditionalTelemetry", "_speed", "field", "float",
                            true, false, "", "/phase163/condition", 10f, "",
                            (int)Components.FoxRunPolicy.FixedRate, 0f, "UnitTest", 0, "",
                            onlyIf: "not valid",
                            namedArgumentPresence: FoxRunNamedArgumentPresence.OnlyIf)
                    })
            }));

            Check(invalidOnlyIf.Any(diagnostic => diagnostic.Id == "FOXRUN015" && diagnostic.MemberName == "_speed"),
                "163-23B-1: invalid OnlyIf condition names use FOXRUN015");
            // 163-23B-2 is covered behaviorally by FoxRunGeneratorDiagnosticsAndChunkingTests; 163-23B-3 migrated to FoxRunDescriptorManifestAndServiceEditorContractsTests.
        }

        private static void DescriptorCarrierChunksLargeJson()
        {
            // 163-23C-1, 163-23C-2, and 163-23C-3 are covered behaviorally by FoxRunGeneratorDiagnosticsAndChunkingTests.
        }

        private static void UnknownGeneratorDiagnosticsFailClosed()
        {
            // 163-23D-1 and 163-23D-2 are covered behaviorally by FoxRunGeneratorDiagnosticsAndChunkingTests.
        }

        private static void AnalyzerReleaseTrackingPreservesHistory()
        {
            // 163-23F-1..163-23F-3 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 163-23G-1 migrated to FoxRunDescriptorManifestAndServiceEditorContractsTests;
            // source-text wiring in 163-23G-2 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
            Check(PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase163-23"),
                "163-23G-2: validation registry executes --phase163-23 in the default lane");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var current = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(current))
            {
                var candidate = Path.Combine(current, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;

                var parent = Directory.GetParent(current);
                if (parent == null)
                    break;
                current = parent.FullName;
            }

            throw new FileNotFoundException("Could not locate repo file: " + relativePath);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
