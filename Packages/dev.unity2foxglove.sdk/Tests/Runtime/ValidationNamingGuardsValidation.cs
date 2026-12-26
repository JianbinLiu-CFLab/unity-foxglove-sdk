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
            // 164-59A-1..3 migrated to RuntimePhase93To97AndJazzySystemInfoNamingContractsTests.
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            // 164-59D-2 migrated to RuntimePhase93To97AndJazzySystemInfoNamingContractsTests.
            var registered = PhaseValidationRegistry.Find(new[] { "--phase164-59" });

            Check(registered != null
                  && registered.Name == "Validation naming guardrails"
                  && registered.Evidence == ValidationEvidence.Structural,
                "164-59D-1: validation registry exposes descriptive Phase164-59 guard");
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
