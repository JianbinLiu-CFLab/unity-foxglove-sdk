// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-14 validation for publisher base, cadence, and output policy review fixes.

using System;
using System.IO;
using System.Text;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_14Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-14: Publisher Base, Cadence, and Output Policy ===");
            _passed = 0;

            PublisherBaseDefaultsAndWarningsAreStable();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-14: {_passed} checks passed.");
        }

        private static void PublisherBaseDefaultsAndWarningsAreStable()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");

            Check(!source.Contains("manager = FindFirstObjectByType<FoxgloveManager>();", StringComparison.Ordinal),
                "163-14A-4: Edit Mode effective-rate lookup avoids FindFirstObjectByType");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-14", StringComparison.Ordinal)
                  && registry.Contains("Phase163_14Validation.Validate", StringComparison.Ordinal),
                "163-14E-2: validation registry exposes --phase163-14");
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
    }
}
