// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-095 review regression guards.

using System;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "173-095")]
    [Trait("Domain", "Review")]
    public sealed class Phase173095ReviewTests
    {
        [Fact]
        public void SlowLocalServiceCallKeepsCompletedResponse()
        {
            var descriptor = new FoxgloveGeneratedServiceDescriptor(
                "/phase173/slow",
                "phase173.Slow",
                string.Empty,
                "phase173.Request",
                "phase173.Response",
                _ =>
                {
                    Thread.Sleep(5);
                    return new JObject { ["applied"] = true };
                });

            var result = FoxgloveLocalServiceCall.Invoke(descriptor, new JObject(), TimeSpan.FromTicks(1));

            Assert.Equal(FoxgloveLocalServiceCallStatus.CompletedButSlow, result.Status);
            Assert.True(result.Response["applied"].Value<bool>());
            Assert.Contains("completed after", result.Error, StringComparison.Ordinal);
        }

        [Fact]
        public void TransportStatsMetaUsesScriptImporterAndOpaqueGuid()
        {
            var meta = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Transport/Common/TransportStats.cs.meta");

            Assert.DoesNotContain("DefaultImporter:", meta, StringComparison.Ordinal);
            Assert.DoesNotContain("a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7", meta, StringComparison.Ordinal);
        }

        [Fact]
        public void Ros2BridgePublishingLivesInDedicatedProvider()
        {
            var main = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");

            Assert.DoesNotContain("Ros2Bridge", main, StringComparison.Ordinal);
        }

        [Fact]
        public void R2fuGuardHelperUsesRepositoryShapeSentinel()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/R2fuGuardHelperOptimizationTests.cs");

            Assert.DoesNotContain("Unity2Foxglove.sln", source, StringComparison.Ordinal);
            Assert.DoesNotContain("\".git\"", source, StringComparison.Ordinal);
        }

        [Fact]
        public void TerunServiceSchemaRejectsEmptyJsonTypes()
        {
            foreach (var jsonType in new[] { string.Empty, " " })
            {
                var error = Assert.Throws<ArgumentException>("jsonType", () => TerunServiceSchemaModel.Scalar(jsonType));
                Assert.StartsWith("TerunServiceSchemaModel.JsonType must be non-empty.", error.Message);
            }
            Assert.Equal("string", TerunServiceSchemaModel.Scalar("string").JsonType);

            var invalid = (TerunServiceSchemaModel)Activator.CreateInstance(
                typeof(TerunServiceSchemaModel), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, new object[] { string.Empty, null, null, null }, null);
            var emission = Assert.Throws<ArgumentException>("schema", () => TerunServiceSchemaEmitter.Emit(invalid));
            Assert.StartsWith("TerunServiceSchemaModel.JsonType must be non-empty.", emission.Message);
        }
    }
}
