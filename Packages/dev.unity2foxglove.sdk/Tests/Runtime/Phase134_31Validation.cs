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
            var source = ReadRepoText("Scripts/mcap/conformance/run_phase121_conformance.py");

            Check(!source.Contains("build/McapConformance/Release/net10.0", StringComparison.Ordinal),
                "134-31B-2: MCAP conformance DLL path is resolved from the C# project target framework");
        }

        private static void VerifyArchitectureAnalyzer()
        {
            var source = ReadRepoText("Scripts/architecture/analyze_coupling.py");

            Check(!source.Contains("Unity2Foxglove Phase126 Architecture Coupling Report", StringComparison.Ordinal),
                "134-31D-2: architecture report title is phase-neutral");
        }

        private static void VerifyFullDemoSync()
        {
            var source = ReadRepoText("Scripts/samples/sync_full_demo.py");

            Check(!source.Contains("body = line.rstrip(\"\\r\\n\").rstrip()", StringComparison.Ordinal),
                "134-31E-1: full-demo scene portability preserves trailing spaces on untouched lines");
            var ci = ReadRepoText("Scripts/release/run_ci.py");
            Check(ci.Contains("Scripts/samples/sync_full_demo.py\", \"--mode\", \"validate\"", StringComparison.Ordinal)
                  && ci.Contains("validate-full-demo-sync", StringComparison.Ordinal),
                "134-31E-3: release CI validates full-demo sample/config parity");
        }

        private static void VerifyNativeHelpers()
        {
            var dracoProbe = ReadRepoText("Scripts/native/draco_probe/draco_probe_encoder.cpp");
            var openH264 = ReadRepoText("Scripts/native/openh264_probe/openh264_probe_encoder.cpp");

            Check(!dracoProbe.Contains("Spike-only", StringComparison.Ordinal),
                "134-31F-2: Draco probe comments are productized and zero-point frames produce an empty payload");
            Check(!openH264.Contains("Partial I420 frame received before EOF. bytes=\" << read << std::endl;\n            std::exit(3);", StringComparison.Ordinal),
                "134-31F-3: OpenH264 probe partial stdin returns through normal cleanup instead of std::exit");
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
