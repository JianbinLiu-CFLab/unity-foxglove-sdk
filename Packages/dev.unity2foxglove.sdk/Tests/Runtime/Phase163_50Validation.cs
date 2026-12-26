// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-50 review closure for generator/service validation hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_50Validation
    {
        private static int _passed;

        public static void Validate()
        {
            _passed = 0;

            // 163-50A-1..G-1 migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests and RuntimeValidationSurfaceAndRegistryWiringContractsTests.

            Console.WriteLine("[MIGRATED] Phase 163-50: all checks migrated to xUnit (ProfilerFoxRunEmitterAndHarnessHygieneContractsTests, RuntimeValidationSurfaceAndRegistryWiringContractsTests).");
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
