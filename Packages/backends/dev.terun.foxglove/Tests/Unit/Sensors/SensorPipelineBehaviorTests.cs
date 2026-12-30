// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Runtime behavior tests for LiDAR scan layout, packed point-cloud builders, camera diagnostics, and encode pipelines.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Foxglove.Schemas.Video;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Sensors.Lidar;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class SensorPipelineBehaviorTests
    {
        [Fact]
        public void VirtualLidarScanLayoutHandlesNullPatternWithEmptyArrays()
        {
            var layout = VirtualLidarScanLayout.Build(null, maxRaysPerScan: 128);
            Assert.Equal(0, layout.RawRayCount);
            Assert.Equal(0, layout.EffectiveRayCount);
            Assert.Equal(0, layout.ScanColumnCount);
            Assert.NotNull(layout.RayColumns);
            Assert.Empty(layout.RayColumns);
            Assert.NotNull(layout.ColumnRays);
            Assert.Empty(layout.ColumnRays);
        }

        [Fact]
        public void PointCloudPackedDataBuildersConvertTimeOffsetsAndPackValidPoints()
        {
            Assert.Equal(0U, PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(-0.1f));
            Assert.Equal(0U, PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(float.NaN));
            Assert.Equal(1_500_000U, PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(0.0015f));

            var frame = new PointCloudFrame { UnixNs = 100UL, FrameId = "map" };
            frame.Points.Add(new PointCloudPoint(1f, 3f, 5f) { Intensity = 0.5f });
            frame.Points.Add(new PointCloudPoint(2f, 4f, 6f) { Intensity = 0.75f });
            var built = PointCloudPackedDataBuilder.Build(frame);
            Assert.Equal(2, built.PointCount);
            Assert.Equal(16U, built.PointStride);
            Assert.Equal(32, built.Data.Length);

            var lidarPoints = new[]
            {
                new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, Intensity = 0.5f, Ring = 1, IsValid = 1 },
                new VirtualLidarPointData { X = 9f, Y = 9f, Z = 9f, IsValid = 0 },
                new VirtualLidarPointData { X = 4f, Y = 5f, Z = 6f, Intensity = 0.25f, Ring = 2, IsValid = 1 }
            };
            var fullStride = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(
                lidarPoints,
                pointCount: lidarPoints.Length,
                emitAbsoluteTimeNs: false);
            Assert.Equal(2, fullStride.PointCount);
            Assert.Equal(26U, fullStride.PointStride);
            Assert.Equal(52, fullStride.Data.Length);
        }

        [Fact]
        public void CameraReadbackTimingTracksSteadyStateWithoutHeapAllocations()
        {
            var timing = new CameraReadbackTiming();
            var start = Stopwatch.GetTimestamp() - Stopwatch.Frequency / 10;
            timing.Remember(1UL, start);
            Assert.True(timing.TakeLatencyMs(1UL) >= 0d);

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 2UL; i < 66UL; i++)
            {
                timing.Remember(i, start);
                _ = timing.TakeLatencyMs(i);
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        [Fact]
        public void CameraPublishDiagnosticsFormatsVideoDiagnosticLine()
        {
            var diag = new CameraPublishDiagnostics();
            diag.RecordVideoSubmitMs(1.25);
            diag.RecordVideoDrainMs(0.75);
            diag.RecordVideoFrameSubmitted();
            diag.RecordVideoAccessUnitPublished(512);
            Assert.True(diag.RecordVideoDimensionMismatchDrop("640x480!=320x240", warnOnce: true));
            Assert.False(diag.RecordVideoDimensionMismatchDrop("640x480!=320x240", warnOnce: true));

            diag.LogVideoIfNeeded(
                enabled: true,
                nowSeconds: 1.0,
                intervalSeconds: 1.0,
                modeDisplayName: "H264",
                width: 640,
                height: 480,
                pendingReadbacks: 1,
                out var message);

            Assert.NotNull(message);
            Assert.Contains("[Foxglove][VideoDiag]", message, StringComparison.Ordinal);
            Assert.Contains("dimensionMismatch=2", message, StringComparison.Ordinal);
            Assert.Contains("videoSubmitMs=", message, StringComparison.Ordinal);
            Assert.Contains("videoDrainMs=", message, StringComparison.Ordinal);
        }

        [Fact]
        public void PointCloudEncodePipelineRoutesQosDropsToDropDiagnosticNotWarning()
        {
            using var gate = new ManualResetEventSlim(false);
            using var enteredEncode = new ManualResetEventSlim(false);
            var warnings = new List<string>();
            var dropDiagnostics = new List<string>();
            var pendingDrops = 0;

            using var pipeline = new PointCloudEncodePipeline<StubRequest, StubResult>(
                threadName: "test-pc-drop-routing",
                completedCapacity: 1,
                workerStopWaitMs: 1000,
                encode: req =>
                {
                    enteredEncode.Set();
                    gate.Wait(TimeSpan.FromSeconds(5));
                    return new StubResult { Request = req, Ok = true };
                },
                isSuccess: r => r.Ok,
                failureMessage: _ => "failed",
                formatFailureWarning: msg => msg,
                publishCompleted: _ => { },
                logWarning: warnings.Add,
                logDropDiagnostic: dropDiagnostics.Add,
                replacedPendingWarning: "pending-replaced",
                queueFailureMessagePrefix: "queue-fail: ",
                droppedCompletedWarning: count => "dropped-completed:" + count,
                workerShutdownWarning: "shutdown-timeout",
                failureWarningIntervalFrames: 1);

            pipeline.Queue(new StubRequest(), logQosDrops: true, () => pendingDrops++);
            Assert.True(enteredEncode.Wait(TimeSpan.FromSeconds(5)));

            pipeline.Queue(new StubRequest(), logQosDrops: true, () => pendingDrops++);
            pipeline.Queue(new StubRequest(), logQosDrops: true, () => pendingDrops++);
            gate.Set();

            Assert.Equal(1, pendingDrops);
            Assert.Contains("pending-replaced", dropDiagnostics);
            Assert.DoesNotContain("pending-replaced", warnings);
            pipeline.Stop(clearCompleted: true);
        }

        [Fact]
        public void MediaFoundationSidecarDefaultsOutputQueueCapacityToFour()
        {
            using var sidecar = new MediaFoundationH264EncoderSidecar();
            Assert.Equal(4, sidecar.MaxOutputQueue);
            Assert.False(sidecar.IsRunning);
        }

        private sealed class StubRequest : IPointCloudWorkerRequest
        {
            public int Generation { get; set; }
            public void RecycleSourceSnapshot() { }
        }

        private sealed class StubResult : IPointCloudWorkerResult<StubRequest>
        {
            public StubRequest Request { get; set; }
            public bool Ok { get; set; }
            public void RecycleResultPayloads() { }
        }
    }
}
