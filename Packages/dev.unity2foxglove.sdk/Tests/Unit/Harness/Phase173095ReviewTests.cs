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
        public void FoxServiceSchemaRejectsEmptyJsonTypes()
        {
            foreach (var jsonType in new[] { string.Empty, " " })
            {
                var error = Assert.Throws<ArgumentException>("jsonType", () => FoxServiceSchemaModel.Scalar(jsonType));
                Assert.StartsWith("FoxServiceSchemaModel.JsonType must be non-empty.", error.Message);
            }
            Assert.Equal("string", FoxServiceSchemaModel.Scalar("string").JsonType);

            var invalid = (FoxServiceSchemaModel)Activator.CreateInstance(
                typeof(FoxServiceSchemaModel), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, new object[] { string.Empty, null, null, null }, null);
            var emission = Assert.Throws<ArgumentException>("schema", () => FoxServiceSchemaEmitter.Emit(invalid));
            Assert.StartsWith("FoxServiceSchemaModel.JsonType must be non-empty.", emission.Message);
        }
    }
}
