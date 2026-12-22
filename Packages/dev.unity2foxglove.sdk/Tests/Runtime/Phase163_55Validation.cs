// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-55 review follow-up guard for Phase 139 remote timeline validations.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Source-shape validation for Phase 163-55 review fixes.
    /// </summary>
    public static class Phase163_55Validation
    {
        private static int _passed;

        /// <summary>
        /// Validates that Phase 139 remote timeline validation hardening remains in place.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-55: Phase 139 Remote Timeline Validation Robustness ===");
            _passed = 0;

            VerifyCursorEndpointPreflightBeforeAuth();
            VerifyPhase139PythonOutputDrain();
            VerifyTempMcapScopedCleanup();
            VerifyPhase139DLivePreflightCoverage();
            VerifyMethodExtractorsIgnoreLiteralBraces();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"Phase 163-55: {_passed} checks passed.");
        }

        private static void VerifyCursorEndpointPreflightBeforeAuth()
        {
            // 163-55A-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RemoteTimelinePreflightCleanupAndExtractorContractsHold.
        }

        private static void VerifyPhase139PythonOutputDrain()
        {
            // 163-55B-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RemoteTimelinePreflightCleanupAndExtractorContractsHold.
        }

        private static void VerifyTempMcapScopedCleanup()
        {
            var phase139b = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase139BValidation.cs");

            // Positive 163-55C-1 operands migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RemoteTimelinePreflightCleanupAndExtractorContractsHold.
            Check(!phase139b.Contains("Content.Headers.ContentLength > 0", StringComparison.Ordinal),
                "163-55C-1: Phase139B cleanup is scoped and HEAD validation does not depend on Content-Length");
        }

        private static void VerifyPhase139DLivePreflightCoverage()
        {
            // 163-55D-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RemoteTimelinePreflightCleanupAndExtractorContractsHold.
        }

        private static void VerifyMethodExtractorsIgnoreLiteralBraces()
        {
            // 163-55E-1..2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.RemoteTimelinePreflightCleanupAndExtractorContractsHold.
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(project.Contains("Phase163_55Validation.cs", StringComparison.Ordinal)
                  && registry.Contains("Ci(\"--phase163-55\",", StringComparison.Ordinal)
                  && registry.Contains("Phase163_55Validation.Validate, includeInDefault: false", StringComparison.Ordinal),
                "163-55F-1: Phase163-55 validation is compiled and registered");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot()
                ?? throw new InvalidOperationException("Could not find repository root.");
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
