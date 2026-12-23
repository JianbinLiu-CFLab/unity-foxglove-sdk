// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Ensures validation naming guardrails prevent new phase-only names and filenames.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Source-shape validation for validation naming guardrails.</summary>
    internal static class ValidationNamingGuardsValidation
    {
        private static int _passed;

        /// <summary>Runs validation naming guardrail checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("--- Validation Naming Guardrails Tests ---");
            _passed = 0;

            VerifyRegistryRejectsNewPhaseOnlyNames();
            // 164-59B, 164-59C, and positive 164-59D-2 migrated to R2fuFacadeSmokeNamingPanelAndSessionHardeningStructuralContractTests.ValidationNamingGuardrailConstantsAndTestsContractsHold.
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"Validation naming guardrails: {_passed} checks passed.");
        }

        private static void VerifyRegistryRejectsNewPhaseOnlyNames()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("private static readonly Regex PhaseOnlyNamePattern", StringComparison.Ordinal)
                  && registry.Contains("@\"^Phase \\d+[A-Za-z]*(?:-\\d+)?$\"", StringComparison.Ordinal),
                "164-59A-1: registry defines phase-only validation name pattern");
            Check(registry.Contains("private static readonly HashSet<string> LegacyPhaseOnlyNames", StringComparison.Ordinal)
                  && registry.Contains("\"Phase 164-54\"", StringComparison.Ordinal)
                  && !registry.Contains("\"Phase 164-59\"", StringComparison.Ordinal),
                "164-59A-2: registry allowlists only known legacy phase-only names");
            Check(registry.Contains("Validation name must be descriptive, not just a phase number", StringComparison.Ordinal)
                  && registry.Contains("&& !LegacyPhaseOnlyNames.Contains(item.Name)", StringComparison.Ordinal),
                "164-59A-3: registry static constructor rejects new phase-only names");
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registered = PhaseValidationRegistry.Find(new[] { "--phase164-59" });

            Check(registered != null
                  && registered.Name == "Validation naming guardrails"
                  && registered.Evidence == ValidationEvidence.Structural,
                "164-59D-1: validation registry exposes descriptive Phase164-59 guard");
            Check(!project.Contains("Phase164_59Validation.cs", StringComparison.Ordinal),
                "164-59D-2: runtime validation project compiles descriptive validation guard file");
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
