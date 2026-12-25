// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Repository boundary checks for FoxRun inbound and local services.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase157Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 157 Tests ---");
            _passCount = 0;

            VerifyOptionalPackagePresent();
            VerifyGeneratedInputSurface();
            VerifyMainThreadAndSecurityBoundary();
            VerifyExistingServiceHubExtension();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 157: " + _passCount + " checks passed.\n");
        }

        private static void VerifyOptionalPackagePresent()
        {
            Check(Directory.Exists(RepoPath("Packages/dev.unity2foxglove.ros2forunity")),
                "157-0: optional R2FU adapter package is present for Phase157 validation");
        }

        private static void VerifyGeneratedInputSurface()
        {
            var decoder = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunInboundJson.cs");
            // IFoxgloveInputSource and positive ContainsForbiddenTypeHint checks migrated to FoxRunInboundHubAndPublishingContractsTests.
            Check(!decoder.Contains("TypeNameHandling.Auto", StringComparison.Ordinal),
                "inbound JSON never enables runtime-selected types");
        }

        private static void VerifyMainThreadAndSecurityBoundary()
        {
            // Queue/dispatcher and rate/payload limit checks migrated to FoxRunInboundHubAndPublishingContractsTests.
        }

        private static void VerifyExistingServiceHubExtension()
        {
            // Local service TimedOut enum check migrated to FoxRunInboundHubAndPublishingContractsTests.
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase157"),
                "validation registry exposes the FoxRun inbound and service flag");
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
