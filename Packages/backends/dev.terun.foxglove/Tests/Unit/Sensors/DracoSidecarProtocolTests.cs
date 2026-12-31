// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Foxglove.Schemas;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class DracoSidecarProtocolTests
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
#pragma warning disable CS0618 // Intentionally tests the obsolete spike-only DracoPointCloudEncoderSidecar.
            var readMethod = typeof(DracoPointCloudEncoderSidecar).GetMethod(
                "ReadLittleEndianLength",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(readMethod);

            var maxField = typeof(DracoPointCloudEncoderSidecar).GetField(
                "MaxPayloadBytes",
                BindingFlags.NonPublic | BindingFlags.Static);
#pragma warning restore CS0618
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

#pragma warning disable CS0618 // Intentionally tests the obsolete spike-only DracoPointCloudEncoderSidecar.
            using var sidecar = new DracoPointCloudEncoderSidecar();
#pragma warning restore CS0618
            Assert.False(sidecar.TryEncode(null, 500, out var outPayload));
            Assert.Null(outPayload);
            Assert.False(string.IsNullOrWhiteSpace(sidecar.LastError));
        }

        [Fact]
        public void DracoInputBudgetAndPluginHygieneHold()
        {
            Assert.Equal(PointCloudPackedDataBuilder.MaxPackedDataBytes, DracoPointCloudNativeEncoder.MaxInputBytes);
            Assert.Equal(12, DracoPointCloudNativeEncoder.XyzBytesPerPoint);
            Assert.Equal(PointCloudPackedDataBuilder.MaxPackedDataBytes / 12, DracoPointCloudNativeEncoder.MaxInputPoints);
            Assert.True(DracoPointCloudNativeEncoder.ValidateInputBudget(1, out var okError) && string.IsNullOrEmpty(okError));
            var oversized = DracoPointCloudNativeEncoder.MaxInputPoints + 1;
            Assert.False(DracoPointCloudNativeEncoder.ValidateInputBudget(oversized, out var badError));
            Assert.Contains(PointCloudPackedDataBuilder.MaxPackedDataBytes.ToString(), badError, StringComparison.Ordinal);
            Assert.Contains(((long)oversized * 12).ToString(), badError, StringComparison.Ordinal);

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

        [Fact]
        public void DracoNullAndMetadataOnlyRejectionsHold()
        {
            Assert.False(DracoPointCloudNativeEncoder.TryEncode(null, out var nullPayload, out var nullErr));
            Assert.Null(nullPayload);
            Assert.False(string.IsNullOrWhiteSpace(nullErr));

            var metadataOnly = new PointCloudFrame { FrameId = "os_lidar", ValidCount = 123 };
            Assert.Equal(123, metadataOnly.GetPointCount());
            Assert.False(DracoPointCloudNativeEncoder.TryEncode(metadataOnly, out _, out var metaErr));
            Assert.Contains("requires managed Points", metaErr, StringComparison.Ordinal);
            Assert.Contains("TryEncodeVirtualLidarPoints", metaErr, StringComparison.Ordinal);
        }
    }
}
