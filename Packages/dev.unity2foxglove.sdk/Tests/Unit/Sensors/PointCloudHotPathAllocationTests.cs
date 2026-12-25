// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140E point-cloud hot-path allocation checks.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Phase", "140E")]
    [Trait("Domain", "Sensors")]
    public sealed partial class PointCloudHotPathAllocationTests
    {
        [Fact]
        public void DracoMsgPackFailureNeverPublishesProtobufFallback()
        {
            var msgPackCalls = 0;
            var protobufCalls = 0;

            Assert.False(DracoWebSocketPublicationPolicy.Publish(
                PublisherEffectiveEncoding.MsgPack,
                () =>
                {
                    msgPackCalls++;
                    return false;
                },
                () => protobufCalls++));
            Assert.Equal(1, msgPackCalls);
            Assert.Equal(0, protobufCalls);

            Assert.True(DracoWebSocketPublicationPolicy.Publish(
                PublisherEffectiveEncoding.Protobuf,
                () => { msgPackCalls++; return false; },
                () => protobufCalls++));
            Assert.Equal(1, msgPackCalls);
            Assert.Equal(1, protobufCalls);
        }

        [Fact]
        public void PointCloud2BuilderUsesOwnedArrayWithoutPooledFrameData()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");

            Assert.DoesNotContain("stream.ToArray()", source, StringComparison.Ordinal);
            Assert.DoesNotContain("ArrayPool<byte>.Shared.Rent", source, StringComparison.Ordinal);
        }

        [Fact]
        public void ProtobufCompositeDecodersParseNestedPayloadOnlyOnce()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunProtobufWire.cs");

            Assert.DoesNotContain("TryReadOptionalFloat(payload", source, StringComparison.Ordinal);
            Assert.Equal(4, CountOccurrences(source, "TryReadCompositeFields(payload"));
        }

        [Fact]
        public void PointCloud2BuilderWritesPackedBytesWithoutStreamWriters()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");

            Assert.DoesNotContain("new MemoryStream", source, StringComparison.Ordinal);
            Assert.DoesNotContain("new BinaryWriter", source, StringComparison.Ordinal);
            Assert.DoesNotContain("BitConverter.TryWriteBytes", source, StringComparison.Ordinal);
        }

        [Fact]
        public void PackedPointCloudWorkerPoolsDeskewScratchAndFinalFrameData()
        {
            var worker = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs");
            var compensator = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudMotionCompensator.cs");

            Assert.DoesNotContain("Dictionary<uint, Matrix4x4>", compensator, StringComparison.Ordinal);
            Assert.DoesNotContain("ArrayPool<byte>.Shared.Rent", worker, StringComparison.Ordinal);
        }

        [Fact]
        public void PackedPointCloudEventDispatchContinuesAfterASubscriberThrows()
        {
            var frame = new PackedPointCloudFrame(
                unixNs: 1UL,
                frameId: "lidar",
                height: 1U,
                width: 1U,
                fields: Array.Empty<PointCloudPackedField>(),
                pointStep: 1U,
                data: new byte[1],
                isDense: true);
            var laterSubscriberCalls = 0;
            Exception observedFailure = null;
            Action<PackedPointCloudFrame> subscribers = _ =>
                throw new InvalidOperationException("first subscriber failed");
            subscribers += observedFrame =>
            {
                Assert.Same(frame, observedFrame);
                laterSubscriberCalls++;
            };

            PointCloudFrameEventDispatcher.Invoke(
                subscribers,
                frame,
                failure => observedFailure = failure);

            Assert.Equal(1, laterSubscriberCalls);
            Assert.IsType<InvalidOperationException>(observedFailure);
        }

        [Fact]
        public void PointCloudEncodePipelineRejectsNonPositiveFailureWarningIntervals()
        {
            PointCloudEncodePipeline<PackedPointCloudRequest, PackedPointCloudResult> pipeline = null;
            try
            {
                var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
                    pipeline = new PointCloudEncodePipeline<PackedPointCloudRequest, PackedPointCloudResult>(
                        threadName: "point-cloud-interval-test",
                        completedCapacity: 1,
                        workerStopWaitMs: 0,
                        encode: _ => null,
                        isSuccess: result => result.Success,
                        failureMessage: result => result.Error,
                        formatFailureWarning: message => message,
                        publishCompleted: _ => { },
                        logWarning: _ => { },
                        logDropDiagnostic: _ => { },
                        replacedPendingWarning: "replaced",
                        queueFailureMessagePrefix: "queue: ",
                        droppedCompletedWarning: count => count.ToString(),
                        workerShutdownWarning: "shutdown",
                        failureWarningIntervalFrames: 0));

                Assert.Equal("failureWarningIntervalFrames", error.ParamName);
            }
            finally
            {
                pipeline?.Dispose();
            }
        }

        [Fact]
        public void PackedPointCloudWorkerRecordsRawPayloadBuildTimingWhenEnabled()
        {
            var points = VirtualLidarPointSnapshotPool.Rent(2);
            points[0] = new VirtualLidarPointData
            {
                X = 1f, Y = 2f, Z = 3f, IsValid = 1,
                HasAcquisitionFrame = 1, AcquisitionX = 4f, AcquisitionY = 5f, AcquisitionZ = 6f
            };
            points[1] = default;
            var request = new PackedPointCloudRequest(
                points,
                lidarPointCount: 2,
                unixNs: 1UL,
                frameId: "lidar",
                emitAbsoluteTimeNs: false,
                publishWebSocket: false,
                publishProvider: false,
                publishNativeFrame: true,
                webSocketEncoding: PublisherEffectiveEncoding.Protobuf,
                logPerformanceDiagnostics: true);
            PackedPointCloudResult result = null;

            try
            {
                result = PointCloudWorkerEncoders.EncodePackedPointCloudRequest(request);

                Assert.True(result.Success, result.Error);
                var frame = Assert.IsType<PackedPointCloudFrame>(result.NativeFrame);
                Assert.Equal(2U, frame.Width);
                Assert.False(frame.IsDense);
                Assert.Equal(1, frame.ValidCount);
                Assert.Equal(4f, BitConverter.ToSingle(frame.Data, 0));
                Assert.Equal(5f, BitConverter.ToSingle(frame.Data, 4));
                Assert.Equal(6f, BitConverter.ToSingle(frame.Data, 8));
                Assert.True(result.RawPackMs > 0d);
                Assert.True(
                    result.RawPayloadBuildMs > 0d,
                    "Enabled raw payload diagnostics must report a measured duration.");
            }
            finally
            {
                result?.RecycleResultPayloads();
                request.RecycleSourceSnapshot();
            }
        }

        [Fact]
        public void PointCloud2DeskewRateGateUsesSeparateDiagnosticCounter()
        {
            var motionPublisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            Assert.DoesNotContain("_diagnostics.RecordDrop(_logPerformanceDiagnostics);\n                return false;", motionPublisher, StringComparison.Ordinal);
        }

        [Fact]
        public void NativeDracoRateGateUsesSeparateDiagnosticCounter()
        {
            var dracoPublisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            Assert.DoesNotContain("_diagnostics.RecordDrop(_logPerformanceDiagnostics);\n                return false;", dracoPublisher, StringComparison.Ordinal);
        }

        [Fact]
        public void SpikeDracoSidecarIsObsoleteAndNotUsedByProductionPublishers()
        {
            var publishers = string.Concat(
                Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs"),
                Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs"),
                Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs"));

            Assert.DoesNotContain("DracoPointCloudEncoderSidecar", publishers, StringComparison.Ordinal);
        }

        [Fact]
        public void NativeDracoRateGateThrottlesTenHzInputAndResetsOnBackwardClockJump()
        {
            const ulong tenHzStepNs = 100_000_000UL;
            const ulong sixHzIntervalNs = 166_666_667UL;
            const ulong startNs = 1_700_000_000_000_000_000UL;
            var lastPublishNs = 0UL;
            var acceptedInputIndexes = new List<int>();

            for (var i = 0; i <= 10; i++)
            {
                var timestampNs = startNs + (ulong)i * tenHzStepNs;
                if (PointCloudPublishRateGate.ShouldPublish(ref lastPublishNs, timestampNs, sixHzIntervalNs))
                    acceptedInputIndexes.Add(i);
            }

            Assert.Equal(new[] { 0, 2, 4, 6, 8, 10 }, acceptedInputIndexes);

            var jumpedBackwardNs = startNs + tenHzStepNs / 2UL;
            Assert.True(PointCloudPublishRateGate.ShouldPublish(ref lastPublishNs, jumpedBackwardNs, sixHzIntervalNs));
            Assert.Equal(jumpedBackwardNs, lastPublishNs);
            Assert.False(PointCloudPublishRateGate.ShouldPublish(ref lastPublishNs, jumpedBackwardNs + tenHzStepNs, sixHzIntervalNs));
            Assert.True(PointCloudPublishRateGate.ShouldPublish(ref lastPublishNs, jumpedBackwardNs + 2UL * tenHzStepNs, sixHzIntervalNs));
        }

        [Fact]
        public void NativeDracoRateGateRejectsZeroInterval()
        {
            var lastPublishNs = 0UL;

            Assert.Throws<ArgumentOutOfRangeException>(
                () => PointCloudPublishRateGate.ShouldPublish(ref lastPublishNs, 1UL, 0UL));
        }

        private static readonly string RepoRoot = FindRepoRoot();

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }


    }
}
