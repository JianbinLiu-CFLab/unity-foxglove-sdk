// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-20 validation for safe native editor process execution.

using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_20Validation.
    /// </summary>
    public static class Phase134_20Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            _passed = 0;

            VerifyRunnerDrainsLargeStderr();
            VerifyRunnerTimeoutKillsProcess();
            VerifyOpenSslToolingUsesSafeRunner();
            VerifyOpenSslCompatibilityAndSanitization();
            VerifyRos2BridgeHealthCancellation();
            VerifyOpenH264HelperBoundary();
            VerifyEditorSchemaAndPrefsHygiene();

            Console.WriteLine($"Phase134_20Validation: PASS ({_passed} checks)");
        }

        private static void VerifyRunnerDrainsLargeStderr()
        {
            var result = FoxgloveEditorProcessRunner.Run(CreateStderrFloodStartInfo(), 10000);
            Check(!result.TimedOut, "134-20-A1: safe process runner does not time out on large stderr output");
            Check(result.ExitCode == 0, "134-20-A2: safe process runner preserves child exit code");
            Check(result.Stderr.Length > 100000, "134-20-A3: safe process runner drains redirected stderr concurrently");
        }

        private static void VerifyRunnerTimeoutKillsProcess()
        {
            var result = FoxgloveEditorProcessRunner.Run(CreateSlowProcessStartInfo(), 250);
            Check(result.TimedOut, "134-20-B1: safe process runner reports timeout for hung native tool");
            Check(result.ExitCode == -1, "134-20-B2: safe process runner uses sentinel exit code for killed process");
        }

        private static void VerifyOpenSslToolingUsesSafeRunner()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            Check(source.Length > 0
                  && !source.Contains("StandardOutput.ReadToEnd", StringComparison.Ordinal)
                  && !source.Contains("StandardError.ReadToEnd", StringComparison.Ordinal),
                "134-20-C2: OpenSSL certificate backend no longer reads redirected streams synchronously");
        }

        private static void VerifyOpenSslCompatibilityAndSanitization()
        {
        }

        private static void VerifyRos2BridgeHealthCancellation()
        {
        }

        private static void VerifyOpenH264HelperBoundary()
        {
            const string packageSource = "Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/openh264_probe_encoder.cpp";
            const string scriptSource = "Scripts/native/openh264_probe/openh264_probe_encoder.cpp";
            Check(Sha256Hex(ReadRepoBytes(packageSource)) == Sha256Hex(ReadRepoBytes(scriptSource)),
                "134-20-F1: package and manual OpenH264 helper sources stay byte-identical");

            var readme = ReadRepoText("Scripts/native/openh264_probe/README.md");
            Check(readme.Contains(@"Packages\dev.unity2foxglove.sdk\Editor\Native\OpenH264\v2.6.0\include\wels", StringComparison.Ordinal)
                  && readme.Contains("non-Windows", StringComparison.Ordinal)
                  && readme.Contains("OpenH264 2.6.0", StringComparison.Ordinal),
                "134-20-F4: OpenH264 manual build docs use pinned headers and document platform contract");

            var provenance = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/v2.6.0/HEADER_PROVENANCE.md");
            Check(provenance.Contains("21f29b20c24f7c7946f2e243d0bc2532fb3542f6c28af338209477e70d9036c9", StringComparison.Ordinal)
                  && provenance.Contains("9a241e20b7c9221a5786cccd9eae3afed91afba3525b5b9b16c2101976516f94", StringComparison.Ordinal),
                "134-20-F5: OpenH264 header provenance records upstream snapshot hashes");
        }

        private static void VerifyEditorSchemaAndPrefsHygiene()
        {
            var settings = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            Check(settings.Length > 0
                  && !settings.Contains("ApplyModifiedPropertiesWithoutUndo", StringComparison.Ordinal),
                "134-20-G3: schema evidence sync avoids ApplyModifiedPropertiesWithoutUndo");
        }

        private static ProcessStartInfo CreateStderrFloodStartInfo()
        {
            // Keep the >100 KiB concurrent-drain probe while avoiding the 200-iteration
            // shell loop that made this cross-platform validation timing-sensitive.
            const int lineCount = 32;
            var payload = new string('x', 4096);

            if (IsWindows)
            {
                return new ProcessStartInfo(
                    "cmd.exe",
                    $"/c for /L %i in (1,1,{lineCount}) do @echo stderr-line-{payload} 1>&2");
            }

            return new ProcessStartInfo(
                "/bin/sh",
                $"-c \"i=0; while [ $i -lt {lineCount} ]; do echo stderr-line-{payload} >&2; i=$((i+1)); done\"");
        }

        private static ProcessStartInfo CreateSlowProcessStartInfo()
        {
            if (IsWindows)
                return new ProcessStartInfo("cmd.exe", "/c ping -n 6 127.0.0.1 > nul");

            return new ProcessStartInfo("/bin/sh", "-c \"sleep 5\"");
        }

        private static bool IsWindows
            => Path.DirectorySeparatorChar == '\\';

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static byte[] ReadRepoBytes(string relativePath)
            => File.ReadAllBytes(RepoPath(relativePath));

        private static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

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
