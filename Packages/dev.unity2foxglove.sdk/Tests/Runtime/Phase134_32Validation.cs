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
            var phase108 = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs");
            var phase13421 = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_21Validation.cs");

            Check(!phase108.Contains("using Unity2Foxglove.Ros2ForUnity;", StringComparison.Ordinal)
                  && !phase13421.Contains("using Unity2Foxglove.Ros2ForUnity;", StringComparison.Ordinal),
                "134-32B-1: facade behavior validations do not directly import optional R2FU namespace");
            // 134-32B-2 and 134-32B-4 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
            Check(!phase108.Contains("Unity2FoxgloveRos2ContextFactory.Create()", StringComparison.Ordinal)
                  && !phase13421.Contains("Unity2FoxgloveRos2ContextFactory.Create()", StringComparison.Ordinal),
                "134-32B-3: facade behavior validations avoid compile-time factory calls");
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            // 134-32C-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
            Check(registry.Contains("Ci(\"--phase134-32\", \"Phase 134-32: regression coverage for optional R2FU adapter test harness isolation\", Phase134_32Validation.Validate", StringComparison.Ordinal),
                "134-32C-2: Phase134_32Validation is wired into the validation registry");
        }

        private static void VerifyProgramRegistryDispatchIsAuthoritative()
        {
            var program = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");

            Check(!program.Contains("RunPhase50Only", StringComparison.Ordinal)
                  && !program.Contains("RunPhase136Only", StringComparison.Ordinal)
                  && !program.Contains("RunPhase82NativeSmoke", StringComparison.Ordinal),
                "134-32D-1: legacy registered-validation wrapper methods are removed from Program");
            Check(!program.Contains("argList.Contains(\"--phase50\")", StringComparison.Ordinal)
                  && !program.Contains("argList.Contains(\"--phase136\")", StringComparison.Ordinal)
                  && !program.Contains("argList.Contains(\"--phase13\")", StringComparison.Ordinal),
                "134-32D-2: Program no longer has duplicate registered flag branches");
            // 134-32D-3, 134-32D-4, and 134-32E-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
        }

        private static void VerifyRuntimeTestHarnessCleanup()
        {
            // Migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
        }

        private static void VerifyDescriptorReaderParity()
        {
            var reader = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunGenerationDescriptorJsonReader.cs");

            // 134-32F-1 and positive 134-32F-2 operand migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
            Check(!reader.Contains("case \"Change\": return 1;", StringComparison.Ordinal),
                "134-32F-2: descriptor JSON reader maps publish modes through the runtime enum");
        }

        private static void VerifyRegistryAndValidationStateBounds()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var category = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationCategory.cs");
            var skeleton = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/SkeletonValidation.cs");

            Check(registry.Contains("Duplicate validation flag registered", StringComparison.Ordinal)
                  && registry.Contains("StringComparer.Ordinal", StringComparison.Ordinal),
                "134-32G-1: validation registry rejects duplicate flags deterministically");
            Check(!category.Contains("OptionalTooling", StringComparison.Ordinal),
                "134-32G-2: unused OptionalTooling validation category is removed");
            // Positive 134-32G-3 operands migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RuntimeHarnessIsolationAndOwnershipContractsHold.
            Check(!skeleton.Contains("static int _passCount", StringComparison.Ordinal),
                "134-32G-3: skeleton validation is internal and keeps pass state local per run");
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
