// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-57 review regression coverage for unit, conformance, and performance test hygiene.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_57Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 163-57 Tests ---");
            _passed = 0;

            VerifyServeModeIsCiGuarded();
            VerifyMcapConformanceIsVisibleInCi();
            VerifyPerformanceThresholdsDeclareScope();
            VerifyDualTrackValidationRemainsInCi();
            VerifyRegistryAndCompileEntry();

            Console.WriteLine("Phase 163-57: " + _passed + " checks passed.\n");
        }

        private static void VerifyServeModeIsCiGuarded()
        {
            // 163-57A-1 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.ServeCiGuardAndPerformanceScopeMetadataContractsHold.
        }

        private static void VerifyMcapConformanceIsVisibleInCi()
        {
            var workflow = ReadRepoText(".github/workflows/dotnet-tests.yml");
            var runCi = ReadRepoText("Scripts/release/run_ci.py");

            Check(workflow.Contains("run_phase121_conformance.py", StringComparison.Ordinal)
                  && workflow.Contains("--release-blocking", StringComparison.Ordinal)
                  && workflow.Contains("Run official MCAP differential conformance", StringComparison.Ordinal),
                "163-57B-1: GitHub dotnet workflow runs release-blocking official MCAP differential conformance");
            Check(runCi.Contains("run_phase121_conformance.py", StringComparison.Ordinal)
                  && runCi.Contains("--release-blocking", StringComparison.Ordinal)
                  && runCi.Contains("mcap-conformance-differential", StringComparison.Ordinal),
                "163-57B-2: local run_ci.py runs release-blocking official MCAP differential conformance");
        }

        private static void VerifyPerformanceThresholdsDeclareScope()
        {
            // 163-57C-1..5 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.ServeCiGuardAndPerformanceScopeMetadataContractsHold.
        }

        private static void VerifyDualTrackValidationRemainsInCi()
        {
            var workflow = ReadRepoText(".github/workflows/dotnet-tests.yml");
            var runCi = ReadRepoText("Scripts/release/run_ci.py");

            Check(workflow.Contains("Run default runtime validation suite", StringComparison.Ordinal)
                  && workflow.Contains("Run xUnit unit tests", StringComparison.Ordinal),
                "163-57D-1: GitHub workflow keeps both runtime validation and xUnit tracks");
            Check(runCi.Contains("\"dotnet\"", StringComparison.Ordinal)
                  && runCi.Contains("\"xunit\"", StringComparison.Ordinal)
                  && runCi.Contains("Dotnet validation suite (default CI)", StringComparison.Ordinal)
                  && runCi.Contains("xUnit unit tests", StringComparison.Ordinal),
                "163-57D-2: local CI keeps both runtime validation and xUnit tracks");
        }

        private static void VerifyRegistryAndCompileEntry()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase163-57\"", StringComparison.Ordinal)
                  && registry.Contains("Phase163_57Validation.Validate", StringComparison.Ordinal),
                "163-57E-1: validation registry exposes Phase163-57");
            // 163-57E-2 covered by the runtime csproj itself.
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not locate repository root.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
