// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    public sealed class PublishCadenceDiagnosticsTests
    {
        [Fact]
        public void BuildAndResetSummaryReportsBurstStatsAndClearsState()
        {
            var diagnostics = new PublishCadenceDiagnostics();
            Assert.Equal(string.Empty, diagnostics.BuildAndResetSummary());

            diagnostics.Record("/cam", "protobuf", 1.000, frameCount: 10);
            diagnostics.Record("/cam", "protobuf", 1.010, frameCount: 10);
            diagnostics.Record("/cam", "protobuf", 1.110, frameCount: 11);
            diagnostics.Record("   ", null, 1.200, frameCount: 12);

            var summary = diagnostics.BuildAndResetSummary();
            Assert.Contains("topic=/cam encoding=protobuf messages=3", summary, StringComparison.Ordinal);
            Assert.Contains("maxPerFrame=2 burstFrames=1", summary, StringComparison.Ordinal);
            Assert.Contains("topic=(empty) encoding=(empty) messages=1", summary, StringComparison.Ordinal);
            Assert.Equal(string.Empty, diagnostics.BuildAndResetSummary());
        }
    }
}
