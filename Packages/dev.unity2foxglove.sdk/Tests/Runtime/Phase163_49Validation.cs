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

            var phase83 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase83Validation.cs");
            var phase84 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase84Validation.cs");
            Check(!phase83.Contains("return string.Empty;", StringComparison.Ordinal)
                  && !phase84.Contains("return string.Empty;", StringComparison.Ordinal),
                "163-49B-1: Phase83 and Phase84 do not silently return empty strings on missing markers");

            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(project.Contains("Phase163_49Validation.cs", StringComparison.Ordinal)
                  && registry.Contains("--phase163-49", StringComparison.Ordinal)
                  && registry.Contains("Phase163_49Validation.Validate", StringComparison.Ordinal),
                "163-49F-1: validation registry exposes --phase163-49");

            Console.WriteLine($"Phase 163-49: {_passed} FoxRun/schema validation checks passed.");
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
