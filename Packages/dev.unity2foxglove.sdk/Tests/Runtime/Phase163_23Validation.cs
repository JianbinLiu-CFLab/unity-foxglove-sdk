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
            var golden = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Fixtures/FoxRunGenerationModelFixture_FoxRun.golden.cs");

            Check(golden.Contains(
                      "__foxRunCapture_3_0.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture)",
                      StringComparison.Ordinal)
                  && !golden.Contains(
                      "__AppendFoxRunJsonString(__json, __foxRunCapture_3_0 == null ? null : __foxRunCapture_3_0.ToString())",
                      StringComparison.Ordinal),
                "163-23A-3: FoxRun golden baseline records nullable integer as JSON number");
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
            // 163-23B-2 is covered behaviorally by FoxRunGeneratorDiagnosticsAndChunkingTests.
            Check(validator.Contains("FoxRun OnlyIf condition member name is invalid or missing.", StringComparison.Ordinal)
                  && validator.Contains("FoxRun OnlyIf must name a bool field, bool property, or zero-argument bool method.", StringComparison.Ordinal),
                "163-23B-3: shared validator distinguishes missing and non-bool OnlyIf members");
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
            var shipped = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            var unshipped = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");

            foreach (var id in new[] { "FOXRUN006", "FOXRUN014", "FOXRUN018" })
            {
                Check(shipped.Contains(id + " | FoxRun |", StringComparison.Ordinal),
                    "163-23F-1: shipped analyzer release notes include " + id);
                Check(!unshipped.Contains(id + " | FoxRun |", StringComparison.Ordinal),
                    "163-23F-2: unshipped analyzer release notes no longer list shipped " + id);
            }

            Check(shipped.Contains("FOXRUN028 | FoxRun |", StringComparison.Ordinal)
                  && unshipped.Contains("FOXRUN203 | FoxRun |", StringComparison.Ordinal)
                  && unshipped.Contains(
                      "FOXRUN028 | FoxRun | Error | Retired; renumbered as FOXRUN203 and permanently reserved.",
                      StringComparison.Ordinal),
                "163-23F-3: analyzer release tracking preserves the retired FOXRUN028 history and records its replacement");
        }

        private static void PhaseWiringIsPresent()
        {
            var csproj = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(csproj.Contains("Phase163_23Validation.cs", StringComparison.Ordinal),
                "163-23G-1: runtime test project compiles Phase163_23Validation");
            Check(registry.Contains("\"--phase163-23\"", StringComparison.Ordinal)
                  && registry.Contains("Phase163_23Validation.Validate", StringComparison.Ordinal)
                  && PhaseValidationRegistry.DefaultValidations(false)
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
