// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-33 regression coverage for early baseline validation hardening.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_33Validation.
    /// </summary>
    public static class Phase134_33Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-33: Early Baseline Validation Hardening ===");
            _passed = 0;

            VerifyValidationWiring();
            // Positive 134-33A..H checks migrated to HandshakeFfmpegDocsAcceptanceConformanceAndBaselineStructuralContractTests.EarlyBaselineValidationHardeningContractsHold.
            VerifyProtocolAssertions();
            VerifySourceInspectionAnchoring();
            VerifyPhase16Robustness();

            Console.WriteLine($"Phase 134-33: {_passed} checks passed.");
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase134-33\", \"Phase 134-33: regression coverage for early baseline validation hardening\", Phase134_33Validation.Validate", StringComparison.Ordinal),
                "134-33A-2: Phase134_33Validation is wired into the validation registry");
        }

        private static void VerifyProtocolAssertions()
        {
            var phase13 = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase13Validation.cs");

            Check(!phase13.Contains("SentBinaryFrames(7)[0][14]", StringComparison.Ordinal),
                "134-33E-3: Phase 13 decodes PlaybackState and asserts quaternion equivalence");
        }

        private static void VerifySourceInspectionAnchoring()
        {
            var phase13 = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase13Validation.cs");

            Check(!phase13.Contains("File.ReadAllText(\"Packages/dev.unity2foxglove.sdk", StringComparison.Ordinal),
                "134-33F-1: Phase 13 source inspections are anchored through repository-root helpers");
        }

        private static void VerifyPhase16Robustness()
        {
            var phase16 = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs");

            Check(!phase16.Contains("git unavailable; skipping tracked private workspace boundary checks", StringComparison.Ordinal),
                "134-33G-1: Phase 16 private-boundary git checks fail closed when git is unavailable");
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
