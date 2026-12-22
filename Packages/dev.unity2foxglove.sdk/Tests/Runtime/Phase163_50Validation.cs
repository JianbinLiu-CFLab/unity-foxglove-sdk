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

            var phase111f = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase111FValidation.cs");
            Check(!phase111f.Contains("oldLifecycle", StringComparison.Ordinal),
                "163-50A-1: Phase111F requires the current R2FU lifecycle pattern");

            var phase100 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase100Validation.cs");
            Check(!phase100.Contains("FindMethodSignature", StringComparison.Ordinal)
                  && !phase100.Contains("MethodSignatureRegexes", StringComparison.Ordinal)
                  && !phase100.Contains("if (source[i] == '{') depth++", StringComparison.Ordinal),
                "163-50B-1: Phase100 method extraction delegates to the shared Roslyn source scanner");

            var phase141f = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxServiceDtoGraphWalkerConvergenceValidation.cs");
            Check(!phase141f.Contains("AppContext.BaseDirectory, \"..\", \"..\", \"..\", \"..\"", StringComparison.Ordinal),
                "163-50C-1: Phase141F reads repository files from the discovered repo root");

            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(project.Contains("Phase163_50Validation.cs", StringComparison.Ordinal)
                  && registry.Contains("--phase163-50", StringComparison.Ordinal)
                  && registry.Contains("Phase163_50Validation.Validate", StringComparison.Ordinal),
                "163-50G-1: validation registry exposes --phase163-50");

            Console.WriteLine($"Phase 163-50: {_passed} generator/service validation checks passed.");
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
