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
            // 134-33A-2 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13432And33HarnessIsolationContractsHold.
        }

        private static void VerifyProtocolAssertions()
        {
            // 134-33E-3 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13432And33HarnessIsolationContractsHold.
        }

        private static void VerifySourceInspectionAnchoring()
        {
            // 134-33F-1 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13432And33HarnessIsolationContractsHold.
        }

        private static void VerifyPhase16Robustness()
        {
            // 134-33G-1 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13432And33HarnessIsolationContractsHold.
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
