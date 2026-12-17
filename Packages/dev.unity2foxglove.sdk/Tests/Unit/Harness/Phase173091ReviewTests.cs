// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-091 review regressions for DTO, profiler, R2FU, and Phase172 validation findings.

using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "173-091")]
    [Trait("Domain", "Review")]
    public sealed class Phase173091ReviewTests
    {
        [Fact]
        public void ReadOnlyListIsResponseOnlyNotMutableRequestCollection()
        {
            Assert.False(FoxServiceDtoTypeNames.IsListContract("System.Collections.Generic.IReadOnlyList<T>"));
            Assert.False(FoxServiceDtoTypeNames.IsMutableCollectionContract("System.Collections.Generic.IReadOnlyList<T>"));
            Assert.True(FoxServiceDtoTypeNames.IsListContract(
                "System.Collections.Generic.IReadOnlyList<T>",
                FoxServiceDtoRules.ResponseSide));
        }

        [Fact]
        public void ProfilerSampleScopesRecordThreadAffinity()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/Profiling/UnityProfilerAdapter.cs");

            Assert.Contains("must be disposed on the same thread", source, StringComparison.Ordinal);
            Assert.Contains("private int _threadId;", source, StringComparison.Ordinal);
            Assert.Contains("_threadId = Environment.CurrentManagedThreadId;", source, StringComparison.Ordinal);
            Assert.Contains("Debug.Assert(", source, StringComparison.Ordinal);
        }

        [Fact]
        public void CameraHealthValidationUsesLocalRepoRootLookup()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/CameraHealthCaptureAdmissionValidation.cs");

            Assert.Contains("private static string FindRepoRoot()", source, StringComparison.Ordinal);
            Assert.Contains("AppContext.BaseDirectory", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Phase16Validation.FindRepoRoot()", source, StringComparison.Ordinal);
        }

        [Fact]
        public void R2fuCameraBridgeDocumentsLowFrequencyFindObjectsAllocation()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs");
            var refresh = TestSources.Slice(source, "private void RefreshBindings()", "        private void RefreshRawImageBindings");

            Assert.Contains("Intentional low-frequency scan", refresh, StringComparison.Ordinal);
            Assert.Contains("0.5s throttle", refresh, StringComparison.Ordinal);
            Assert.Contains("FindObjectsByType<FoxgloveCameraPublisher>", refresh, StringComparison.Ordinal);
        }

        [Fact]
        public void R2fuBuilderTestsValidateRepoRootAndDepsHashPatch()
        {
            foreach (var distro in new[] { "humble", "jazzy", "lyrical" })
            {
                var builder = TestSources.Text("Scripts/ros2forunity/windows/" + distro + "/build_r2fu_runtime_package.py");
                var builderLines = builder.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

                Assert.True(builderLines.Any(l => string.Equals(l.Trim(), "def sha512_file(path: Path) -> str:", StringComparison.Ordinal)));
                Assert.True(builderLines.Any(l => string.Equals(l.Trim(), "def patch_deps_json_sha512(package: Path) -> None:", StringComparison.Ordinal)));
                Assert.True(builderLines.Any(l => string.Equals(l.Trim(), "patch_deps_json_sha512(paths.package)", StringComparison.Ordinal)));
            }

            var (exitCode, output) = RunR2fuBuilderDepsHashPythonTests();
            Assert.True(exitCode == 0, "R2FU builder deps.json sha512 regression tests failed:\n" + output);

            var outputLines = output
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();
            Assert.True(
                outputLines.Any(l => l.StartsWith("Ran 3 tests in ", StringComparison.Ordinal)),
                "Expected exactly 3 distro deps.json sha512 tests to execute:\n" + output);
            Assert.Equal("OK", outputLines[outputLines.Length - 1]);
            Assert.Equal(3, outputLines.Count(l => l.EndsWith(" ... ok", StringComparison.Ordinal)));
            foreach (var distro in new[] { "humble", "jazzy", "lyrical" })
            {
                var expectedPrefix = "test_patch_deps_json_sha512_updates_inventory_hash (Scripts.ros2forunity.windows." + distro + ".";
                Assert.True(
                    outputLines.Any(l => l.StartsWith(expectedPrefix, StringComparison.Ordinal)),
                    "Expected verbose execution output for distro " + distro + ":\n" + output);
            }
        }

        private static (int ExitCode, string Output) RunR2fuBuilderDepsHashPythonTests()
        {
            var candidates = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            Exception lastError = null;
            foreach (var executable in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo(executable)
                    {
                        WorkingDirectory = TestSources.RepoRoot,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-B");
                    psi.ArgumentList.Add("-m");
                    psi.ArgumentList.Add("unittest");
                    psi.ArgumentList.Add("Scripts.ros2forunity.windows.humble.regression_checks.test_build_r2fu_runtime_package.RuntimePackageExtractionTests.test_patch_deps_json_sha512_updates_inventory_hash");
                    psi.ArgumentList.Add("Scripts.ros2forunity.windows.jazzy.regression_checks.test_build_r2fu_runtime_package.RuntimePackageExtractionTests.test_patch_deps_json_sha512_updates_inventory_hash");
                    psi.ArgumentList.Add("Scripts.ros2forunity.windows.lyrical.regression_checks.test_build_r2fu_runtime_package.RuntimePackageExtractionTests.test_patch_deps_json_sha512_updates_inventory_hash");
                    psi.ArgumentList.Add("-v");

                    using var process = Process.Start(psi);
                    if (process == null)
                        continue;

                    var stdoutTask = process.StandardOutput.ReadToEndAsync();
                    var stderrTask = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(30000))
                    {
                        try { process.Kill(entireProcessTree: true); } catch { }
                        return (-1, "Timed out running R2FU builder deps.json sha512 Python tests.");
                    }

                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    return (process.ExitCode, stdoutTask.Result + "\n" + stderrTask.Result);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            throw new InvalidOperationException("Could not launch python/python3 for R2FU builder regression tests.", lastError);
        }
    }
}
