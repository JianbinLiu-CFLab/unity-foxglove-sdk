// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-58 regression coverage for isolated local CI dotnet build roots.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_58Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 163-58 Tests ---");
            _passed = 0;

            VerifyRunCiUsesUniqueDotnetRunRoot();
            VerifyRestoreAndNoRestoreCommandsShareMsbuildPaths();
            VerifyAnalyzerFreshnessUsesIsolatedOutput();
            VerifyXunitResultsAreRunScoped();
            VerifyRegistryAndCompileEntry();

            Console.WriteLine("Phase 163-58: " + _passed + " checks passed.\n");
        }

        private static void VerifyRunCiUsesUniqueDotnetRunRoot()
        {
            // 163-58A-1..2 migrated to RuntimePhase1633To1638SessionCiAndReplayContractsTests.
        }

        private static void VerifyRestoreAndNoRestoreCommandsShareMsbuildPaths()
        {
            // 163-58B-1..3 migrated to RuntimePhase1633To1638SessionCiAndReplayContractsTests.
        }

        private static void VerifyAnalyzerFreshnessUsesIsolatedOutput()
        {
            // 163-58C-1..2 migrated to RuntimePhase1633To1638SessionCiAndReplayContractsTests and SchemaGeneratorMcapConformanceAndRos2ValidatorContractsTests.
        }

        private static void VerifyXunitResultsAreRunScoped()
        {
            // 163-58D-1 migrated to RuntimePhase1633To1638SessionCiAndReplayContractsTests.
        }

        private static void VerifyRegistryAndCompileEntry()
        {
            // 163-58E-1..2 migrated to RuntimePhase1633To1638SessionCiAndReplayContractsTests and SchemaGeneratorMcapConformanceAndRos2ValidatorContractsTests.
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not locate repository root.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
