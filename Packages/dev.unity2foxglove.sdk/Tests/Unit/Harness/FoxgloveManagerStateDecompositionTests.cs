// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Reflection;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "170D")]
    [Trait("Domain", "Manager")]
    public sealed class FoxgloveManagerStateDecompositionTests
    {
        [Fact]
        public void RecordingRuntimeStateCanClearAndTakePendingSidecar()
        {
            var sidecar = new SchemaEvidenceSidecarResult(
                success: true,
                complete: true,
                sidecarDirectory: "sidecar",
                warnings: Array.Empty<string>(),
                temporaryDirectory: "temp");
            var state = new RecordingRuntimeState();

            Assert.False(state.HasPendingSidecar);

            state.PendingSidecar = sidecar;
            Assert.True(state.HasPendingSidecar);
            Assert.Same(sidecar, state.TakePendingSidecar());
            Assert.False(state.HasPendingSidecar);

            state.PendingSidecar = sidecar;
            state.Clear();
            Assert.False(state.HasPendingSidecar);
        }





        [Fact]
        public void ReplayRuntimeStateCanInvalidateResolvedReplayPathCache()
        {
            var state = new ReplayRuntimeState
            {
                CachedReplayFilePathInput = "input.mcap",
                CachedResolvedReplayFilePath = "C:/project/input.mcap",
                LivePublishersDisabled = true
            };

            state.InvalidateResolvedReplayFilePathCache();

            Assert.Null(state.CachedReplayFilePathInput);
            Assert.Null(state.CachedResolvedReplayFilePath);
            Assert.True(state.LivePublishersDisabled);
        }

        [Fact]
        public void StatisticsRuntimeStateCanResetFrameStallDiagnostics()
        {
            var state = new StatisticsRuntimeState
            {
                NextPublishCadenceDiagnosticsSummaryTime = 1d,
                LastFrameStallDiagnosticsTime = 2d,
                LastFrameStallGcBytes = 3,
                LastFrameStallMonoUsedBytes = 4,
                LastFrameStallTotalAllocatedBytes = 5,
                LastFrameStallTransportDroppedDataFrames = 6,
                LastFrameStallGcCount0 = 7,
                LastFrameStallGcCount1 = 8,
                LastFrameStallGcCount2 = 9,
                FrameStallStageRuntimeTickMs = 10d,
                FrameStallStageClientLifecycleDrainMs = 11d,
                FrameStallStageClientMessageDrainMs = 12d,
                FrameStallStagePublishCadenceDiagnosticsMs = 13d,
                FrameStallStageLiveOutputModeWatchersMs = 14d,
                FrameStallStageRemoteMcapRefreshMs = 15d,
                FrameStallStageReplayCursorEndpointRefreshMs = 16d,
                FrameStallStageTotalMs = 17d,
                PublishCadenceDiagnosticsWasEnabled = true,
                FrameStallDiagnosticsWasEnabled = true
            };

            state.ResetFrameStallDiagnostics();

            Assert.Equal(1d, state.NextPublishCadenceDiagnosticsSummaryTime);
            Assert.Equal(0d, state.LastFrameStallDiagnosticsTime);
            Assert.Equal(0, state.LastFrameStallGcBytes);
            Assert.Equal(0, state.LastFrameStallMonoUsedBytes);
            Assert.Equal(0, state.LastFrameStallTotalAllocatedBytes);
            Assert.Equal(0, state.LastFrameStallTransportDroppedDataFrames);
            Assert.Equal(0, state.LastFrameStallGcCount0);
            Assert.Equal(0, state.LastFrameStallGcCount1);
            Assert.Equal(0, state.LastFrameStallGcCount2);
            Assert.Equal(0d, state.FrameStallStageRuntimeTickMs);
            Assert.Equal(0d, state.FrameStallStageClientLifecycleDrainMs);
            Assert.Equal(0d, state.FrameStallStageClientMessageDrainMs);
            Assert.Equal(0d, state.FrameStallStagePublishCadenceDiagnosticsMs);
            Assert.Equal(0d, state.FrameStallStageLiveOutputModeWatchersMs);
            Assert.Equal(0d, state.FrameStallStageRemoteMcapRefreshMs);
            Assert.Equal(0d, state.FrameStallStageReplayCursorEndpointRefreshMs);
            Assert.Equal(0d, state.FrameStallStageTotalMs);
            Assert.True(state.PublishCadenceDiagnosticsWasEnabled);
            Assert.True(state.FrameStallDiagnosticsWasEnabled);
            Assert.NotNull(state.PublishCadenceDiagnostics);
        }

        [Fact]
        public void PublishCadenceTopicSummaryIsIdempotent()
        {
            var diagnostics = new PublishCadenceDiagnostics();
            diagnostics.Record("/demo", "json", 1.0, 7);
            diagnostics.Record("/demo", "json", 1.01, 7);

            var topicsField = typeof(PublishCadenceDiagnostics).GetField("_topics", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(topicsField);
            var topics = topicsField.GetValue(diagnostics);
            var values = (IEnumerable)topics.GetType().GetProperty("Values").GetValue(topics);
            object topicStats = null;
            foreach (var value in values)
            {
                topicStats = value;
                break;
            }

            Assert.NotNull(topicStats);
            var buildSummary = topicStats.GetType().GetMethod("BuildSummary", BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(buildSummary);

            var first = (string)buildSummary.Invoke(topicStats, Array.Empty<object>());
            var second = (string)buildSummary.Invoke(topicStats, Array.Empty<object>());

            Assert.Equal(first, second);
            Assert.Contains("burstFrames=1", first, StringComparison.Ordinal);
        }




    }
}
