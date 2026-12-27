// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-28 regression coverage for runtime package builder extraction safety.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_28Validation.
    /// </summary>
    public static class Phase134_28Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-28: Release Validators and Package Builders ===");
            _passed = 0;

            VerifyReleaseValidatorRobustness();
            VerifyReleaseBuilderCompatibility();
            VerifyCiCoversR2fuValidators();

            Console.WriteLine($"Phase 134-28: {_passed} checks passed.");
        }

        private static void VerifyReleaseValidatorRobustness()
        {
            // 134-28C-3 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13428And31ReleaseToolingContractsHold.
        }

        private static void VerifyReleaseBuilderCompatibility()
        {
            // 134-28D-3 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13428And31ReleaseToolingContractsHold.
        }

        private static void VerifyCiCoversR2fuValidators()
        {
            // 134-28E-1 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13428And31ReleaseToolingContractsHold.
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return File.ReadAllText(fullPath);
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
