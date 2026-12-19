// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 153 validation for FoxRun topic contracts and local bus boundaries.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase153Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 153 Tests ---");
            _passCount = 0;

            VerifyTypedBusBehaviorShape();
            VerifyGeneratedSourceSurface();
            VerifyValidationCoverage();

            Console.WriteLine("Phase 153: " + _passCount + " checks passed.\n");
        }

        private static void VerifyTypedBusBehaviorShape()
        {
            var bus = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxTopicBus.cs");

            Check(!bus.Contains("(object)envelope.Payload", StringComparison.Ordinal),
                "FoxTopicBus contains no payload boxing cast");
        }

        private static void VerifyGeneratedSourceSurface()
        {
            var golden = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Fixtures/FoxRunGenerationModelFixture_FoxRun.golden.cs");

            Check(!golden.Contains("topic=/debug/value\\nencoding=json\\nschema=", StringComparison.Ordinal),
                "Roslyn golden baseline omits retired non-injective v1 identity");
        }

        private static void VerifyValidationCoverage()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase153"),
                "Validation registry exposes the Phase153 flag");
        }

        private static string ReadRepoText(string relativePath)
        {
            if (Phase16Validation.FindRepoRoot() == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }
    }
}
