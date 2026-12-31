// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-094 review regression guards.

using System;
using System.Text.Json;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "173-094")]
    [Trait("Domain", "Review")]
    public sealed class LyricalDepsManifestTests
    {
        [Fact]
        public void LyricalDepsPopulateSha512AndAvoidSpuriousServiceDependency()
        {
            foreach (var name in new[] { "stereo_msgs_assembly", "visualization_msgs_assembly" })
            {
                using var depsDoc = JsonDocument.Parse(
                    TestSources.Text("Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Ros2ForUnity/Plugins/" + name + ".deps.json"));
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
    }
}
