// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-102")]
    public sealed class PerformanceThresholdConfigTests
    {
        [Fact]
        public void PerformanceThresholdsKeepGen2CollectionsMeaningful()
        {
            using var document = StructuredConfigContract.LoadJsonDocument(
                "Packages/backends/dev.terun.foxglove/Tests/Performance/performance-thresholds.json");
            var root = document.RootElement;
            Assert.Equal(10, root.GetProperty("defaults").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(10, root.GetProperty("modes").GetProperty("quick").GetProperty("defaults").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(50, root.GetProperty("modes").GetProperty("full").GetProperty("defaults").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(2000, root.GetProperty("scenarios").GetProperty("LargePayloadFanout").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(2000, root.GetProperty("modes").GetProperty("quick").GetProperty("scenarios").GetProperty("LargePayloadFanout").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(2000, root.GetProperty("modes").GetProperty("full").GetProperty("scenarios").GetProperty("LargePayloadFanout").GetProperty("maxGen2Collections").GetInt32());
        }

    }
}
