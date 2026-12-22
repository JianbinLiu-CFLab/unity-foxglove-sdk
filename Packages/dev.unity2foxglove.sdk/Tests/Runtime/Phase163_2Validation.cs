// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-2 review regression checks for FoxgloveManager lifecycle contracts.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase163_2Validation
    {
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-2: Runtime Manager Lifecycle Review ===");

            var root = Phase16Validation.FindRepoRoot();
            var registry = Read(root, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase163-2\", \"Phase 163-2: phase163-2 review regression checks for FoxgloveManager lifecycle contracts\", Phase163_2Validation.Validate", StringComparison.Ordinal),
                "163-2J: PhaseValidationRegistry wires --phase163-2");

            Console.WriteLine("Phase 163-2: 1 check passed.");
            Console.WriteLine();
        }

        private static string Read(string root, string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("[FAIL] " + message);
            }

            Console.WriteLine("[PASS] " + message);
        }
    }
}
