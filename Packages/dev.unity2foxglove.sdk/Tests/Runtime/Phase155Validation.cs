// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 155 validation for additive FoxRun multi-sink fanout.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase155Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 155 Tests ---");
            _passCount = 0;

            VerifyGeneratedSinkSideChannel();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 155: " + _passCount + " checks passed.\n");
        }

        private static void VerifyGeneratedSinkSideChannel()
        {
            // 155-8 and 155-9 migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase155"),
                "155-10: validation registry exposes the multi-sink fanout flag");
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
