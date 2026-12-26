// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Guards Phase175A FoxRun contract metadata without changing live transport behavior.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase175AValidation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 175A Tests ---");
            _passCount = 0;

            VerifyContractModelAndDescriptorBuilder();
            VerifyLiveTransportRemainsJsonOnly();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 175A: " + _passCount + " checks passed.\n");
        }

        private static void VerifyContractModelAndDescriptorBuilder()
        {
            // 175A-1 migrated to FoxRunDescriptorManifestAndServiceEditorContractsTests.
        }

        private static void VerifyLiveTransportRemainsJsonOnly()
        {
            // 175A-4 migrated to FoxRunDescriptorManifestAndServiceEditorContractsTests.
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase175a"),
                "175A-5: validation registry exposes the typed Protobuf contract-model flag");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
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
