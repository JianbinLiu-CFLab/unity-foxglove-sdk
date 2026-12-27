// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 156 validation for the optional FoxRun R2FU Provider boundary.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase156Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 156 Tests ---");
            _passCount = 0;

            VerifyOptionalPackagePresent();
            VerifyPackageDependencyDirection();
            VerifyProviderRequiresRealManagerAttachment();
            VerifyProviderUsesTypedBindingsAndFailsClosed();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 156: " + _passCount + " checks passed.\n");
        }

        private static void VerifyOptionalPackagePresent()
        {
            Check(Directory.Exists(RepoPath("Packages/dev.unity2foxglove.ros2forunity")),
                "156-0: optional R2FU adapter package is present for Phase156 validation");
        }

        private static void VerifyPackageDependencyDirection()
        {
            // 156-1..156-6 migrated to FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyProviderRequiresRealManagerAttachment()
        {
            // 156-3 migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyProviderUsesTypedBindingsAndFailsClosed()
        {
            // 156-5 migrated to ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase156"),
                "156-7: validation registry exposes the R2FU Provider boundary flag");
        }

        private static string ReadRepoText(string relativePath)
        {
            return File.ReadAllText(RepoPath(relativePath));
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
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
