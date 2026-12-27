// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-51 review closure for DataLoader and R2FU setup validations.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_51Validation
    {
        private static int _passed;

        public static void Validate()
        {
            _passed = 0;

            // 163-51A-1..163-51H-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests, ProfilerFoxRunEmitterAndHarnessHygieneContractsTests, and RuntimeValidationSurfaceAndRegistryWiringContractsTests.

            Console.WriteLine("[MIGRATED] Phase 163-51: all checks migrated to xUnit (HarnessCdrTimelineAndDataLoaderStructuralContractTests, ProfilerFoxRunEmitterAndHarnessHygieneContractsTests, RuntimeValidationSurfaceAndRegistryWiringContractsTests).");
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
