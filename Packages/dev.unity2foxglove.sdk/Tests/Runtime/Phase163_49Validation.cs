// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-49 review closure for FoxRun/schema validation hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_49Validation
    {
        private static int _passed;

        public static void Validate()
        {
            _passed = 0;

            // 163-49B-1 and 163-49F-1 migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests and RuntimeValidationSurfaceAndRegistryWiringContractsTests.

            Console.WriteLine("[MIGRATED] Phase 163-49: all checks migrated to xUnit (ProfilerFoxRunEmitterAndHarnessHygieneContractsTests, RuntimeValidationSurfaceAndRegistryWiringContractsTests).");
        }

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidDataException("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
