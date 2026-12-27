// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 151 validation for profiler infrastructure boundaries.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase151Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 151 Tests ---");
            _passCount = 0;

            VerifyUnityNeutralProfilerCore();
            VerifyPhase151BMarkerInstrumentation();
            VerifyPhase151CManualAcceptanceShape();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 151: " + _passCount + " checks passed.\n");
        }

        private static void VerifyUnityNeutralProfilerCore()
        {
            // Migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase151"),
                "Validation registry exposes the profiler infrastructure flag");
        }

        private static void VerifyPhase151BMarkerInstrumentation()
        {
            // Migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyPhase151CManualAcceptanceShape()
        {
            // Migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }
    }
}
