// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-24 validation for schema evidence and build tooling guards.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_24Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-24: Schema Evidence and Build Tooling ===");
            _passed = 0;

            SchemaGeneratedOutputFreshnessIsGated();
            SourceGeneratorDllFreshnessIsGated();
            BuildPreprocessRefreshesGeneratedAssets();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-24: {_passed} checks passed.");
        }

        private static void SchemaGeneratedOutputFreshnessIsGated()
        {
            // 163-24A-2 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void SourceGeneratorDllFreshnessIsGated()
        {
            // 163-24B-1 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void BuildPreprocessRefreshesGeneratedAssets()
        {
            // 163-24E-2 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 163-24F-2 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var root = AppContext.BaseDirectory;
            for (var i = 0; i < 8; i++)
            {
                var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
                if (File.Exists(candidate))
                    return candidate;
                var parent = Directory.GetParent(root);
                if (parent == null)
                    break;
                root = parent.FullName;
            }

            throw new FileNotFoundException("Could not locate repository file: " + relativePath);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException(label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
