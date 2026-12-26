// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-46 mid protocol and session validation review closure.

using System;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_46Validation
    {
        public static void Validate()
        {
            VerifySourceInspectionHardFails();
            VerifyProtocolEdgeHarness();
            VerifyWiring();

            Console.WriteLine("Phase 163-46: mid protocol/session validation checks passed.");
        }

        private static void VerifySourceInspectionHardFails()
        {
            // 163-46A-1..3 migrated to RuntimeHarnessAndValidationCacheContractsTests and RuntimePhase1633To1638SessionCiAndReplayContractsTests.
        }

        private static void VerifyProtocolEdgeHarness()
        {
            // 163-46B-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests and RuntimePhase1633To1638SessionCiAndReplayContractsTests.
        }

        private static void VerifyWiring()
        {
            // 163-46E-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests and RuntimePhase1633To1638SessionCiAndReplayContractsTests.
        }

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
        }
    }
}
