// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-53 review follow-up guard for Phase 134/137 validation robustness.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Source-shape validation for Phase 163-53 review fixes.
    /// </summary>
    public static class Phase163_53Validation
    {
        private static int _passed;

        /// <summary>
        /// Validates that Phase 134/137 review fixes remain in place.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-53: Phase 134/137 Validation Robustness ===");
            _passed = 0;

            VerifyRepositoryRootAndFileGuards();
            VerifyRuntimeTypeResolution();
            VerifyPhase137GExplicitOptIn();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"Phase 163-53: {_passed} checks passed.");
        }

        private static void VerifyRepositoryRootAndFileGuards()
        {
            var phase13435 = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_35Validation.cs");
            Check(!phase13435.Contains("&& Directory.Exists(Path.Combine(dir.FullName, \"Scripts\"))", StringComparison.Ordinal),
                "163-53B-1: Phase134-35 uses the shared repository root helper");
        }

        private static void VerifyRuntimeTypeResolution()
        {
            var phase137 = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase137Validation.cs");
            Check(!phase137.Contains("Type.GetType(typeName)", StringComparison.Ordinal),
                "163-53C-1: Phase137 resolves DTO types from loaded assemblies instead of Type.GetType");
        }

        private static void VerifyPhase137GExplicitOptIn()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var entry = PhaseValidationRegistry.Find(new[] { "--phase137g" });

            Check(registry.Contains("Phase 137G is an explicit governance audit", StringComparison.Ordinal)
                  && entry != null
                  && entry.Category == ValidationCategory.CiSafe
                  && entry.Evidence == ValidationEvidence.Structural
                  && !entry.IncludeInDefault
                  && entry.Run == (Action)Phase137GValidation.Validate,
                "163-53E-1: Phase137G remains explicit opt-in with the baseline limitation documented");
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            var entry = PhaseValidationRegistry.Find(new[] { "--phase163-53" });

            Check(entry != null
                  && entry.Name == "Phase 163-53: review follow-up guard for Phase 134/137 validation robustness"
                  && entry.Category == ValidationCategory.CiSafe
                  && !entry.IncludeInDefault
                  && entry.Run == (Action)Validate,
                "163-53F-1: Phase163-53 validation is compiled and registered");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot()
                ?? throw new InvalidOperationException("Could not find repository root.");
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
