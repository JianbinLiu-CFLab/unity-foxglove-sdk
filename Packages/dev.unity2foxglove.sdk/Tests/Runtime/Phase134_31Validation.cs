// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-31 regression coverage for generator/build architecture scripts.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_31Validation.
    /// </summary>
    public static class Phase134_31Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-31: Generator Build Architecture Scripts ===");
            _passed = 0;

            VerifyConformanceWrapper();
            VerifyArchitectureAnalyzer();
            VerifyFullDemoSync();
            VerifyNativeHelpers();
            VerifyValidationWiring();

            Console.WriteLine($"Phase 134-31: {_passed} checks passed.");
        }

        private static void VerifyConformanceWrapper()
        {
            // 134-31B-2 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13428And31ReleaseToolingContractsHold.
        }

        private static void VerifyArchitectureAnalyzer()
        {
            // 134-31D-2 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13428And31ReleaseToolingContractsHold.
        }

        private static void VerifyFullDemoSync()
        {
            // 134-31E-1 and 134-31E-3 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13428And31ReleaseToolingContractsHold.
        }

        private static void VerifyNativeHelpers()
        {
            // 134-31F-2 and 134-31F-3 migrated to RuntimeValidationToolingAndHarnessContractsTests.Phase13428And31ReleaseToolingContractsHold.
        }

        private static void VerifyValidationWiring()
        {
            var entry = PhaseValidationRegistry.Find(new[] { "--phase134-31" });

            Check(entry != null
                  && entry.Name == "Phase 134-31: regression coverage for generator/build architecture scripts"
                  && entry.Category == ValidationCategory.CiSafe
                  && entry.Evidence == ValidationEvidence.Structural
                  && entry.Run == (Action)Validate,
                "134-31H-2: Phase134_31Validation is wired into the validation registry");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                        return dir;
                    dir = Directory.GetParent(dir)?.FullName;
                }

                throw new InvalidOperationException("Could not locate repository root.");
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[OK] " + message);
        }
    }
}
