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

            // 163-48B-2, 163-48C-1, positive checks in 163-48D-1, and 163-48E-1 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            var phase75 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase75Validation.cs");
            var phase77 = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase77Validation.cs");
            Check(!phase75.Contains("Directory.GetFiles(dir, \"FoxgloveCameraPublisher*.cs\")", StringComparison.Ordinal)
                  && !phase77.Contains("Directory.Exists(Path.Combine(dir, \".git\"))", StringComparison.Ordinal),
                "163-48D-1: source-shape validations avoid wildcard camera scans and .git root checks");

            Console.WriteLine($"Phase 163-48: {_passed} transport/runtime-control review checks passed.");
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
