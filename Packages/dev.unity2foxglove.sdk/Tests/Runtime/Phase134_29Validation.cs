// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-29 regression coverage for core smoke script hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_29Validation.
    /// </summary>
    public static class Phase134_29Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-29: Core Smoke Scripts ===");
            _passed = 0;

            VerifyTfWebSocketSmokeDiscoversChannels();
            VerifyAttachmentMcapFixtureConstants();

            Console.WriteLine($"Phase 134-29: {_passed} checks passed.");
        }

        private static void VerifyTfWebSocketSmokeDiscoversChannels()
        {
            // 134-29A-2 and 134-29A-3 migrated to SmokeScriptsRuntimeCoreAndSensorBoundaryContractsTests.
        }

        private static void VerifyAttachmentMcapFixtureConstants()
        {
            // 134-29D-1 migrated to SmokeScriptsRuntimeCoreAndSensorBoundaryContractsTests.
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
