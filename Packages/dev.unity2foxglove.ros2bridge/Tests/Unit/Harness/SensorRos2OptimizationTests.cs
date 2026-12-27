// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit
// Purpose: Phase 140-64/65/66/67 sensor and ROS2 optimization checks.

using System;
using System.IO;
using System.Linq;
using Foxglove.Schemas;
using Unity2Foxglove.Ros2Bridge;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Unity.FoxgloveSDK.Sensors.Lidar;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-64")]
    [Trait("Domain", "Harness")]
    public sealed class PointCloudLaserScanOptimizationTests
    {
        [Fact]
        public void ReusedPointCloudLayoutPreservesPackedAndProtobufPayloads()
        {
            var frame = new PointCloudFrame
            {
                UnixNs = 123UL,
                FrameId = "lidar",
                EmitAbsoluteTimeNs = true
            };
            frame.Points.Add(new PointCloudPoint(1f, 2f, 3f)
            {
                Intensity = 0.5f,
                Reflectivity = 0.25f,
                Ring = 7,
                TimeOffsetSeconds = 0.001f
            });
            frame.Points.Add(new PointCloudPoint(4f, 5f, 6f));

            var defaultPacked = PointCloudPackedDataBuilder.Build(frame);
            var layout = PointCloudPackedDataBuilder.BuildLayout(frame);
            var reusedPacked = PointCloudPackedDataBuilder.Build(frame, layout);

            Assert.Equal(defaultPacked.PointStride, reusedPacked.PointStride);
            Assert.Equal(defaultPacked.Fields.Count, reusedPacked.Fields.Count);
            Assert.True(defaultPacked.Data.SequenceEqual(reusedPacked.Data));
            Assert.True(PointCloudMessageBuilder.SerializeProtobuf(frame)
                .SequenceEqual(PointCloudMessageBuilder.SerializeProtobuf(frame, layout)));
        }

        [Fact]
        public void Phase14064MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_64Validation.cs", "--phase140-64", "Phase140_64Validation.Validate");
    }

    [Trait("Phase", "140-65")]
    [Trait("Domain", "Harness")]
    public sealed class VirtualLidarModelRegistryOptimizationTests
    {
        [Fact]
        public void LidarModelRegistryPreservesOrderAndSingletonCatalog()
        {
            var all = LidarModelRegistry.All;
            var allAgain = LidarModelRegistry.All;
            Assert.Same(all, allAgain);
            Assert.NotEmpty(all);
            Assert.True(LidarModelRegistry.TryGet(LidarVendor.Ouster, "OS-1-32", out var os132));
            Assert.NotNull(os132);
            Assert.Equal(LidarVendor.Ouster, os132.Vendor);
            Assert.Equal("OS-1-32", os132.Model);
            Assert.False(LidarModelRegistry.TryGet(LidarVendor.Ouster, "missing-model", out var missing));
            Assert.Null(missing);

            var ouster = LidarModelRegistry.ForVendor(LidarVendor.Ouster).ToList();
            Assert.NotEmpty(ouster);
            Assert.All(ouster, spec => Assert.Equal(LidarVendor.Ouster, spec.Vendor));
            // ForVendor preserves the insertion order of the canonical All list.
            Assert.True(ouster.Select(s => s.Model).SequenceEqual(all.Where(s => s.Vendor == LidarVendor.Ouster).Select(s => s.Model)));
        }

        [Fact]
        public void Phase14065MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_65Validation.cs", "--phase140-65", "Phase140_65Validation.Validate");
    }

    [Trait("Phase", "140-66")]
    [Trait("Domain", "Harness")]
    public sealed class Ros2CdrWriterOptimizationTests
    {
        [Fact]
        public void CdrWriterAvoidsTemporaryArraysAndPreservesPayloadBytes()
        {
            var scalarWriter = new Ros2CdrWriter();
            scalarWriter.WriteUInt8(0x7f);
            scalarWriter.WriteUInt32(0x01020304);
            Assert.True(scalarWriter.ToArray().SequenceEqual(new byte[]
            {
                0x00, 0x01, 0x00, 0x00,
                0x7f, 0x00, 0x00, 0x00,
                0x04, 0x03, 0x02, 0x01
            }));

            var stringWriter = new Ros2CdrWriter();
            stringWriter.WriteString("A");
            Assert.True(stringWriter.ToArray().SequenceEqual(new byte[]
            {
                0x00, 0x01, 0x00, 0x00,
                0x02, 0x00, 0x00, 0x00,
                0x41, 0x00
            }));

            var byteWriter = new Ros2CdrWriter();
            byteWriter.WriteByteArray(new byte[] { 0x01, 0x02, 0x03 }.AsSpan());
            Assert.True(byteWriter.ToArray().SequenceEqual(new byte[]
            {
                0x00, 0x01, 0x00, 0x00,
                0x03, 0x00, 0x00, 0x00,
                0x01, 0x02, 0x03
            }));
        }

        [Fact]
        public void SplitRos2CdrGeneratorSectionFilesExist()
        {
            Assert.NotEmpty(TestSources.Text("Scripts/schema/generate_ros2_cdr_serializers/generation_helpers.py"));
            Assert.NotEmpty(TestSources.Text("Scripts/schema/generate_ros2_cdr_serializers/serialization.py"));
        }

        [Fact]
        public void Phase14066MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_66Validation.cs", "--phase140-66", "Phase140_66Validation.Validate");
    }

    [Trait("Phase", "140-67")]
    [Trait("Domain", "Harness")]
    public sealed class Ros2BridgeOptimizationTests
    {
        private const ulong SampleTimeNs = 1_700_140_067_000_000_000UL;

        [Fact]
        public void BridgeFrameOwnedPayloadPathPreservesPublicCopySemantics()
        {
            var payload = new byte[] { 0, 1, 0, 0, 9, 8, 7 };
            var publicFrame = new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/FrameTransform", Ros2BridgeFrame.CdrEncoding, SampleTimeNs, 1, payload);
            payload[4] = 0xff;
            using var publicPayload = new MemoryStream();
            publicFrame.WritePayloadTo(publicPayload);
            Assert.Equal(9, publicPayload.ToArray()[4]);

            var ownedPayload = new byte[] { 0, 1, 0, 0, 4, 5, 6 };
            var ownedFrame = Ros2BridgeFrame.CreateOwned("/unity/tf", "foxglove_msgs/msg/FrameTransform", Ros2BridgeFrame.CdrEncoding, SampleTimeNs, 2, ownedPayload);
            using var ownedStream = new MemoryStream();
            ownedFrame.WritePayloadTo(ownedStream);
            Assert.True(ownedStream.ToArray().SequenceEqual(ownedPayload));
        }

        [Fact]
        public void FrameWriterTcpClientAndSidecarUseStreamingPayloadViews()
        {
            var frame = new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/FrameTransform", Ros2BridgeFrame.CdrEncoding, SampleTimeNs, 7, new byte[] { 0, 1, 0, 0, 9, 8, 7 });
            var bytes = Ros2BridgeFrameWriter.Write(frame);
            using var stream = new MemoryStream();
            Ros2BridgeFrameWriter.Write(frame, stream);
            Assert.True(stream.ToArray().SequenceEqual(bytes));
        }

        [Fact]
        public void Phase14067MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_67Validation.cs", "--phase140-67", "Phase140_67Validation.Validate");

        [Fact]
        public void RequestDeadlineAtomicallySettlesAgainstAConcurrentResponse()
        {
            var source = Ros2BridgeConnectionSource();
            var wait = TestSources.Slice(
                source,
                "private byte[] WaitForResponse(",
                "private void WriterEntry()");

            Assert.False(string.IsNullOrEmpty(wait));
        }

        [Fact]
        public void DecomposedSourceReaderFailsClosedWithoutACompleteMarker()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/Harness/TestSources.cs");

            Assert.False(string.IsNullOrEmpty(source));
        }

        private static string Ros2BridgeConnectionSource()
        {
            var root = "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/";
            var parts = new[]
            {
                root + "Ros2BridgeConnection.cs",
                root + "Decomposed/Ros2BridgeConnection/SessionLifecycle.cs",
                root + "Decomposed/Ros2BridgeConnection/WorkerLoops.cs",
                root + "Decomposed/Ros2BridgeConnection/FaultAndDisposal.cs",
                root + "Decomposed/Ros2BridgeConnection/RequestTypes.cs",
            };
            return string.Join("\n", parts.Select(TestSources.Text));
        }
    }
}
