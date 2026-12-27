// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-32 regression coverage for optional R2FU adapter test harness isolation.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_32Validation.
    /// </summary>
    public static class Phase134_32Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-32: Runtime Test Harness ===");
            _passed = 0;

            VerifyAdapterFacadeValidationsUseReflection();
            VerifyValidationWiring();
            VerifyProgramRegistryDispatchIsAuthoritative();
            VerifyRuntimeTestHarnessCleanup();
            VerifyDescriptorReaderParity();
            VerifyRegistryAndValidationStateBounds();
            VerifyProtoSampleFactoryContracts();
            VerifyStandaloneMcapInspectorOwnership();

            Console.WriteLine($"Phase 134-32: {_passed} checks passed.");
        }

        private static void VerifyAdapterFacadeValidationsUseReflection()
        {
            // 134-32B-1..4 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and RuntimeValidationToolingAndHarnessContractsTests.
        }

        private static void VerifyValidationWiring()
        {
            // 134-32C-1..2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and RuntimeValidationToolingAndHarnessContractsTests.
        }

        private static void VerifyProgramRegistryDispatchIsAuthoritative()
        {
            // 134-32D-1..4 and 134-32E-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and RuntimeValidationToolingAndHarnessContractsTests.
        }

        private static void VerifyRuntimeTestHarnessCleanup()
        {
            // Migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
        }

        private static void VerifyDescriptorReaderParity()
        {
            // 134-32F-1..2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and RuntimeValidationToolingAndHarnessContractsTests.
        }

        private static void VerifyRegistryAndValidationStateBounds()
        {
            // 134-32G-1..3 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and RuntimeValidationToolingAndHarnessContractsTests.
        }

        private static void VerifyProtoSampleFactoryContracts()
        {
            // 134-32H-1 and 134-32H-2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
        }

        private static void VerifyStandaloneMcapInspectorOwnership()
        {
            var oldPath = Path.Combine(RepoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/McapInspector.cs".Replace('/', Path.DirectorySeparatorChar));

            Check(!File.Exists(oldPath),
                "134-32I-1: standalone McapInspector no longer lives in runtime test source folder");
            // 134-32I-2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
