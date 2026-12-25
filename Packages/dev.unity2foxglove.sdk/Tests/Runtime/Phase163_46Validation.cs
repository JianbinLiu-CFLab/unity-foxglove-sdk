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
            VerifyOriginDocumentation();
            VerifyWiring();

            Console.WriteLine("Phase 163-46: mid protocol/session validation checks passed.");
        }

        private static void VerifySourceInspectionHardFails()
        {
            // Positive checks in 163-46A-1..3 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            var phase32 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase32Validation.cs");
            Check(!phase32.Contains("skipping source inspection", StringComparison.Ordinal),
                "163-46A-1: Phase32 source inspection avoids warning skip");

            var phase40 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase40Validation.cs");
            Check(!phase40.Contains("skipping source inspection", StringComparison.Ordinal),
                "163-46A-2: Phase40 source inspection avoids warning skip");
        }

        private static void VerifyProtocolEdgeHarness()
        {
            var protocol = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/ProtocolEdgeHardeningValidation.cs");
            // 163-46B-1 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(!protocol.Contains("public void Log(string message)", StringComparison.Ordinal),
                "163-46B-2: protocol edge capture logger matches IFoxgloveLogger surface");
        }

        private static void VerifyOriginDocumentation()
        {
            // 163-46D-1 migrated to RuntimeHarnessAndValidationCacheContractsTests.
        }

        private static void VerifyWiring()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            // 163-46E-1 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(registry.Contains("--phase163-46", StringComparison.Ordinal)
                  && registry.Contains("Phase163_46Validation.Validate", StringComparison.Ordinal),
                "163-46E-2: validation registry exposes --phase163-46");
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
