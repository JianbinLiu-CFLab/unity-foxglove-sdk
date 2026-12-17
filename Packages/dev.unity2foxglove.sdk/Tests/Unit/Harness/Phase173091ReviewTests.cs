// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-091 review regressions for DTO, profiler, R2FU, and Phase172 validation findings.

using System;
using System.Linq;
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
                var test = TestSources.Text("Scripts/ros2forunity/windows/" + distro + "/regression_checks/test_build_r2fu_runtime_package.py");
                if (distro == "lyrical")
                {
                    test += TestSources.Text("Scripts/ros2forunity/windows/lyrical/regression_checks/test_build_r2fu_runtime_package/foundation.py");
                    test += TestSources.Text("Scripts/ros2forunity/windows/lyrical/regression_checks/test_build_r2fu_runtime_package/dependency_description_tests.py");
                }
                var builder = TestSources.Text("Scripts/ros2forunity/windows/" + distro + "/build_r2fu_runtime_package.py");

                var testLines = test.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                var builderLines = builder.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

                Assert.True(HasOrdinalPythonText(test, "Repo root resolution failed"));
                Assert.True(testLines.Any(l => l.TrimStart().StartsWith("def test_patch_deps_json_sha512_updates_inventory_hash(", StringComparison.Ordinal)));
                Assert.True(builderLines.Any(l => string.Equals(l.Trim(), "def sha512_file(path: Path) -> str:", StringComparison.Ordinal)));
                Assert.True(builderLines.Any(l => string.Equals(l.Trim(), "def patch_deps_json_sha512(package: Path) -> None:", StringComparison.Ordinal)));
                Assert.True(builderLines.Any(l => string.Equals(l.Trim(), "patch_deps_json_sha512(paths.package)", StringComparison.Ordinal)));
            }
        }

        private static bool HasOrdinalPythonText(string text, string expected)
        {
            if (string.IsNullOrEmpty(expected) || text.Length < expected.Length)
                return false;
            for (var i = 0; i <= text.Length - expected.Length; i++)
            {
                if (string.Compare(text, i, expected, 0, expected.Length, StringComparison.Ordinal) == 0)
                    return true;
            }
            return false;
        }
    }
}
