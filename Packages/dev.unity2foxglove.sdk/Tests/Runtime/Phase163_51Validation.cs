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

            // 163-51A-1, 163-51B-1, and positive 163-51B-2..3 operands migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.DataLoaderDecodeRegistryAndPhaseClosureContractsHold.
            var phase116 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase116Validation.cs");
            Check(!phase116.Contains("Type.GetType(name + \", FoxgloveSdk.Tests\")", StringComparison.Ordinal),
                "163-51B-2: Phase116 resolves DataLoader types from loaded assemblies");
            Check(!phase116.Contains("dto.Assembly.GetReferencedAssemblies()", StringComparison.Ordinal),
                "163-51B-3: Phase116 checks DTO member types instead of assembly-wide UnityEngine references");

            // 163-51C-1, 163-51D-1, 163-51F-1..2, and 163-51G-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.DataLoaderDecodeRegistryAndPhaseClosureContractsHold.

            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(project.Contains("Phase163_51Validation.cs", StringComparison.Ordinal)
                  && registry.Contains("--phase163-51", StringComparison.Ordinal)
                  && registry.Contains("Phase163_51Validation.Validate", StringComparison.Ordinal),
                "163-51H-1: validation registry exposes --phase163-51");

            Console.WriteLine($"Phase 163-51: {_passed} DataLoader/R2FU validation checks passed.");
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
