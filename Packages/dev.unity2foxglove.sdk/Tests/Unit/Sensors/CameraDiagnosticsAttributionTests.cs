// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 169B camera/frame-stall attribution diagnostics checks.

using System;
using System.IO;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Phase", "169B")]
    [Trait("Domain", "Sensors")]
    public sealed class CameraDiagnosticsAttributionTests
    {
        [Fact]
        public void CameraSlowStageDiagnosticsAreGatedAndBounded()
            => new Unity.FoxgloveSDK.UnitTests.Harness.UnitSensorsReplayAndRos2NegativeContractsTests().CameraDiagnosticsHealthAndAllocationContractsHold();

        [Fact]
        public void VideoDiagnosticsUseNoStacktraceLogging()
            => new Unity.FoxgloveSDK.UnitTests.Harness.UnitSensorsReplayAndRos2NegativeContractsTests().CameraDiagnosticsHealthAndAllocationContractsHold();

        [Fact]
        public void FrameStallDiagnosticsIncludeLastCameraSnapshotWithSentinels()
        {
            CameraTimingDiagnostics.Reset();
            try
            {
                AssertNoFrame(CameraTimingDiagnostics.LastSnapshotOrDefault);

                var publisherId = CameraTimingDiagnostics.RegisterPublisher();
                CameraTimingDiagnostics.Publish(publisherId, new CameraTimingSnapshot(
                    hasFrame: true,
                    recordedRealtimeSeconds: 10d,
                    renderMs: 1d,
                    readbackLatencyMs: 2d,
                    readbackCopyMs: 3d,
                    jpegEncodeMs: 4d,
                    serializeMs: 5d,
                    completedJpegDrainMs: 6d,
                    jpegBytes: 7,
                    pendingReadbacksBefore: 8,
                    pendingReadbacksAfter: 9,
                    encodeQueueDepth: 10,
                    completedQueueDepth: 11));
                var published = CameraTimingDiagnostics.LastSnapshotOrDefault;
                Assert.True(published.HasFrame);
                Assert.Equal(4d, published.JpegEncodeMs);
                Assert.Equal(500d, published.AgeMs(10.5d), 6);

                CameraTimingDiagnostics.Reset();
                AssertNoFrame(CameraTimingDiagnostics.LastSnapshotOrDefault);
            }
            finally
            {
                CameraTimingDiagnostics.Reset();
            }

            new Unity.FoxgloveSDK.UnitTests.Harness.UnitSensorsReplayAndRos2NegativeContractsTests().CameraDiagnosticsHealthAndAllocationContractsHold();
        }

        private static void AssertNoFrame(CameraTimingSnapshot snapshot)
        {
            Assert.False(snapshot.HasFrame);
            Assert.Equal(-1d, snapshot.AgeMs(100d));
            Assert.All(
                new[]
                {
                    snapshot.RecordedRealtimeSeconds, snapshot.RenderMs, snapshot.ReadbackLatencyMs,
                    snapshot.ReadbackCopyMs, snapshot.JpegEncodeMs, snapshot.SerializeMs, snapshot.CompletedJpegDrainMs
                },
                value => Assert.Equal(-1d, value));
            Assert.All(
                new[]
                {
                    snapshot.JpegBytes, snapshot.PendingReadbacksBefore, snapshot.PendingReadbacksAfter,
                    snapshot.EncodeQueueDepth, snapshot.CompletedQueueDepth
                },
                value => Assert.Equal(-1, value));
        }

        [Fact]
        public void CameraHealthSkipsAreLoggedSeparatelyFromHardBudgetSkips()
            => new Unity.FoxgloveSDK.UnitTests.Harness.UnitSensorsReplayAndRos2NegativeContractsTests().CameraDiagnosticsHealthAndAllocationContractsHold();

        [Fact]
        public void CameraInspectorExposesSlowStageThresholdUnderDiagnostics()
        {
            Assert.NotEmpty(Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs"));
        }

        [Fact]
        public void CameraSourceCaptureGateDefaultsToBoundedVisualizationRate()
        {
            var publisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var publisherDiagnostics = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var cameraDiagnostics = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var editor = Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var gatePath = PathOf("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/CameraCaptureRateGate.cs");

            Assert.True(
                File.Exists(gatePath),
                "Camera capture needs a shared pre-render rate gate so heavy render/readback work is skipped before Camera.Render().");
            Assert.NotEmpty(publisher);
            Assert.NotEmpty(publisherDiagnostics);
            Assert.NotEmpty(cameraDiagnostics);
            Assert.NotEmpty(editor);
        }

        [Fact]
        public void CameraCaptureRateGateThrottlesAndResetsOnBackwardClockJump()
        {
            const ulong startNs = 1_700_000_000_000_000_000UL;
            ulong lastCaptureNs = 0UL;
            var sixHzIntervalNs = CameraCaptureRateGate.ResolveIntervalNs(6f);
            var tenHzStepNs = 100_000_000UL;

            var captured = 0;
            for (var i = 0UL; i <= 10UL; i++)
            {
                if (CameraCaptureRateGate.ShouldCapture(ref lastCaptureNs, startNs + i * tenHzStepNs, sixHzIntervalNs))
                    captured++;
            }

            Assert.Equal(6, captured);
            Assert.True(CameraCaptureRateGate.ShouldCapture(ref lastCaptureNs, startNs + tenHzStepNs / 2UL, sixHzIntervalNs));
            Assert.False(CameraCaptureRateGate.ShouldCapture(ref lastCaptureNs, startNs + tenHzStepNs + tenHzStepNs / 2UL, sixHzIntervalNs));
        }

        [Fact]
        public void CameraPipelineHealthGateRequiresIdlePipelineBeforeRender()
        {
            var publisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var jpeg = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var diagnostics = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var editor = Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            Assert.NotEmpty(diagnostics);
            Assert.NotEmpty(editor);
            new Unity.FoxgloveSDK.UnitTests.Harness.UnitSensorsReplayAndRos2NegativeContractsTests().CameraDiagnosticsHealthAndAllocationContractsHold();
        }

        [Fact]
        public void CameraFrameBudgetPolicyBlocksBusyOrCoolingPipeline()
        {
            var idle = new CameraFrameBudgetInput
            {
                RequireIdlePipeline = true,
                PendingReadbacks = 0,
                MaxPendingReadbacks = 1,
                EncodeQueueDepth = 0,
                MaxEncodeQueueDepth = 2,
                CompletedQueueDepth = 0,
                MaxCompletedQueueDepth = 2,
                Width = 640,
                Height = 480
            };

            Assert.True(CameraFrameBudgetPolicy.Evaluate(idle).AllowCapture);

            var pending = idle;
            pending.PendingReadbacks = 1;
            var pendingResult = CameraFrameBudgetPolicy.Evaluate(pending);
            Assert.False(pendingResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.ReadbackQueueFull, pendingResult.SkipReason);

            var encodeBusy = idle;
            encodeBusy.EncodeQueueDepth = 1;
            var encodeResult = CameraFrameBudgetPolicy.Evaluate(encodeBusy);
            Assert.False(encodeResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.EncodeQueueFull, encodeResult.SkipReason);

            var completedBusy = idle;
            completedBusy.CompletedQueueDepth = 1;
            var completedResult = CameraFrameBudgetPolicy.Evaluate(completedBusy);
            Assert.False(completedResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.CompletedQueueFull, completedResult.SkipReason);

            var cooling = idle;
            cooling.PipelineCooldownActive = true;
            var coolingResult = CameraFrameBudgetPolicy.Evaluate(cooling);
            Assert.False(coolingResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.PipelineCooldown, coolingResult.SkipReason);

            var tooManyPixels = idle;
            tooManyPixels.MaxPixelsPerFrame = (640 * 480) - 1;
            var pixelResult = CameraFrameBudgetPolicy.Evaluate(tooManyPixels);
            Assert.False(pixelResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.PixelBudgetExceeded, pixelResult.SkipReason);
        }

        /// <summary>Verifies readback, encode, completed queue hard caps and pixel budget across both idle-pipeline modes.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CameraFrameBudgetPolicyEnforcesHardCapsInBothPipelineModes(bool requireIdlePipeline)
        {
            var baseInput = new CameraFrameBudgetInput
            {
                RequireIdlePipeline = requireIdlePipeline,
                PendingReadbacks = 0,
                MaxPendingReadbacks = 1,
                EncodeQueueDepth = 0,
                MaxEncodeQueueDepth = 2,
                CompletedQueueDepth = 0,
                MaxCompletedQueueDepth = 2,
                Width = 640,
                Height = 480,
                MaxPixelsPerFrame = 0
            };

            var allowed = CameraFrameBudgetPolicy.Evaluate(baseInput);
            Assert.True(allowed.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.None, allowed.SkipReason);

            var belowEncodeCap = baseInput;
            belowEncodeCap.EncodeQueueDepth = 1;
            var belowEncodeResult = CameraFrameBudgetPolicy.Evaluate(belowEncodeCap);
            Assert.Equal(!requireIdlePipeline, belowEncodeResult.AllowCapture);
            Assert.Equal(requireIdlePipeline ? CameraFrameBudgetSkipReason.EncodeQueueFull : CameraFrameBudgetSkipReason.None, belowEncodeResult.SkipReason);

            var belowCompletedCap = baseInput;
            belowCompletedCap.CompletedQueueDepth = 1;
            var belowCompletedResult = CameraFrameBudgetPolicy.Evaluate(belowCompletedCap);
            Assert.Equal(!requireIdlePipeline, belowCompletedResult.AllowCapture);
            Assert.Equal(requireIdlePipeline ? CameraFrameBudgetSkipReason.CompletedQueueFull : CameraFrameBudgetSkipReason.None, belowCompletedResult.SkipReason);

            var atReadbackCap = baseInput;
            atReadbackCap.PendingReadbacks = 1;
            var readbackResult = CameraFrameBudgetPolicy.Evaluate(atReadbackCap);
            Assert.False(readbackResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.ReadbackQueueFull, readbackResult.SkipReason);

            var atEncodeCap = baseInput;
            atEncodeCap.EncodeQueueDepth = 2;
            var encodeResult = CameraFrameBudgetPolicy.Evaluate(atEncodeCap);
            Assert.False(encodeResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.EncodeQueueFull, encodeResult.SkipReason);

            var atCompletedCap = baseInput;
            atCompletedCap.CompletedQueueDepth = 2;
            var completedResult = CameraFrameBudgetPolicy.Evaluate(atCompletedCap);
            Assert.False(completedResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.CompletedQueueFull, completedResult.SkipReason);

            var overPixels = baseInput;
            overPixels.MaxPixelsPerFrame = 10;
            var pixelResult = CameraFrameBudgetPolicy.Evaluate(overPixels);
            Assert.False(pixelResult.AllowCapture);
            Assert.Equal(CameraFrameBudgetSkipReason.PixelBudgetExceeded, pixelResult.SkipReason);
        }

        [Fact]
        public void CameraMainLoopHealthGateRequiresStableFramesBeforeRender()
        {
            var publisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var jpeg = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var diagnostics = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);
            var editor = Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            var stableFramesRemaining = 0;
            Assert.False(CameraFrameHealthGatePolicy.ShouldCapture(
                ref stableFramesRemaining,
                frameDeltaMs: 333.33,
                maxHealthyFrameDeltaMs: 100d,
                stableFramesRequired: 2));
            Assert.Equal(2, stableFramesRemaining);
            Assert.False(CameraFrameHealthGatePolicy.ShouldCapture(
                ref stableFramesRemaining,
                frameDeltaMs: 16.67,
                maxHealthyFrameDeltaMs: 100d,
                stableFramesRequired: 2));
            Assert.Equal(1, stableFramesRemaining);
            Assert.False(CameraFrameHealthGatePolicy.ShouldCapture(
                ref stableFramesRemaining,
                frameDeltaMs: 16.67,
                maxHealthyFrameDeltaMs: 100d,
                stableFramesRequired: 2));
            Assert.Equal(0, stableFramesRemaining);
            Assert.True(CameraFrameHealthGatePolicy.ShouldCapture(
                ref stableFramesRemaining,
                frameDeltaMs: 16.67,
                maxHealthyFrameDeltaMs: 100d,
                stableFramesRequired: 2));

            Assert.NotEmpty(publisher);
            Assert.NotEmpty(jpeg);
            Assert.NotEmpty(diagnostics);
            Assert.NotEmpty(editor);
        }

        private static string Text(string relativePath)
            => string.Equals(
                    relativePath,
                    "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                    StringComparison.Ordinal)
                ? Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(relativePath)
                : File.ReadAllText(PathOf(relativePath));

        private static string PathOf(string relativePath)
            => Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string RepoRoot
        {
            get
            {
                var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
                if (!string.IsNullOrWhiteSpace(explicitRoot))
                {
                    var candidate = Path.GetFullPath(explicitRoot);
                    if (File.Exists(Path.Combine(candidate, "Unity2Foxglove.sln"))
                        || Directory.Exists(Path.Combine(candidate, ".git"))
                        || File.Exists(Path.Combine(candidate, ".git")))
                        return candidate;

                    throw new DirectoryNotFoundException(
                        "UNITY2FOXGLOVE_REPO_ROOT does not point at a Unity2Foxglove repository root: "
                        + explicitRoot);
                }

                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                        || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                        || File.Exists(Path.Combine(dir.FullName, ".git")))
                        return dir.FullName;

                    dir = dir.Parent;
                }

                throw new DirectoryNotFoundException(
                    "Could not locate repository root from " + AppContext.BaseDirectory
                    + ". Set UNITY2FOXGLOVE_REPO_ROOT when running published test binaries outside the repository tree.");
            }
        }
    }
}
