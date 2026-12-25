// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 121 validation for the C# MCAP official conformance runner baseline.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase121Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 121: MCAP Official Conformance Runner For CSharp ===");
            _passed = 0;

            VerifyValidationWiring();
            VerifyConformanceConsole();
            VerifyHarnessOverlay();
            VerifyReportContract();

            Console.WriteLine($"Phase 121: {_passed} checks passed.");
        }

        public static void ValidateConformance()
        {
            Validate();

            var script = RepoPath("Scripts/mcap/conformance/run_phase121_conformance.py");
            var reportPath = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-phase121-" + Guid.NewGuid().ToString("N") + ".json");
            var python = FindPython();
            Check(!string.IsNullOrEmpty(python),
                "121-E0: Python executable is available for phase121 conformance");
            var result = RunProcess(
                python,
                Quote(script) + " --report-path " + Quote(reportPath));

            Check(result.ExitCode == 0,
                "121-E1: phase121 conformance wrapper exits successfully");

            try
            {
                var report = File.ReadAllText(reportPath, Encoding.UTF8);
                Check(report.Contains("\"externalToolingStatus\"", StringComparison.Ordinal)
                      && report.Contains("\"runners\"", StringComparison.Ordinal)
                      && report.Contains("\"verdict\"", StringComparison.Ordinal),
                    "121-E2: phase121 conformance report is written with required schema");
            }
            finally
            {
                try { File.Delete(reportPath); } catch { /* best effort cleanup */ }
            }
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("--phase121", StringComparison.Ordinal)
                  && registry.Contains("--phase121-conformance", StringComparison.Ordinal)
                  && registry.Contains("Phase121Validation.Validate", StringComparison.Ordinal)
                  && registry.Contains("Phase121Validation.ValidateConformance", StringComparison.Ordinal),
                "121-A1: PhaseValidationRegistry wires --phase121 and --phase121-conformance");
            // 121-A2 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.McapConformanceConsoleAndWrapperContractsHold.
        }

        private static void VerifyConformanceConsole()
        {
            // 121-B1..B5 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.McapConformanceConsoleAndWrapperContractsHold.
        }

        private static void VerifyHarnessOverlay()
        {
            var script = ReadRepoText("Scripts/mcap/conformance/run_phase121_conformance.py");
            // 121-C1 and 121-C4 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.McapConformanceConsoleAndWrapperContractsHold.
            Check(!script.Contains("third-party/mcap/regression_checks/conformance/scripts/run-tests/runners/index.ts", StringComparison.Ordinal),
                "121-C3: wrapper does not require editing tracked upstream runner index in place");
        }

        private static void VerifyReportContract()
        {
            var observedCommit = ExpectedObservedCommit();
            // 121-D1 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.McapConformanceConsoleAndWrapperContractsHold.
            Check(observedCommit.Length == 40 && observedCommit.All(IsLowerHex),
                "121-D1b: conformance wrapper pins a lowercase 40-character commit hash");
        }

        private static string ExpectedObservedCommit()
        {
            var script = ReadRepoText("Scripts/mcap/conformance/run_phase121_conformance.py");
            const string prefix = "EXPECTED_OBSERVED_COMMIT = \"";
            foreach (var rawLine in script.Replace("\r\n", "\n").Split('\n'))
            {
                var trimmed = rawLine.Trim();
                if (trimmed.Length > prefix.Length + 1
                    && string.Equals(trimmed.Substring(0, prefix.Length), prefix, StringComparison.Ordinal)
                    && trimmed[trimmed.Length - 1] == '"')
                {
                    return trimmed.Substring(prefix.Length, trimmed.Length - prefix.Length - 1);
                }
            }

            throw new InvalidOperationException("Phase121 conformance wrapper does not declare EXPECTED_OBSERVED_COMMIT.");
        }

        private static bool IsLowerHex(char value)
            => value >= '0' && value <= '9' || value >= 'a' && value <= 'f';

        /// <summary>Maximum time to wait for the full external conformance wrapper before killing it.</summary>
        private const int SubprocessTimeoutMs = 1_500_000;

        private static string FindPython()
        {
            foreach (var candidate in new[] { "python", "python3", "py" })
            {
                var result = RunProcess(candidate, "--version");
                if (result.ExitCode == 0)
                    return candidate;
            }

            return string.Empty;
        }

        private static ProcessResult RunProcess(string fileName, string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo(fileName, arguments)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = RepoRoot()
                };
                using var process = Process.Start(psi);
                if (process == null)
                    return new ProcessResult(-1, string.Empty, "Failed to start process.");

                // Drain stdout and stderr concurrently to prevent pipe deadlock.
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();

                if (!process.WaitForExit(SubprocessTimeoutMs))
                {
                    try { process.Kill(); } catch { /* best effort */ }
                    return new ProcessResult(-1, stdoutTask.Result,
                        stderrTask.Result + "\nProcess timed out after " + SubprocessTimeoutMs + "ms.");
                }

                return new ProcessResult(process.ExitCode, stdoutTask.Result, stderrTask.Result);
            }
            catch (Exception ex)
            {
                return new ProcessResult(-1, string.Empty, ex.Message);
            }
        }

        private static string Quote(string value)
            => "\"" + value.Replace("\"", "\\\"") + "\"";

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
            => Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string RepoRoot()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");
            return root;
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }

        private sealed class ProcessResult
        {
            public readonly int ExitCode;
            public readonly string Output;
            public readonly string Error;

            public ProcessResult(int exitCode, string output, string error)
            {
                ExitCode = exitCode;
                Output = output ?? string.Empty;
                Error = error ?? string.Empty;
            }
        }
    }
}
