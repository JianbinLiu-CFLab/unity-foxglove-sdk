// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Genuine runtime behavior tests closing Plan 230-P2 Draco protocol, video options, and replay context coverage gaps.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Foxglove.Schemas;
using Foxglove.Schemas.Video;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class DracoSidecarAndCompressedCloudBehaviorTests
    {
        [Fact]
        public void CompressedPointCloudBuilderTargetsDracoFormatAndCopiesPayload()
        {
            var frame = new PointCloudFrame
            {
                UnixNs = 1_700_000_123_456_789_012UL,
                FrameId = "lidar_link"
            };
            frame.Points.Add(new PointCloudPoint(1f, 2f, 3f));
            var payload = new byte[] { 0x44, 0x52, 0x41, 0x43, 0x4F };

            var proto = CompressedPointCloudMessageBuilder.CreateProtobuf(frame, payload);
            payload[0] = 0x00;

            Assert.Equal("draco", CompressedPointCloudMessageBuilder.DracoFormat);
            Assert.Equal(1_700_000_123L, proto.Timestamp.Seconds);
            Assert.Equal(456_789_012, proto.Timestamp.Nanos);
            Assert.Equal("draco", proto.Format);
            Assert.Equal("lidar_link", proto.FrameId);
            Assert.NotNull(proto.Pose);
            Assert.Equal(0.0, proto.Pose.Position.X);
            Assert.Equal(0.0, proto.Pose.Position.Y);
            Assert.Equal(0.0, proto.Pose.Position.Z);
            Assert.Equal(0.0, proto.Pose.Orientation.X);
            Assert.Equal(0.0, proto.Pose.Orientation.Y);
            Assert.Equal(0.0, proto.Pose.Orientation.Z);
            Assert.Equal(1.0, proto.Pose.Orientation.W);
            Assert.Equal(new byte[] { 0x44, 0x52, 0x41, 0x43, 0x4F }, proto.Data.ToByteArray());

            var serialized = CompressedPointCloudMessageBuilder.SerializeProtobuf(frame, new byte[] { 0x01, 0x02, 0x03 });
            var parsed = Foxglove.CompressedPointCloud.Parser.ParseFrom(serialized);
            Assert.Equal(1_700_000_123L, parsed.Timestamp.Seconds);
            Assert.Equal(456_789_012, parsed.Timestamp.Nanos);
            Assert.Equal("lidar_link", parsed.FrameId);
            Assert.Equal("draco", parsed.Format);
            Assert.Equal(0.0, parsed.Pose.Position.X);
            Assert.Equal(1.0, parsed.Pose.Orientation.W);
            Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, parsed.Data.ToByteArray());
        }

        [Fact]
        public void DracoHelperProtocolEncodesPointCountAndXyzFloat32Layout()
        {
            var frame = new PointCloudFrame { FrameId = "lidar" };
            frame.Points.Add(new PointCloudPoint(1.5f, -2.25f, 3.75f));
            frame.Points.Add(new PointCloudPoint(4.0f, 5.5f, -6.125f));

            var bytes = DracoPointCloudHelperProtocol.BuildXyzFramePayload(frame);

            Assert.Equal(4 + (2 * 12), bytes.Length);
            Assert.Equal(2u, BitConverter.ToUInt32(bytes, 0));
            Assert.Equal(1.5f, BitConverter.ToSingle(bytes, 4));
            Assert.Equal(-2.25f, BitConverter.ToSingle(bytes, 8));
            Assert.Equal(3.75f, BitConverter.ToSingle(bytes, 12));
            Assert.Equal(4.0f, BitConverter.ToSingle(bytes, 16));
            Assert.Equal(5.5f, BitConverter.ToSingle(bytes, 20));
            Assert.Equal(-6.125f, BitConverter.ToSingle(bytes, 24));
        }

        [Fact]
        public void DracoSidecarLengthReaderDecodesLittleEndianHeaders()
        {
            var readMethod = typeof(DracoPointCloudEncoderSidecar).GetMethod(
                "ReadLittleEndianLength",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(readMethod);

            var maxField = typeof(DracoPointCloudEncoderSidecar).GetField(
                "MaxPayloadBytes",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(maxField);
            var maxPayloadBytes = (int)maxField.GetRawConstantValue();
            Assert.Equal(64 * 1024 * 1024, maxPayloadBytes);

            // Execute production little-endian wire-header decoder across boundary values without allocating payload buffers.
            foreach (var testCase in new[]
            {
                (raw: BitConverter.GetBytes(0), expectedLength: 0),
                (raw: BitConverter.GetBytes(1234), expectedLength: 1234),
                (raw: BitConverter.GetBytes(maxPayloadBytes), expectedLength: maxPayloadBytes),
                (raw: BitConverter.GetBytes(maxPayloadBytes + 1), expectedLength: maxPayloadBytes + 1),
                (raw: BitConverter.GetBytes(uint.MaxValue), expectedLength: unchecked((int)uint.MaxValue)),
            })
            {
                using var stream = new MemoryStream(testCase.raw);
                var args = new object[] { stream, DateTime.UtcNow.AddSeconds(2), null };
                var result = readMethod.Invoke(null, args);
                var success = (bool)result.GetType().GetProperty("Success").GetValue(result);
                var length = (int)result.GetType().GetProperty("Length").GetValue(result);
                Assert.True(success);
                Assert.Equal(testCase.expectedLength, length);
            }

            using (var truncatedStream = new MemoryStream(new byte[] { 0x01, 0x02 }))
            {
                var args = new object[] { truncatedStream, DateTime.UtcNow.AddSeconds(2), null };
                var result = readMethod.Invoke(null, args);
                var success = (bool)result.GetType().GetProperty("Success").GetValue(result);
                Assert.False(success);
            }

            using var sidecar = new DracoPointCloudEncoderSidecar();
            Assert.False(sidecar.TryEncode(null, 500, out var outPayload));
            Assert.Null(outPayload);
            Assert.False(string.IsNullOrWhiteSpace(sidecar.LastError));
        }

        [Fact]
        public void CameraVideoSidecarOptionsFactoryCreatesH264OptionsWithClampedBounds()
        {
            var options = CameraVideoSidecarOptionsFactory.CreateH264Options(
                ffmpegPath: null,
                width: 0,
                height: -4,
                frameRate: 0,
                bitrateKbps: -10,
                keyframeInterval: 0,
                maxInputQueue: 0,
                maxOutputQueue: 0);

            Assert.IsType<FfmpegH264EncoderOptions>(options);
            Assert.Equal(string.Empty, options.FfmpegPath);
            Assert.Equal(1, options.Width);
            Assert.Equal(1, options.Height);
            Assert.Equal(1, options.FrameRate);
            Assert.Equal(1, options.BitrateKbps);
            Assert.Equal(1, options.KeyframeInterval);
            Assert.Equal(1, options.MaxInputQueue);
            Assert.Equal(1, options.MaxOutputQueue);
        }

        [Fact]
        public void ReplayContextCarriesSessionIdDistinctFromStartTime()
        {
            var payload = new byte[] { 1, 2, 3 };
            var first = new ReplayMessageContext(1, "/a", "json", "s", "jsonschema", 1000UL, 500UL, payload, replaySessionId: 11UL);
            var second = new ReplayMessageContext(1, "/a", "json", "s", "jsonschema", 1000UL, 500UL, payload, replaySessionId: 12UL);

            Assert.Equal(11UL, first.ReplaySessionId);
            Assert.Equal(12UL, second.ReplaySessionId);
            Assert.NotEqual(first.ReplaySessionId, second.ReplaySessionId);

            var batch = new ReplayBatchContext(1000UL, 500UL, 2, "tick", replaySessionId: 12UL);
            Assert.Equal(12UL, batch.ReplaySessionId);
            Assert.Equal(2, batch.MessageCount);
        }

        /// <summary>PointCloudQoS computes packed strides, enforces byte/point budgets, and performs uniform and voxel sampling.</summary>
        [Fact]
        public void PointCloudQoSStrideBudgetUniformAndVoxelSamplingHold()
        {
            var xyz = new PointCloudFrame();
            xyz.Points.Add(new PointCloudPoint(1, 2, 3));
            Assert.Equal(12, PointCloudQoS.ComputePackedStride(xyz));

            var optional = new PointCloudFrame();
            optional.Points.Add(new PointCloudPoint(1, 2, 3) { Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.001f });
            Assert.Equal(26, PointCloudQoS.ComputePackedStride(optional));

            var mixed = new PointCloudFrame();
            mixed.Points.Add(new PointCloudPoint(1, 2, 3));
            mixed.Points.Add(new PointCloudPoint(4, 5, 6) { Ring = 2 });
            Assert.Equal(14, PointCloudQoS.ComputePackedStride(mixed));

            var absTime = new PointCloudFrame { EmitAbsoluteTimeNs = true };
            absTime.Points.Add(new PointCloudPoint(1, 2, 3) { TimeOffsetSeconds = 0.001f });
            Assert.Equal(PointCloudPackedDataBuilder.BuildLayout(absTime).Stride, (uint)PointCloudQoS.ComputePackedStride(absTime));

            Assert.Equal(1000, PointCloudQoS.ComputeEffectivePointBudget(1000, 4096, 0, 12));
            Assert.Equal(4096, PointCloudQoS.ComputeEffectivePointBudget(5000, 4096, 0, 12));
            Assert.Equal(100, PointCloudQoS.ComputeEffectivePointBudget(5000, 4096, 1200, 12));
            Assert.Equal(50, PointCloudQoS.ComputeEffectivePointBudget(5000, 50, 1200, 12));
            Assert.Equal(0, PointCloudQoS.ComputeEffectivePointBudget(10, 4096, 11, 12));

            Assert.Equal(new[] { 0, 3, 6, 9 }, PointCloudQoS.BuildUniformSampleIndices(10, 4));
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, PointCloudQoS.BuildUniformSampleIndices(5, 5));
            Assert.Equal(new[] { 0 }, PointCloudQoS.BuildUniformSampleIndices(5, 1));
            Assert.Empty(PointCloudQoS.BuildUniformSampleIndices(0, 4));

            Assert.Equal(2, (int)PointCloudSamplingMode.VoxelGrid);
            var voxelFrame = new PointCloudFrame();
            voxelFrame.Points.Add(new PointCloudPoint(0.01f, 0.01f, 0.01f) { Intensity = 0.75f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.001f });
            voxelFrame.Points.Add(new PointCloudPoint(0.09f, 0.09f, 0.09f) { Intensity = 0.1f, Ring = 8 });
            voxelFrame.Points.Add(new PointCloudPoint(0.11f, 0.01f, 0.01f));
            var indices = PointCloudQoS.BuildVoxelSampleIndices(voxelFrame, 0.1f);
            Assert.Equal(new[] { 0, 2 }, indices);
            Assert.Equal(0.75f, voxelFrame.Points[indices[0]].Intensity);

            var negative = new PointCloudFrame();
            negative.Points.Add(new PointCloudPoint(-0.01f, 0f, 0f));
            negative.Points.Add(new PointCloudPoint(0f, 0f, 0f));
            Assert.Equal(new[] { 0, 1 }, PointCloudQoS.BuildVoxelSampleIndices(negative, 0.1f));
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, PointCloudQoS.BuildVoxelSampleIndices(
                new PointCloudFrame { Points = { new PointCloudPoint(0, 0, 0), new PointCloudPoint(1, 0, 0), new PointCloudPoint(2, 0, 0), new PointCloudPoint(3, 0, 0), new PointCloudPoint(4, 0, 0) } },
                0f));
        }

        /// <summary>Draco input budget, LaserScan guards, PointCloud output mode profile, and bundled plugin hygiene hold.</summary>
        [Fact]
        public void DracoInputBudgetLaserScanBuildersAndOutputModeFailClosedHold()
        {
            Assert.Equal(PointCloudPackedDataBuilder.MaxPackedDataBytes, DracoPointCloudNativeEncoder.MaxInputBytes);
            Assert.Equal(12, DracoPointCloudNativeEncoder.XyzBytesPerPoint);
            Assert.Equal(PointCloudPackedDataBuilder.MaxPackedDataBytes / 12, DracoPointCloudNativeEncoder.MaxInputPoints);
            Assert.True(DracoPointCloudNativeEncoder.ValidateInputBudget(1, out var okError) && string.IsNullOrEmpty(okError));
            var oversized = DracoPointCloudNativeEncoder.MaxInputPoints + 1;
            Assert.False(DracoPointCloudNativeEncoder.ValidateInputBudget(oversized, out var badError));
            Assert.Contains(PointCloudPackedDataBuilder.MaxPackedDataBytes.ToString(), badError, StringComparison.Ordinal);
            Assert.Contains(((long)oversized * 12).ToString(), badError, StringComparison.Ordinal);

            Assert.Throws<ArgumentNullException>(() => LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, null));
            Assert.Throws<ArgumentNullException>(() => LaserScanMessageBuilder.SerializeProtobuf(1UL, "laser", 0.0, 1.0, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => LaserScanMessageBuilder.CreateJson(1UL, "laser", double.NaN, 1.0, new[] { 1.0 }));
            Assert.Empty(LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, new[] { 1.0 }, null).Intensities);
            Assert.Single(LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 0.0, new[] { 1.0 }).Ranges);

            Assert.Equal(0, (int)PointCloudOutputMode.Raw);
            Assert.Equal(1, (int)PointCloudOutputMode.Draco);
            Assert.Throws<ArgumentOutOfRangeException>(() => PointCloudOutputProfile.ForMode((PointCloudOutputMode)999));

            var plugin = Path.Combine(TestSources.RepoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Plugins/Windows/x86_64/Unity2FoxgloveDracoNative.dll");
            Assert.True(File.Exists(plugin) && new FileInfo(plugin).Length > 0);
            Assert.True(File.Exists(plugin + ".meta"));

            var forbiddenBin = new[] { ".dll", ".exe", ".lib", ".a", ".so", ".dylib" };
            var forbiddenSrc = new[] { ".h", ".hpp", ".cc", ".cpp", ".c" };
            var packagesRoot = Path.Combine(TestSources.RepoRoot, "Packages");
            var sdkSegment = Path.DirectorySeparatorChar + "dev.terun.foxglove" + Path.DirectorySeparatorChar;
            var assetsRoot = Path.Combine(TestSources.RepoRoot, "Unity2Foxglove", "Assets");
            foreach (var root in new[] { packagesRoot, assetsRoot })
            {
                if (!Directory.Exists(root)) continue;
                var checkSrc = root == assetsRoot;
                var offenders = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    .Where(p => Path.GetFileName(p).IndexOf("draco", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Where(p => !p.EndsWith(Path.Combine("Runtime", "Plugins", "Windows", "x86_64", "Unity2FoxgloveDracoNative.dll"), StringComparison.OrdinalIgnoreCase))
                    .Where(p => forbiddenBin.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)
                                || ((checkSrc || p.Contains(sdkSegment, StringComparison.OrdinalIgnoreCase))
                                    && forbiddenSrc.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)))
                    .ToArray();
                Assert.Empty(offenders);
            }
        }

        /// <summary>Draco null/metadata-only rejections, LaserScan list ownership, QoS absolute-time preservation, and packed stride compaction hold.</summary>
        [Fact]
        public void DracoNullAndMetadataOnlyRejectionsLaserScanCopyAndQoSAbsoluteTimeHold()
        {
            Assert.False(DracoPointCloudNativeEncoder.TryEncode(null, out var nullPayload, out var nullErr));
            Assert.Null(nullPayload);
            Assert.False(string.IsNullOrWhiteSpace(nullErr));

            var metadataOnly = new PointCloudFrame { FrameId = "os_lidar", ValidCount = 123 };
            Assert.Equal(123, metadataOnly.GetPointCount());
            Assert.False(DracoPointCloudNativeEncoder.TryEncode(metadataOnly, out _, out var metaErr));
            Assert.Contains("requires managed Points", metaErr, StringComparison.Ordinal);
            Assert.Contains("TryEncodeVirtualLidarPoints", metaErr, StringComparison.Ordinal);

            var ranges = new System.Collections.Generic.List<double> { 1.0, 2.0 };
            var intensities = new System.Collections.Generic.List<double> { 0.1, 0.2 };
            var scan = LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, ranges, intensities);
            ranges[0] = 99.0;
            intensities[1] = 88.0;
            Assert.Equal(1.0, scan.Ranges[0]);
            Assert.Equal(0.2, scan.Intensities[1]);

            var absFrame = new PointCloudFrame { UnixNs = 123UL, FrameId = "os_lidar", EmitAbsoluteTimeNs = true };
            absFrame.Points.Add(new PointCloudPoint(0f, 0f, 0f) { TimeOffsetSeconds = 0.00f });
            absFrame.Points.Add(new PointCloudPoint(1f, 0f, 0f) { TimeOffsetSeconds = 0.01f });
            absFrame.Points.Add(new PointCloudPoint(2f, 0f, 0f) { TimeOffsetSeconds = 0.02f });
            var reduced = new PointCloudQoSReducer().PrepareFrameForQoS(
                absFrame, 456UL, "fallback", maxPoints: 2, maxPackedBytes: 0, PointCloudSamplingMode.FirstPoints, 0f, false, out var layout);
            Assert.NotNull(reduced);
            Assert.True(reduced.EmitAbsoluteTimeNs);
            Assert.True(layout.HasAbsoluteTime && layout.Fields.Any(f => f.Name == "t"));

            var nativePts = new[]
            {
                new VirtualLidarPointData { X = 1f, Y = 2f, Z = 3f, Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.05f, IsValid = 1 },
                new VirtualLidarPointData { X = 9f, Y = 9f, Z = 9f, IsValid = 0, TimeOffsetSeconds = 9f },
                new VirtualLidarPointData { X = 4f, Y = 5f, Z = 6f, Intensity = 0.75f, Reflectivity = 0.5f, Ring = 8, TimeOffsetSeconds = 0.075f, IsValid = 1 }
            };
            var packed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(nativePts, emitAbsoluteTimeNs: true);
            Assert.Equal(60, packed.Data.Length);
            Assert.Equal(0.05f, BitConverter.ToSingle(packed.Data, 22));
            Assert.Equal((uint)Math.Round((double)0.05f * 1_000_000_000d, MidpointRounding.AwayFromZero), BitConverter.ToUInt32(packed.Data, 26));
            Assert.Equal(0.075f, BitConverter.ToSingle(packed.Data, 52));
            Assert.Equal((uint)Math.Round((double)0.075f * 1_000_000_000d, MidpointRounding.AwayFromZero), BitConverter.ToUInt32(packed.Data, 56));

            var managed = new PointCloudFrame { EmitAbsoluteTimeNs = true };
            managed.Points.Add(new PointCloudPoint(1f, 2f, 3f) { Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.05f });
            managed.Points.Add(new PointCloudPoint(4f, 5f, 6f) { Intensity = 0.75f, Reflectivity = 0.5f, Ring = 8, TimeOffsetSeconds = 0.075f });
            var managedPacked = PointCloudPackedDataBuilder.Build(managed);
            Assert.Equal(BitConverter.ToUInt32(managedPacked.Data, 26), BitConverter.ToUInt32(packed.Data, 26));
            Assert.Equal(BitConverter.ToUInt32(managedPacked.Data, 56), BitConverter.ToUInt32(packed.Data, 56));

            var toNs = typeof(PointCloudPackedDataBuilder).GetMethod("TimeOffsetSecondsToNanoseconds", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(toNs);
            Assert.Equal(1u, (uint)toNs.Invoke(null, new object[] { 0.0000000006f }));
            Assert.Equal((uint)Math.Round(1.2345678f * 1_000_000_000d, MidpointRounding.AwayFromZero), (uint)toNs.Invoke(null, new object[] { 1.2345678f }));
            Assert.Equal((uint)Math.Round(4.294967f * 1_000_000_000d, MidpointRounding.AwayFromZero), (uint)toNs.Invoke(null, new object[] { 4.294967f }));
            Assert.Equal(uint.MaxValue, (uint)toNs.Invoke(null, new object[] { 10.0f }));
            Assert.Equal(0u, (uint)toNs.Invoke(null, new object[] { float.NaN }));
        }
    }
}
