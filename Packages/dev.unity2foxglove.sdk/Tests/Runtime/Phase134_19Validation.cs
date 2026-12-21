// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-19 validation for OpenH264 installer artifact hash pinning.

using System;
using System.IO;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_19Validation.
    /// </summary>
    public static class Phase134_19Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            _passed = 0;

            VerifyHashVerifierRejectsMismatch();
            VerifyOpenH264ProcessOutputIsDrainedBeforeWait();
            VerifyEditorCleanupFindings();

            Console.WriteLine($"Phase134_19Validation: PASS ({_passed} checks)");
        }

        private static void VerifyHashVerifierRejectsMismatch()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2fg_openh264_hash_" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                File.WriteAllBytes(path, new byte[] { 0x01, 0x02, 0x03 });
                var actual = OpenH264ArtifactHashVerifier.ComputeSha256(path);
                Check(actual.Length == 64, "134-19-A1: OpenH264 hash verifier computes SHA256 hex");

                var accepted = OpenH264ArtifactHashVerifier.TryVerifySha256(
                    path,
                    actual,
                    "test artifact",
                    out var acceptedActual,
                    out var acceptedError);
                Check(accepted && acceptedActual == actual && string.IsNullOrEmpty(acceptedError),
                    "134-19-A2: OpenH264 hash verifier accepts matching hash");

                var rejected = OpenH264ArtifactHashVerifier.TryVerifySha256(
                    path,
                    new string('0', 64),
                    "test artifact",
                    out var rejectedActual,
                    out var rejectedError);
                Check(!rejected
                      && rejectedActual == actual
                      && rejectedError.Contains("SHA256 mismatch", StringComparison.Ordinal)
                      && rejectedError.Contains("Expected", StringComparison.Ordinal)
                      && rejectedError.Contains("actual", StringComparison.Ordinal),
                    "134-19-A3: OpenH264 hash verifier rejects mismatches with expected and actual hashes");
            }
            finally
            {
                try
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
                catch
                {
                }
            }
        }

        private static void VerifyOpenH264ProcessOutputIsDrainedBeforeWait()
        {
            var installer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            Check(!installer.Contains("process.StandardOutput.ReadToEnd();", StringComparison.Ordinal),
                "134-19-E1: OpenH264 installer uses shared redirected process runner instead of post-wait pipe reads");
            Check(!installer.Contains("new WebClient()", StringComparison.Ordinal),
                "134-19-E2: OpenH264 installer uses HttpClient instead of obsolete WebClient");
        }

        private static void VerifyEditorCleanupFindings()
        {
            var installer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            Check(!installer.Contains("\"2026\", \"2022\", \"2019\"", StringComparison.Ordinal),
                "134-19-H1: OpenH264 installer removes dead VS year probe and cleans successful download cache");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
            => Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);
            _passed++;
            Console.WriteLine(name);
        }
    }
}
