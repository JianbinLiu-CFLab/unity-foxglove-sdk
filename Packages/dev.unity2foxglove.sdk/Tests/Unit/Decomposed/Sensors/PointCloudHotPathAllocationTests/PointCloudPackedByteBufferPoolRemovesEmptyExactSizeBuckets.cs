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


public sealed partial class PointCloudHotPathAllocationTests
    {
        [Fact]
        public void PointCloudPackedByteBufferPoolRemovesEmptyExactSizeBuckets()
        {
            var packedBuilder = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");

            Assert.DoesNotContain(
                "emptySizeToRemove = pair.Key;\n                        evicted = true;",
                packedBuilder.Replace("\r\n", "\n", StringComparison.Ordinal));
        }

        [Fact]
        public void PointCloud2PreferredPooledBuffersCanEvictNoisyExactSizes()
        {
            PointCloudPackedByteBufferPool.ClearCachedBuffers();
            try
            {
                const int preferredLength = 983040;
                for (var i = 0; i < 80; i++)
                    PointCloudPackedByteBufferPool.Return(new byte[900000 + i]);

                PointCloudPackedByteBufferPool.Return(new byte[preferredLength], preferRetention: true);

                var rented = PointCloudPackedByteBufferPool.Rent(preferredLength, out var reused);

                Assert.True(reused);
                Assert.Equal(preferredLength, rented.Length);
            }
            finally
            {
                PointCloudPackedByteBufferPool.ClearCachedBuffers();
            }
        }

        [Fact]
        public void PackedPointCloudStableSourceWidthPoolConvergesAcrossVariableValidCounts()
        {
            PointCloudPackedByteBufferPool.ClearCachedBuffers();
            try
            {
                const int pointCount = 4096;
                const int expectedBytes = pointCount * 30;
                var points = new VirtualLidarPointData[pointCount];

                PopulateLidarPoints(points, validModulo: 2);
                var warmup = PackedPointCloudDataBuilder.BuildVirtualLidarFullStridePooled(
                    points,
                    pointCount,
                    emitAbsoluteTimeNs: true,
                    collectTimings: true,
                    out _,
                    useAcquisitionFrameCoordinates: true,
                    preserveSourcePointCount: true,
                    preferPooledBufferRetention: true);
                PointCloudPackedByteBufferPool.Return(warmup.Data, preferRetention: true);

                var reusedCount = 0;
                const int measuredRuns = 20;
                for (var run = 0; run < measuredRuns; run++)
                {
                    PopulateLidarPoints(points, validModulo: 2 + run % 5);
                    var packed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStridePooled(
                        points,
                        pointCount,
                        emitAbsoluteTimeNs: true,
                        collectTimings: true,
                        out var timings,
                        useAcquisitionFrameCoordinates: true,
                        preserveSourcePointCount: true,
                        preferPooledBufferRetention: true);

                    Assert.Equal(expectedBytes, timings.BufferLength);
                    Assert.Equal(pointCount, packed.PointCount);
                    Assert.InRange(packed.ValidPointCount, 1, pointCount - 1);
                    if (timings.BufferReused)
                        reusedCount++;

                    PointCloudPackedByteBufferPool.Return(packed.Data, preferRetention: true);
                }

                Assert.True(reusedCount >= 19, $"Expected stable-width raw buffers to reuse after warmup; reused {reusedCount}/{measuredRuns}.");
            }
            finally
            {
                PointCloudPackedByteBufferPool.ClearCachedBuffers();
            }
        }

        [Fact]
        public void PointCloud2BuilderUsesArraySpecializedVirtualLidarPackPath()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");

            Assert.DoesNotContain("Array.Resize(ref data, offset);", source, StringComparison.Ordinal);
        }

        [Fact]
        public void VirtualLidarNativeSnapshotsArePooledAcrossWorkerOwnershipPaths()
        {
            var scheduler = Text("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var lidar = Text("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");

            Assert.DoesNotContain("new VirtualLidarPointData[scanBuffers.EffectiveRayCount]", scheduler, StringComparison.Ordinal);
            Assert.DoesNotContain("new VirtualLidarPointData[_scanBuffers.EffectiveRayCount]", lidar, StringComparison.Ordinal);
        }

        [Fact]
        public void VirtualLidarFreezesOutputRepresentationUntilScanBoundary()
        {
            var lidar = Text("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            Assert.DoesNotContain(
                "Time.fixedDeltaTime,\n                    UseNativePointCloudSnapshotPath(),",
                lidar,
                StringComparison.Ordinal);
        }

        [Fact]
        public void NativeSnapshotFallbackPreservesEveryValidPointExactlyOnce()
        {
            var representation = new VirtualLidarScanRepresentation(
                useNativeSnapshot: true,
                requiresNativeAcquisitionFrame: false);
            var frame = new PointCloudFrame();
            var snapshot = new[]
            {
                new VirtualLidarPointData
                {
                    X = 1f,
                    Y = 2f,
                    Z = 3f,
                    Intensity = 4f,
                    Reflectivity = 5f,
                    TimeOffsetSeconds = 0.01f,
                    Ring = 6,
                    IsValid = 1
                },
                new VirtualLidarPointData { X = 99f, IsValid = 0 },
                new VirtualLidarPointData
                {
                    X = 7f,
                    Y = 8f,
                    Z = 9f,
                    Intensity = 10f,
                    Reflectivity = 11f,
                    TimeOffsetSeconds = 0.02f,
                    Ring = 12,
                    IsValid = 1
                }
            };

            var appended = representation.AppendValidSnapshotPoints(frame, snapshot, snapshot.Length);

            Assert.True(representation.UseNativeSnapshot);
            Assert.False(representation.RequiresNativeAcquisitionFrame);
            Assert.Equal(2, appended);
            Assert.Equal(2, frame.Points.Count);
            Assert.Equal(1f, frame.Points[0].X);
            Assert.Equal(6, frame.Points[0].Ring);
            Assert.Equal(7f, frame.Points[1].X);
            Assert.Equal(12, frame.Points[1].Ring);
        }

        [Fact]
        public void PointCloudEncodeWorkerStaysWarmAcrossIdleScanBoundaries()
        {
            var backgroundPipeline = Text("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/BackgroundEncodePipeline.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            Assert.DoesNotContain("if (request == null)\n                        {\n                            _worker.MarkStoppedIfCurrentLocked(workerGeneration);\n                            return;\n                        }", backgroundPipeline, StringComparison.Ordinal);
        }

        [Fact]
        public void PointCloudBackpressureDropsUseDiagnosticLogInsteadOfWarningStackTraces()
        {
            var pointCloudPipeline = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            var publisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs")
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            Assert.DoesNotContain("_logWarning(_replacedPendingWarning);", pointCloudPipeline, StringComparison.Ordinal);
            Assert.DoesNotContain("_logWarning(_droppedCompletedWarning(droppedCompletedResults));", pointCloudPipeline, StringComparison.Ordinal);
            Assert.DoesNotContain("Debug.LogWarning,\n                    Debug.Log,\n                    \"[Foxglove] PackedPointCloud native request replaced", publisher, StringComparison.Ordinal);
        }

        [Fact]
        public void PointCloud2BuilderPacksOnlyValidPointsIntoExactSizedData()
        {
            var points = new[]
            {
                new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, Intensity = 0.25f, Reflectivity = 0.5f, Ring = 7, TimeOffsetSeconds = 0.001f, IsValid = 1 },
                new VirtualLidarPointData { X = 99f, Y = 99f, Z = 99f, IsValid = 0 },
                new VirtualLidarPointData { X = 4f, Y = 5f, Z = 6f, Intensity = 0.75f, Reflectivity = 0.125f, Ring = 8, TimeOffsetSeconds = 0.002f, IsValid = 1 }
            };

            var packed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(points, emitAbsoluteTimeNs: true);

            Assert.Equal(30U, packed.PointStride);
            Assert.Equal(60, packed.Data.Length);
            using var reader = new BinaryReader(new MemoryStream(packed.Data));
            AssertPoint(reader, 1f, 2f, 3f, 0.25f, 0.5f, 7, 0.001f, 1_000_000U);
            AssertPoint(reader, 4f, 5f, 6f, 0.75f, 0.125f, 8, 0.002f, 2_000_000U);
            Assert.Equal(packed.Data.Length, reader.BaseStream.Position);
        }

        [Fact]
        public void PointCloud2BuilderCanPreserveSourceWidthWithInvalidNanRows()
        {
            var points = new[]
            {
                new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, Intensity = 0.25f, Reflectivity = 0.5f, Ring = 7, TimeOffsetSeconds = 0.001f, IsValid = 1 },
                new VirtualLidarPointData { X = 99f, Y = 99f, Z = 99f, IsValid = 0 },
                new VirtualLidarPointData { X = 4f, Y = 5f, Z = 6f, Intensity = 0.75f, Reflectivity = 0.125f, Ring = 8, TimeOffsetSeconds = 0.002f, IsValid = 1 }
            };

            var packed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(
                points,
                pointCount: points.Length,
                emitAbsoluteTimeNs: true,
                preserveSourcePointCount: true);

            Assert.Equal(30U, packed.PointStride);
            Assert.Equal(90, packed.Data.Length);
            Assert.Equal(3, packed.PointCount);
            Assert.Equal(2, packed.ValidPointCount);
            using var reader = new BinaryReader(new MemoryStream(packed.Data));
            AssertPoint(reader, 1f, 2f, 3f, 0.25f, 0.5f, 7, 0.001f, 1_000_000U);
            Assert.True(float.IsNaN(reader.ReadSingle()));
            Assert.True(float.IsNaN(reader.ReadSingle()));
            Assert.True(float.IsNaN(reader.ReadSingle()));
            Assert.Equal(0f, reader.ReadSingle());
            Assert.Equal(0f, reader.ReadSingle());
            Assert.Equal((ushort)0, reader.ReadUInt16());
            Assert.Equal(0f, reader.ReadSingle());
            Assert.Equal(0U, reader.ReadUInt32());
            AssertPoint(reader, 4f, 5f, 6f, 0.75f, 0.125f, 8, 0.002f, 2_000_000U);
            Assert.Equal(packed.Data.Length, reader.BaseStream.Position);
        }




    }
}
