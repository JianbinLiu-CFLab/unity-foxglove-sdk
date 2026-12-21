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
            var runCi = ReadRepoText("Scripts/release/run_ci.py");

            Check(runCi.Contains("Scripts/schema/validate_schema_generated_outputs.py", StringComparison.Ordinal)
                  && runCi.Contains("validate-schema-generated", StringComparison.Ordinal),
                "163-24A-2: run_ci packages suite includes schema generated-output freshness");
        }

        private static void SourceGeneratorDllFreshnessIsGated()
        {
            var validator = ReadRepoText("Scripts/package/validate_source_generator_dll.py");

            Check(!validator.Contains("BUILT_DLL.read_bytes() != CHECKED_IN_DLL.read_bytes()", StringComparison.Ordinal),
                "163-24B-1: source generator validator rebuilds and hash-compares every checked-in analyzer artifact");
        }

        private static void BuildPreprocessRefreshesGeneratedAssets()
        {
            var playMode = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs");

            var playModeCallback = PhaseValidationSourceHelpers.SourceMethod(
                playMode,
                "private static void OnPlayModeStateChanged");
            Check(!playModeCallback.Contains("AssetDatabase.Refresh", StringComparison.Ordinal),
                "163-24E-2: play-mode manifest refresh defers synchronous import until after Play cancellation");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-24", StringComparison.Ordinal)
                  && registry.Contains("Phase163_24Validation.Validate", StringComparison.Ordinal),
                "163-24F-2: validation registry exposes --phase163-24");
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
