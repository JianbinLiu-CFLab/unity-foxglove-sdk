// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-25 regression coverage for experimental OpenH264 probe hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_25Validation.
    /// </summary>
    public static class Phase134_25Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-25: Unity Demo Experimental Editor Scripts ===");
            _passed = 0;

            VerifyProbePublisher();
            VerifyProbeSidecarOptions();

            Console.WriteLine($"Phase 134-25: {_passed} checks passed.");
        }

        private static void VerifyProbePublisher()
        {
            // 134-25A-1, A-3, A-5, A-6, and A-7 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static void VerifyProbeSidecarOptions()
        {
            // 134-25B-4 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return File.ReadAllText(fullPath);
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
