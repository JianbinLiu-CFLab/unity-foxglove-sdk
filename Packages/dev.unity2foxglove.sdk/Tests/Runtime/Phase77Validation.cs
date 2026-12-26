// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 77 validation for manual-only FFmpeg setup UX.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the editor-only manual FFmpeg setup UX through source
    /// checks so the runtime test assembly stays Unity-free.
    /// </summary>
    public static class Phase77Validation
    {
        private static int _passed;

        /// <summary>Runs all Phase 77 validation checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 77: FFmpeg Manual Setup UX ===");
            _passed = 0;

            VerifyNoAutomaticInstallerSources();
            VerifyCameraEditorSource();
            VerifyDocsAndNotices();

            Console.WriteLine($"Phase 77: {_passed} checks passed.");
        }

        private static void VerifyNoAutomaticInstallerSources()
        {
            Check(string.IsNullOrEmpty(ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FfmpegInstallManifest.cs")),
                "77A-1: no pinned FFmpeg download manifest is shipped");
            Check(string.IsNullOrEmpty(ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FfmpegInstallLocation.cs")),
                "77A-2: no FFmpeg install-location helper is shipped");
            Check(string.IsNullOrEmpty(ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FfmpegInstaller.cs")),
                "77A-3: no automatic FFmpeg downloader/installer is shipped");
        }

        private static void VerifyCameraEditorSource()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            // Positive 77D-2/3/6/7/8/9/10 checks migrated to HandshakeFfmpegDocsAcceptanceConformanceAndBaselineStructuralContractTests;
            // negative 77D-4/5/8 checks migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
            Check(!string.IsNullOrEmpty(source), "77D-1: camera editor source exists");
        }

        private static void VerifyDocsAndNotices()
        {
            // 77E-1..77E-5 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + name);

            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(full) ? PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath) : "";
        }

        private static string FindRepoRoot()
        {
            var dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            return null;
        }
    }
}
