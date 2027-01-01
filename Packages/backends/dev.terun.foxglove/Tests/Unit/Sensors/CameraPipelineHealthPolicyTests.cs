// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 172 camera health-based capture admission checks.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Util;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraPipelineHealthPolicyTests
    {
        [Fact]
        public void BalancedModeSkipsBusyPipelineBeforeCapture()
        {
            var healthy = new CameraPipelineHealthInput
            {
                Mode = CameraPipelineHealthMode.Balanced,
                PendingReadbacks = 0,
                MaxPendingReadbacks = 2,
                EncodeQueueDepth = 0,
                MaxEncodeQueueDepth = 2,
                CompletedQueueDepth = 0,
                MaxCompletedQueueDepth = 2,
                VideoOutputQueueDepth = 0,
                MaxVideoOutputQueueDepth = 2,
                Width = 640,
                Height = 480,
                MaxPixelsPerFrame = 640 * 480
            };

            Assert.True(CameraPipelineHealthPolicy.Evaluate(healthy).AllowCapture);

            var readbackBusy = healthy;
            readbackBusy.PendingReadbacks = 2;
            Assert.Equal(
                CameraPipelineHealthSkipReason.ReadbackQueueFull,
                CameraPipelineHealthPolicy.Evaluate(readbackBusy).SkipReason);

            var encodeBusy = healthy;
            encodeBusy.EncodeQueueDepth = 1;
            Assert.Equal(
                CameraPipelineHealthSkipReason.EncodeQueueFull,
                CameraPipelineHealthPolicy.Evaluate(encodeBusy).SkipReason);

            var completedBusy = healthy;
            completedBusy.CompletedQueueDepth = 1;
            Assert.Equal(
                CameraPipelineHealthSkipReason.CompletedQueueFull,
                CameraPipelineHealthPolicy.Evaluate(completedBusy).SkipReason);

            var videoBusy = healthy;
            videoBusy.VideoOutputQueueDepth = 2;
            Assert.Equal(
                CameraPipelineHealthSkipReason.VideoOutputQueueFull,
                CameraPipelineHealthPolicy.Evaluate(videoBusy).SkipReason);

            var videoInputBusy = healthy;
            videoInputBusy.VideoInputQueueDepth = 2;
            videoInputBusy.MaxVideoInputQueueDepth = 2;
            Assert.Equal(
                CameraPipelineHealthSkipReason.VideoInputQueueFull,
                CameraPipelineHealthPolicy.Evaluate(videoInputBusy).SkipReason);

            var cooling = healthy;
            cooling.RenderPressureCooldownActive = true;
            Assert.Equal(
                CameraPipelineHealthSkipReason.RenderPressureCooldown,
                CameraPipelineHealthPolicy.Evaluate(cooling).SkipReason);
        }

        [Fact]
        public void JpegHealthGatesIgnoreRawOnlyAndVideoCapture()
        {
            Assert.True(CameraPipelineHealthPolicy.ShouldApplyJpegHealthGates(false, true));
            Assert.False(CameraPipelineHealthPolicy.ShouldApplyJpegHealthGates(false, false));
            Assert.False(CameraPipelineHealthPolicy.ShouldApplyJpegHealthGates(true, true));
        }

        [Fact]
        public void VideoCaptureDoesNotUseJpegPixelBudget()
        {
            Assert.Equal(0, CameraPipelineHealthPolicy.ResolveMaxPixelsPerFrame(true, 1));
            Assert.Equal(123, CameraPipelineHealthPolicy.ResolveMaxPixelsPerFrame(false, 123));
        }

        [Fact]
        public void EncodeResultsRefreshCameraTimingSnapshot()
        {
            CameraTimingDiagnostics.Reset();
            var diagnostics = new CameraPublishDiagnostics();
            try
            {
                diagnostics.RecordJpegEncodeResult(12d, 3d, 42, 2d);

                var snapshot = CameraTimingDiagnostics.LastSnapshotOrDefault;
                Assert.True(snapshot.HasFrame);
                Assert.Equal(12d, snapshot.JpegEncodeMs);
                Assert.Equal(3d, snapshot.SerializeMs);
                Assert.Equal(42, snapshot.JpegBytes);
            }
            finally
            {
                diagnostics.ResetCameraState();
                CameraTimingDiagnostics.Reset();
            }
        }

        [Fact]
        public void CameraTimingSnapshotRetainsIndependentPublishers()
        {
            CameraTimingDiagnostics.Reset();
            var first = new CameraPublishDiagnostics();
            var second = new CameraPublishDiagnostics();
            try
            {
                first.RecordRenderMs(20d, 1d, 0, 0);
                second.RecordRenderMs(5d, 2d, 0, 0);
                Assert.Equal(5d, CameraTimingDiagnostics.LastSnapshotOrDefault.RenderMs);

                first.ResetCameraState();
                Assert.Equal(5d, CameraTimingDiagnostics.LastSnapshotOrDefault.RenderMs);
            }
            finally
            {
                first.ResetCameraState();
                second.ResetCameraState();
                CameraTimingDiagnostics.Reset();
            }
        }

        [Fact]
        public void CameraTimingSnapshotDoesNotMixOlderHighMetricsIntoNewestFrame()
        {
            CameraTimingDiagnostics.Reset();
            var first = new CameraPublishDiagnostics();
            var second = new CameraPublishDiagnostics();
            try
            {
                first.RecordRenderMs(99d, 1d, 0, 0);
                second.RecordRenderMs(5d, 2d, 0, 0);

                var snapshot = CameraTimingDiagnostics.LastSnapshotOrDefault;
                Assert.Equal(5d, snapshot.RenderMs);
                Assert.Equal(2d, snapshot.RecordedRealtimeSeconds);
            }
            finally
            {
                first.ResetCameraState();
                second.ResetCameraState();
                CameraTimingDiagnostics.Reset();
            }
        }

        [Fact]
        public void OffModeStillHonorsCadenceAndHardBudgetsOnly()
        {
            var input = new CameraPipelineHealthInput
            {
                Mode = CameraPipelineHealthMode.Off,
                PendingReadbacks = 0,
                MaxPendingReadbacks = 1,
                EncodeQueueDepth = 99,
                MaxEncodeQueueDepth = 1,
                CompletedQueueDepth = 99,
                MaxCompletedQueueDepth = 1,
                VideoOutputQueueDepth = 99,
                MaxVideoOutputQueueDepth = 1,
                RenderPressureCooldownActive = true,
                Width = 640,
                Height = 480,
                MaxPixelsPerFrame = 640 * 480
            };

            Assert.True(CameraPipelineHealthPolicy.Evaluate(input).AllowCapture);

            input.PendingReadbacks = 1;
            Assert.Equal(
                CameraPipelineHealthSkipReason.ReadbackQueueFull,
                CameraPipelineHealthPolicy.Evaluate(input).SkipReason);
        }

        [Fact]
        public void CameraHealthModesHaveDistinctQueuePressureThresholds()
        {
            var input = new CameraPipelineHealthInput
            {
                Mode = CameraPipelineHealthMode.Conservative,
                PendingReadbacks = 0,
                MaxPendingReadbacks = 2,
                EncodeQueueDepth = 0,
                MaxEncodeQueueDepth = 2,
                CompletedQueueDepth = 0,
                MaxCompletedQueueDepth = 2,
                VideoOutputQueueDepth = 1,
                MaxVideoOutputQueueDepth = 4,
                Width = 640,
                Height = 480
            };

            Assert.Equal(
                CameraPipelineHealthSkipReason.VideoOutputQueueFull,
                CameraPipelineHealthPolicy.Evaluate(input).SkipReason);

            input.Mode = CameraPipelineHealthMode.Balanced;
            Assert.True(CameraPipelineHealthPolicy.Evaluate(input).AllowCapture);

            input.VideoOutputQueueDepth = 2;
            Assert.Equal(
                CameraPipelineHealthSkipReason.VideoOutputQueueFull,
                CameraPipelineHealthPolicy.Evaluate(input).SkipReason);

            input.Mode = CameraPipelineHealthMode.Aggressive;
            Assert.True(CameraPipelineHealthPolicy.Evaluate(input).AllowCapture);

            input.VideoOutputQueueDepth = 4;
            Assert.Equal(
                CameraPipelineHealthSkipReason.VideoOutputQueueFull,
                CameraPipelineHealthPolicy.Evaluate(input).SkipReason);
        }

        [Fact]
        public void BalancedModeAvoidsSingleItemQueuePressureOscillationWhenQueueHasHeadroom()
        {
            var input = new CameraPipelineHealthInput
            {
                Mode = CameraPipelineHealthMode.Balanced,
                PendingReadbacks = 0,
                MaxPendingReadbacks = 2,
                EncodeQueueDepth = 1,
                MaxEncodeQueueDepth = 4,
                CompletedQueueDepth = 0,
                MaxCompletedQueueDepth = 4,
                VideoOutputQueueDepth = 0,
                MaxVideoOutputQueueDepth = 4,
                Width = 640,
                Height = 480
            };

            Assert.True(CameraPipelineHealthPolicy.Evaluate(input).AllowCapture);

            input.EncodeQueueDepth = 2;
            Assert.Equal(
                CameraPipelineHealthSkipReason.EncodeQueueFull,
                CameraPipelineHealthPolicy.Evaluate(input).SkipReason);
        }

        [Fact]
        public void H264OutputQueuesExposePressureInsteadOfDroppingOldAccessUnits()
        {
            foreach (var relativePath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegVideoEncoderSidecarCore.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs"
                     })
            {
                var sidecarRoot = CSharpSyntaxTree.ParseText(Text(relativePath)).GetRoot();
                Assert.False(sidecarRoot.DescendantNodes().OfType<WhileStatementSyntax>()
                    .Any(w => SyntaxFactory.AreEquivalent(
                        w.Condition,
                        SyntaxFactory.ParseExpression("_outputCount >= _maxOutputQueue && _outputAccessUnits.TryDequeue(out _)"))));
                Assert.True(sidecarRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .Any(p => p.Identifier.ValueText == "OutputQueueDepth"));
                Assert.True(sidecarRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .Any(p => p.Identifier.ValueText == "MaxOutputQueue"));
            }

            var workersRoot = CSharpSyntaxTree.ParseText(
                Text("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegVideoEncoderSidecarCore.Workers.cs")).GetRoot();
            Assert.False(workersRoot.DescendantNodes().OfType<WhileStatementSyntax>()
                .Any(w => SyntaxFactory.AreEquivalent(
                    w.Condition,
                    SyntaxFactory.ParseExpression("_outputCount >= _maxOutputQueue && _outputAccessUnits.TryDequeue(out _)"))));
        }

        [Fact]
        public void FfmpegShutdownUsesOneSharedDeadlinePerCodec()
        {
            foreach (var relativePath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs"
                     })
            {
                var shellRoot = CSharpSyntaxTree.ParseText(Text(relativePath)).GetRoot();
                var shellInvocations = shellRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                Assert.True(shellInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Core.Stop()"))));
                Assert.True(shellInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Core.Dispose()"))));
            }

            var coreRoot = CSharpSyntaxTree.ParseText(
                Text("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegVideoEncoderSidecarCore.cs")).GetRoot();
            var invocations = coreRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            Assert.True(invocations.Any(c => SyntaxFactory.AreEquivalent(
                c,
                SyntaxFactory.ParseExpression("DateTime.UtcNow.AddMilliseconds(ShutdownTimeoutMs)"))));
            Assert.True(invocations.Any(c => SyntaxFactory.AreEquivalent(
                c,
                SyntaxFactory.ParseExpression("process.WaitForExit(RemainingMilliseconds(deadlineUtc))"))));
            Assert.True(invocations.Any(c => SyntaxFactory.AreEquivalent(
                c,
                SyntaxFactory.ParseExpression("task.Wait(RemainingMilliseconds(deadlineUtc))"))));
            Assert.False(invocations.Any(c => SyntaxFactory.AreEquivalent(
                c,
                SyntaxFactory.ParseExpression("task.Wait(ShutdownTimeoutMs)"))));
        }

        private static string Text(string relativePath)
            => Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(relativePath);
    }
}
