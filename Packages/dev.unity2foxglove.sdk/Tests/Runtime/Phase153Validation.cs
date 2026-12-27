// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 153 validation for FoxRun topic contracts and local bus boundaries.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase153Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 153 Tests ---");
            _passCount = 0;

            VerifyTypedBusBehaviorShape();
            VerifyGeneratedSourceSurface();
            VerifyValidationCoverage();

            Console.WriteLine("Phase 153: " + _passCount + " checks passed.\n");
        }

        private static void VerifyTypedBusBehaviorShape()
        {
            // Migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyGeneratedSourceSurface()
        {
            // Migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyValidationCoverage()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase153"),
                "Validation registry exposes the Phase153 flag");
        }

        private static string ReadRepoText(string relativePath)
        {
            if (Phase16Validation.FindRepoRoot() == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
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
