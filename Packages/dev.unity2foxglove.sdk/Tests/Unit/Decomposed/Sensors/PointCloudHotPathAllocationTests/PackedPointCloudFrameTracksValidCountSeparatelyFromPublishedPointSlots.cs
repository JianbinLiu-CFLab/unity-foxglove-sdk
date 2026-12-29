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
        public void PackedPointCloudFrameTracksValidCountSeparatelyFromPublishedPointSlots()
        {
            var data = new byte[90];
            var fields = new[] { new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32) };

            var frame = new PackedPointCloudFrame(
                unixNs: 1UL,
                frameId: "lidar",
                height: 1U,
                width: 3U,
                fields: fields,
                pointStep: 30U,
                data: data,
                isDense: false,
                validCount: 2);

            Assert.Equal(3U, frame.Width);
            Assert.Equal(90U, frame.RowStep);
            Assert.Equal(2, frame.ValidCount);
            Assert.False(frame.IsDense);

            Assert.Throws<ArgumentException>(() => new PackedPointCloudFrame(
                1UL,
                "bad",
                height: 1U,
                width: 2U,
                fields: fields,
                pointStep: 30U,
                data: new byte[1],
                isDense: true));
        }

        [Fact]
        public void PointCloud2BuilderSkipsInvalidRaysInFullStridePacking()
        {
            var points = new[]
            {
                new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.001f, IsValid = 1 },
                new VirtualLidarPointData { X = 100f, Y = 200f, Z = 300f, Intensity = 9f, Reflectivity = 9f, Ring = 99, TimeOffsetSeconds = 9f, IsValid = 0 },
                new VirtualLidarPointData { X = 4f, Y = 5f, Z = 6f, Intensity = 0.75f, Reflectivity = 0.5f, Ring = 8, TimeOffsetSeconds = 0.002f, IsValid = 1 }
            };

            var packed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(points, emitAbsoluteTimeNs: true);

            Assert.Equal(30U, packed.PointStride);
            Assert.Equal(60, packed.Data.Length);
            Assert.Equal(8, packed.Fields.Count);
            using var reader = new BinaryReader(new MemoryStream(packed.Data));
            AssertPoint(reader, 1f, 2f, 3f, 0.5f, 0.25f, 7, 0.001f, 1_000_000U);
            AssertPoint(reader, 4f, 5f, 6f, 0.75f, 0.5f, 8, 0.002f, 2_000_000U);
        }

        [Fact]
        public void PointCloud2BuilderCanPackReferenceFrameWithZeroedTimeOffsets()
        {
            var points = new[]
            {
                new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, AcquisitionX = 9f, AcquisitionY = 9f, AcquisitionZ = 9f, HasAcquisitionFrame = 1, Intensity = 0.25f, Reflectivity = 0.5f, Ring = 7, TimeOffsetSeconds = 0.001f, IsValid = 1 },
                new VirtualLidarPointData { X = 4f, Y = 5f, Z = 6f, AcquisitionX = 8f, AcquisitionY = 8f, AcquisitionZ = 8f, HasAcquisitionFrame = 1, Intensity = 0.75f, Reflectivity = 0.125f, Ring = 8, TimeOffsetSeconds = 0.002f, IsValid = 1 }
            };

            var packed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(
                points,
                pointCount: points.Length,
                emitAbsoluteTimeNs: true,
                useAcquisitionFrameCoordinates: false,
                zeroTimeOffset: true);

            Assert.Equal(30U, packed.PointStride);
            Assert.Equal(60, packed.Data.Length);
            using var reader = new BinaryReader(new MemoryStream(packed.Data));
            AssertPoint(reader, 1f, 2f, 3f, 0.25f, 0.5f, 7, 0f, 0U);
            AssertPoint(reader, 4f, 5f, 6f, 0.75f, 0.125f, 8, 0f, 0U);
            Assert.Equal(packed.Data.Length, reader.BaseStream.Position);
        }

        [Fact]
        public void DracoEncoderUsesPooledXyzWithoutSizingOutputFromRentalLength()
            => Unity.FoxgloveSDK.UnitTests.Harness.UnitSensorsAndTerunNegativeContractsTests
                .EnforceDracoEncoderPooledXyzContract();

        private static void AssertPoint(
            BinaryReader reader,
            float x,
            float y,
            float z,
            float intensity,
            float reflectivity,
            ushort ring,
            float timeOffsetSeconds,
            uint absoluteTimeNs)
        {
            Assert.Equal(x, reader.ReadSingle());
            Assert.Equal(y, reader.ReadSingle());
            Assert.Equal(z, reader.ReadSingle());
            Assert.Equal(intensity, reader.ReadSingle());
            Assert.Equal(reflectivity, reader.ReadSingle());
            Assert.Equal(ring, reader.ReadUInt16());
            Assert.Equal(timeOffsetSeconds, reader.ReadSingle());
            Assert.Equal(absoluteTimeNs, reader.ReadUInt32());
        }

        private static void PopulateLidarPoints(VirtualLidarPointData[] points, int validModulo)
        {
            for (var i = 0; i < points.Length; i++)
            {
                var valid = i % validModulo != 0;
                points[i] = new VirtualLidarPointData
                {
                    X = i,
                    Y = i * 0.5f,
                    Z = i * 0.25f,
                    AcquisitionX = i,
                    AcquisitionY = i * 0.5f,
                    AcquisitionZ = i * 0.25f,
                    HasAcquisitionFrame = 1,
                    Intensity = 0.5f,
                    Reflectivity = 0.25f,
                    Ring = (ushort)(i % 128),
                    TimeOffsetSeconds = i * 0.000001f,
                    IsValid = valid ? (byte)1 : (byte)0
                };
            }
        }

        private static string Text(string relativePath)
            => File.ReadAllText(Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        private static int CountOccurrences(string source, string value)
            => string.IsNullOrEmpty(value) ? 0 : source.Split(new[] { value }, StringSplitOptions.None).Length - 1;



    }
}
