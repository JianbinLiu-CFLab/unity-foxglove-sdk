// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-102")]
    public sealed class Phase173102ReviewTests
    {
        [Fact]
        public void DotnetWorkflowRunsLocalEntrypointValidation()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173102WorkflowAndPerformanceThresholdContractsHold();

        [Fact]
        public void MissingMcapReportDoesNotAddASecondaryWorkflowFailure()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173102WorkflowAndPerformanceThresholdContractsHold();

        [Fact]
        public void AnalyzerFreshnessUsesGitLongPathsBeforeCheckoutAndValidatesWin64TypesupportIdentity()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173102WorkflowAndPerformanceThresholdContractsHold();

        [Fact]
        public void PerformanceThresholdsKeepGen2CollectionsMeaningful()
        {
            using var document = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.sdk/Tests/Performance/performance-thresholds.json");
            var root = document.RootElement;
            Assert.Equal(10, root.GetProperty("defaults").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(10, root.GetProperty("modes").GetProperty("quick").GetProperty("defaults").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(50, root.GetProperty("modes").GetProperty("full").GetProperty("defaults").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(2000, root.GetProperty("scenarios").GetProperty("LargePayloadFanout").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(2000, root.GetProperty("modes").GetProperty("quick").GetProperty("scenarios").GetProperty("LargePayloadFanout").GetProperty("maxGen2Collections").GetInt32());
            Assert.Equal(2000, root.GetProperty("modes").GetProperty("full").GetProperty("scenarios").GetProperty("LargePayloadFanout").GetProperty("maxGen2Collections").GetInt32());
            new UnitPhase173102To109AndWorkflowContractsTests().Phase173102WorkflowAndPerformanceThresholdContractsHold();
        }

    }
}
