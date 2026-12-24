// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-094 review regression guards.

using System;
using System.Text.Json;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "173-094")]
    [Trait("Domain", "Review")]
    public sealed class Phase173094ReviewTests
    {
        [Fact]
        public void PolicyEmitterDefaultsOutOfRangeTopicIndexesToNoPublish()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PolicyEmitter.cs");

            Assert.DoesNotContain("default: return true;", source, StringComparison.Ordinal);
        }

        [Fact]
        public void VirtualLidarScanLayoutReturnsEmptyNonNullLayoutForNullPattern()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanLayout.cs");
            var build = TestSources.Slice(source, "public static VirtualLidarScanLayout Build", "            var rawRayCount");

            Assert.DoesNotContain("return default;", build, StringComparison.Ordinal);
            Assert.DoesNotContain("column < 0 || column >= rawColumns", source, StringComparison.Ordinal);
        }

        [Fact]
        public void LyricalDepsPopulateSha512AndAvoidSpuriousServiceDependency()
        {
            foreach (var name in new[] { "stereo_msgs_assembly", "visualization_msgs_assembly" })
            {
                using var depsDoc = JsonDocument.Parse(
                    TestSources.Text("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Plugins/" + name + ".deps.json"));
                VerifyDepsJsonClean(depsDoc.RootElement, name);
            }

        }

        private static void VerifyDepsJsonClean(JsonElement element, string packageName)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(string.Equals(prop.Name, "service_msgs_assembly", StringComparison.Ordinal), packageName);
                        Assert.False(string.Equals(prop.Name, "service_msgs_assembly/0.0.0.0", StringComparison.Ordinal), packageName);
                        if (string.Equals(prop.Name, "sha512", StringComparison.Ordinal) && prop.Value.ValueKind == JsonValueKind.String)
                            Assert.False(string.IsNullOrEmpty(prop.Value.GetString()), $"{packageName} has empty sha512");
                        VerifyDepsJsonClean(prop.Value, packageName);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        VerifyDepsJsonClean(item, packageName);
                    break;
            }
        }

        [Fact]
        public void LyricalValidatorRegressionIsSelfContainedAndAssertFree()
        {
            var tests = TestSources.Text("Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package.py");
            tests += TestSources.Text("Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/foundation.py");
            tests += TestSources.Text("Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/layout_metadata_tests.py");
            tests += TestSources.Text("Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/public_boundary_tests.py");

            Assert.DoesNotContain("assert spec.loader is not None", tests, StringComparison.Ordinal);
        }

        [Fact]
        public void RemoteGatewayControllerDoesNotSerializeDeviceToken()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.remotegateway.win64/Runtime/FoxgloveRemoteGatewayController.cs");

            Assert.DoesNotContain("[SerializeField] private string _deviceToken", source, StringComparison.Ordinal);
            Assert.DoesNotContain("_deviceToken", source, StringComparison.Ordinal);
        }

        [Fact]
        public void EditorProcessRunnerLogsStreamFailuresAndKillsProcessTreeWhenAvailable()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/Process/FoxgloveEditorProcessRunner.cs");

            Assert.DoesNotContain("catch\r\n            {\r\n            }", source, StringComparison.Ordinal);
        }
    }
}
