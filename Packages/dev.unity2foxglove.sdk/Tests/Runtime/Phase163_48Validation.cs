// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-48 review closure for transport/runtime-control validation hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_48Validation
    {
        private static int _passed;

        public static void Validate()
        {
            _passed = 0;

            // 163-48B-2..163-48E-1 migrated to RuntimeHarnessAndValidationCacheContractsTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.

            Console.WriteLine("[MIGRATED] Phase 163-48: all checks migrated to xUnit (RuntimeHarnessAndValidationCacheContractsTests, ProfilerFoxRunEmitterAndHarnessHygieneContractsTests).");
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
