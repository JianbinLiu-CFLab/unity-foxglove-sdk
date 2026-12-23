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
            var coreAsmdef = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Unity.FoxgloveSDK.asmdef");

            // Positive 156-2..156-6 checks migrated to FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests.R2fuTransportProviderBoundaryAndTypedBindingContractsHold.
            Check(!coreAsmdef.Contains("Unity2Foxglove.Ros2ForUnity", StringComparison.Ordinal),
                "156-1: core SDK asmdef remains free of optional R2FU package references");
        }

        private static void VerifyProviderRequiresRealManagerAttachment()
        {
            var provider = ReadRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs");

            Check(!provider.Contains("Unity2FoxgloveRos2ContextFactory.Create()", StringComparison.Ordinal),
                "156-3: the R2FU Provider requires a real same-GameObject Manager instead of the unavailable facade factory");
        }

        private static void VerifyProviderUsesTypedBindingsAndFailsClosed()
        {
            var binding = ReadRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs");

            Check(!binding.Contains("byte[] payload", StringComparison.Ordinal),
                "156-5: the R2FU Provider publishes through generated typed bindings instead of serialized core-SDK bytes");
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
