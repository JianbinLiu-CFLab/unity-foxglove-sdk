// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: PointCloud, LaserScan and CameraCalibration builders and their schema registration.

using System.Linq;
using System;
using Foxglove.Schemas;
using Foxglove;
using Google.Protobuf;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.PointCloud;
namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>Typed sensor message builders, their JSON/protobuf encodings and schema catalog entries.</summary>
    [Trait("Domain", "Sensors")]
    public sealed class SensorMessageBuilderTests
    {
        [Fact]
        public void PointCloudXyzLayout()
        {
            var frame = new PointCloudFrame
            {
                UnixNs = 1_234_567_890UL,
                FrameId = "os_lidar"
            };
            frame.Points.Add(new PointCloudPoint(1, 2, 3));
            frame.Points.Add(new PointCloudPoint(-1, -2, -3));

            var built = PointCloudMessageBuilder.Build(frame);

            Assert.True(built.Json.PointStride == 12, "49A-1: XYZ-only point_stride is 12");
            Assert.True(built.Json.Fields.Count == 3, "49A-2: XYZ-only layout has 3 fields");
            Assert.True(built.Json.Fields[0].Name == "x" && built.Json.Fields[0].Offset == 0, "49A-3: x field offset is 0");
            Assert.True(built.Json.Fields[1].Name == "y" && built.Json.Fields[1].Offset == 4, "49A-4: y field offset is 4");
            Assert.True(built.Json.Fields[2].Name == "z" && built.Json.Fields[2].Offset == 8, "49A-5: z field offset is 8");
            Assert.True(built.Data.Length == 24, "49A-6: data length equals point count * stride");
            Assert.True(ReadSingle(built.Data, 0) == 1f && ReadSingle(built.Data, 20) == -3f, "49A-7: packed XYZ values roundtrip");
        }

        [Fact]
        public void PointCloudOptionalOusterFields()
        {
            var frame = new PointCloudFrame
            {
                UnixNs = 2_000_000_123UL,
                FrameId = "os_lidar"
            };
            frame.Points.Add(new PointCloudPoint(1, 2, 3)
            {
                Intensity = 4,
                Reflectivity = 5,
                Ring = 6,
                TimeOffsetSeconds = 0.007f
            });

            var built = PointCloudMessageBuilder.Build(frame);

            Assert.True(built.Json.PointStride == 26, "49A-8: Ouster-ready stride includes intensity/reflectivity/ring/time_offset");
            Assert.True(string.Join(",", built.Json.Fields.Select(f => f.Name)) == "x,y,z,intensity,reflectivity,ring,time_offset",
                "49A-9: optional fields use deterministic order");
            Assert.True(built.Json.Fields.Single(f => f.Name == "ring").Offset == 20, "49A-10: ring offset is 20");
            Assert.True(built.Json.Fields.Single(f => f.Name == "time_offset").Offset == 22, "49A-11: time_offset offset is 22");
            Assert.True(ReadUInt16(built.Data, 20) == 6, "49A-12: ring packs as UInt16");
            Assert.True(Math.Abs(ReadSingle(built.Data, 22) - 0.007f) < 0.000001f, "49A-13: time_offset packs as Float32 seconds");
        }

        [Fact]
        public void PointCloudJsonBase64Roundtrip()
        {
            var frame = new PointCloudFrame { UnixNs = 3_000_000_000UL, FrameId = "unity_world" };
            frame.Points.Add(new PointCloudPoint(0.5f, 1.5f, 2.5f));

            var json = PointCloudMessageBuilder.CreateJson(frame);
            var serialized = JsonConvert.SerializeObject(json);
            var roundtrip = JsonConvert.DeserializeObject<PointCloudMessage>(serialized);
            var bytes = Convert.FromBase64String(roundtrip.Data);

            Assert.True(roundtrip.FrameId == "unity_world", "49A-14: PointCloud JSON frame_id roundtrips");
            Assert.True(bytes.Length == 12
                  && ReadSingle(bytes, 0) == 0.5f
                  && ReadSingle(bytes, 4) == 1.5f
                  && ReadSingle(bytes, 8) == 2.5f,
                "49A-15: PointCloud JSON data is base64 packed XYZ bytes");
        }

        [Fact]
        public void PointCloudProtobufRoundtrip()
        {
            var frame = new PointCloudFrame { UnixNs = 4_000_000_456UL, FrameId = "os_lidar" };
            frame.Points.Add(new PointCloudPoint(9, 8, 7) { Ring = 31 });

            var payload = PointCloudMessageBuilder.SerializeProtobuf(frame);
            var parsed = PointCloud.Parser.ParseFrom(payload);

            Assert.True(((IMessage)parsed).Descriptor.FullName == "foxglove.PointCloud", "49A-16: protobuf schema is foxglove.PointCloud");
            Assert.True(parsed.FrameId == "os_lidar", "49A-17: PointCloud protobuf frame_id roundtrips");
            Assert.True(parsed.PointStride == 14, "49A-18: PointCloud protobuf stride includes ring");
            Assert.True(parsed.Data.Length == 14 && ReadUInt16(parsed.Data.ToByteArray(), 12) == 31, "49A-19: PointCloud protobuf data preserves ring");
        }

        [Fact]
        public void LaserScanJsonAndProtobuf()
        {
            var ranges = new[] { 1.0, 2.0, 3.0 };
            var intensities = new[] { 0.1, 0.2, 0.3 };

            var json = LaserScanMessageBuilder.CreateJson(5_000_000_789UL, "laser", -0.5, 0.5, ranges, intensities);
            var proto = LaserScanMessageBuilder.CreateProtobuf(5_000_000_789UL, "laser", -0.5, 0.5, ranges, intensities);

            Assert.True(json.Ranges.Count == 3 && json.Intensities.Count == 3, "49A-20: LaserScan JSON keeps ranges and intensities");
            Assert.True(proto.Ranges.Count == 3 && proto.Intensities.Count == 3, "49A-21: LaserScan protobuf keeps ranges and intensities");
            Assert.True(proto.StartAngle == -0.5 && proto.EndAngle == 0.5, "49A-22: LaserScan angles are radians");

            Assert.Throws<ArgumentOutOfRangeException>("startAngle",
                () => LaserScanMessageBuilder.CreateJson(1, "laser", double.NaN, 0.5, ranges));
            Assert.Throws<ArgumentOutOfRangeException>("endAngle",
                () => LaserScanMessageBuilder.CreateJson(1, "laser", 0, double.PositiveInfinity, ranges));
            Assert.Throws<ArgumentOutOfRangeException>("startAngle",
                () => LaserScanMessageBuilder.CreateProtobuf(1, "laser", double.NaN, 0.5, ranges));
            Assert.Throws<ArgumentOutOfRangeException>("endAngle",
                () => LaserScanMessageBuilder.CreateProtobuf(1, "laser", 0, double.PositiveInfinity, ranges));
        }

        [Fact]
        public void LaserScanRejectsMismatchedIntensityCount()
        {
            var threw = false;
            try
            {
                LaserScanMessageBuilder.CreateJson(1, "laser", 0, 1, new[] { 1.0, 2.0 }, new[] { 1.0 });
            }
            catch (ArgumentException)
            {
                threw = true;
            }

            Assert.True(threw, "49A-23: LaserScan rejects intensity length mismatch");
        }

        [Fact]
        public void CameraCalibrationValidation()
        {
            var threw = false;
            try
            {
                CameraCalibrationMessageBuilder.CreateJson(1, "camera", 640, 480, "plumb_bob",
                    Array.Empty<double>(), new double[8], new double[9], new double[12]);
            }
            catch (ArgumentException)
            {
                threw = true;
            }

            Assert.True(threw, "49A-24: CameraCalibration rejects K length other than 9");
        }

        [Fact]
        public void CameraCalibrationAutoIntrinsics()
        {
            var calibration = CameraCalibrationMessageBuilder.CreateAutoIntrinsics(1, "camera", 640, 480, 60);

            Assert.True(calibration.Width == 640 && calibration.Height == 480, "49A-25: auto intrinsics preserve dimensions");
            Assert.True(calibration.K.Count == 9 && calibration.R.Count == 9 && calibration.P.Count == 12,
                "49A-26: auto intrinsics produce K/R/P matrix sizes");
            Assert.True(calibration.K[2] == 320 && calibration.K[5] == 240, "49A-27: auto intrinsics center principal point");
        }

        [Fact]
        public void CameraCalibrationProtobufRoundtrip()
        {
            var payload = CameraCalibrationMessageBuilder.SerializeProtobuf(
                6_000_000_111UL,
                "camera",
                800,
                600,
                "plumb_bob",
                Array.Empty<double>(),
                new[] { 500.0, 0, 400, 0, 500, 300, 0, 0, 1 },
                new[] { 1.0, 0, 0, 0, 1, 0, 0, 0, 1 },
                new[] { 500.0, 0, 400, 0, 0, 500, 300, 0, 0, 0, 1, 0 });

            var parsed = CameraCalibration.Parser.ParseFrom(payload);

            Assert.True(((IMessage)parsed).Descriptor.FullName == "foxglove.CameraCalibration",
                "49A-28: protobuf schema is foxglove.CameraCalibration");
            Assert.True(parsed.FrameId == "camera" && parsed.K.Count == 9 && parsed.P.Count == 12,
                "49A-29: CameraCalibration protobuf roundtrips");
        }

        [Fact]
        public void JsonSchemasRegistered()
        {
            var registry = new DefaultSchemaRegistry();
            FoxgloveSchemaDefinitions.RegisterCoreSchemas(registry);

            Assert.True(registry.TryGetSchema(FoxgloveSchemaDefinitions.PointCloudSchemaName, out var pointCloud)
                  && pointCloud.Encoding == FoxgloveSchemaDefinitions.JsonSchemaEncoding
                  && pointCloud.Content.Contains("foxglove.PointCloud"),
                "49B-1: PointCloud JSON schema registered");
            Assert.True(registry.TryGetSchema(FoxgloveSchemaDefinitions.LaserScanSchemaName, out var laserScan)
                  && laserScan.Encoding == FoxgloveSchemaDefinitions.JsonSchemaEncoding
                  && laserScan.Content.Contains("foxglove.LaserScan"),
                "49B-2: LaserScan JSON schema registered");
            Assert.True(registry.TryGetSchema(FoxgloveSchemaDefinitions.CameraCalibrationSchemaName, out var calibration)
                  && calibration.Encoding == FoxgloveSchemaDefinitions.JsonSchemaEncoding
                  && calibration.Content.Contains("foxglove.CameraCalibration"),
                "49B-3: CameraCalibration JSON schema registered");
        }

        [Fact]
        public void PointCloudJsonSchemaHasPackedFieldItems()
        {
            var schema = JObject.Parse(FoxgloveSchemaDefinitions.PointCloudSchema);
            var fieldItems = schema["properties"]?["fields"]?["items"];
            var fieldType = fieldItems?["properties"]?["type"]?["type"]?.Value<string>();

            Assert.True(fieldItems?["type"]?.Value<string>() == "object",
                "49B-4: PointCloud JSON schema fields has object items");
            Assert.True(fieldItems?["properties"]?["name"]?["type"]?.Value<string>() == "string",
                "49B-5: PointCloud JSON schema field item has name");
            Assert.True(fieldItems?["properties"]?["offset"]?["type"]?.Value<string>() == "integer",
                "49B-6: PointCloud JSON schema field item has offset");
            Assert.True(fieldType == "integer",
                "49B-7: PointCloud JSON schema field item has type");
        }

        [Fact]
        public void CatalogMarksDedicatedPublishers()
        {
            Assert.True(FoxgloveProtoSchemaCatalog.TryGet("foxglove.PointCloud", out var pointCloud)
                  && pointCloud.HasDedicatedUnityPublisher,
                "49F-1: catalog marks PointCloud as dedicated publisher");
            Assert.True(FoxgloveProtoSchemaCatalog.TryGet("foxglove.LaserScan", out var laserScan)
                  && laserScan.HasDedicatedUnityPublisher,
                "49F-2: catalog marks LaserScan as dedicated publisher");
            Assert.True(FoxgloveProtoSchemaCatalog.TryGet("foxglove.CameraCalibration", out var calibration)
                  && calibration.HasDedicatedUnityPublisher,
                "49F-3: catalog marks CameraCalibration as dedicated publisher");
        }

        private static float ReadSingle(byte[] bytes, int offset) => BitConverter.ToSingle(bytes, offset);

        private static ushort ReadUInt16(byte[] bytes, int offset) => BitConverter.ToUInt16(bytes, offset);

        [Fact]
        public void PointCloudOffsetsTimestampsAutoIntrinsicsAndDefensiveCopiesHold()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(-0.01f));
            Assert.Equal(1_000_000u, PointCloudPackedDataBuilder.TimeOffsetSecondsToNanoseconds(0.001f));

            var timestamp = FoxgloveProtoBuilderUtil.ToTimestamp(ulong.MaxValue);
            Assert.True(timestamp.Seconds >= 0 && timestamp.Nanos >= 0);

            var json = CameraCalibrationMessageBuilder.CreateAutoIntrinsics(42, "camera", 640, 480, 90);
            var protobuf = CameraCalibrationMessageBuilder.CreateAutoIntrinsicsProtobuf(42, "camera", 640, 480, 90);
            Assert.Equal(9, protobuf.K.Count);
            Assert.Equal(9, protobuf.R.Count);
            Assert.Equal(12, protobuf.P.Count);
            Assert.True(Math.Abs(json.K[0] - protobuf.K[0]) < 1e-9);
            Assert.True(Math.Abs(json.K[2] - protobuf.K[2]) < 1e-9);
            Assert.True(Math.Abs(json.P[5] - protobuf.P[5]) < 1e-9);

            var frame = new PointCloudFrame { UnixNs = 100, FrameId = "map" };
            frame.Points.Add(new PointCloudPoint(1, 2, 3) { Intensity = 4, TimeOffsetSeconds = 0.001f });
            var built = PointCloudMessageBuilder.Build(frame);
            var jsonData = built.Json.Data;
            var protoData = built.Protobuf.Data.ToByteArray();
            built.Data[0] = (byte)(built.Data[0] ^ 0xFF);
            Assert.Equal(jsonData, built.Json.Data);
            Assert.Equal(protoData, built.Protobuf.Data.ToByteArray());
        }

        [Fact]
        public void PackedPointCloudOverflowLayoutCacheRawImageTrimAndDracoNullGuardHold()
        {
            var overflowEx = Assert.Throws<ArgumentOutOfRangeException>(() => new PackedPointCloudFrame(0UL, "map", 1U, uint.MaxValue, Array.Empty<PointCloudPackedField>(), 2U, Array.Empty<byte>(), true));
            Assert.Equal("width", overflowEx.ParamName);

            var pts = new[] { new VirtualLidarPointData { IsValid = 1 } };
            var first = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(pts, emitAbsoluteTimeNs: false);
            var second = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(pts, emitAbsoluteTimeNs: false);
            var timed = PackedPointCloudDataBuilder.BuildVirtualLidarFullStride(pts, emitAbsoluteTimeNs: true);
            Assert.Same(first.Fields, second.Fields);
            Assert.False(first.Fields is PointCloudPackedField[]);
            Assert.Equal(7, first.Fields.Count);
            Assert.Equal(8, timed.Fields.Count);

            Assert.Equal("rgb8", new SensorRawImageFrame(0UL, "camera", 1, 1, new byte[3], " RGB8 ").Encoding);
            Assert.False(DracoPointCloudNativeEncoder.TryEncode(null, out var payload, out var error));
            Assert.Null(payload);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void LaserScanBuildersRejectNonFiniteAngles()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LaserScanMessageBuilder.CreateJson(1UL, "laser", double.NaN, 0.5, new[] { 1.0 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => LaserScanMessageBuilder.CreateProtobuf(1UL, "laser", 1.0, double.PositiveInfinity, new[] { 1.0 }));
        }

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
        public void LaserScanGuardsAndPointCloudOutputModeContractsHold()
        {
            Assert.Throws<ArgumentNullException>(() => LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, null));
            Assert.Throws<ArgumentNullException>(() => LaserScanMessageBuilder.SerializeProtobuf(1UL, "laser", 0.0, 1.0, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => LaserScanMessageBuilder.CreateJson(1UL, "laser", double.NaN, 1.0, new[] { 1.0 }));
            Assert.Empty(LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, new[] { 1.0 }, null).Intensities);
            Assert.Single(LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 0.0, new[] { 1.0 }).Ranges);

            Assert.Equal(0, (int)PointCloudOutputMode.Raw);
            Assert.Equal(1, (int)PointCloudOutputMode.Draco);
            Assert.Throws<ArgumentOutOfRangeException>(() => PointCloudOutputProfile.ForMode((PointCloudOutputMode)999));
        }

        [Fact]
        public void LaserScanCopiesInputListsHold()
        {
            var ranges = new System.Collections.Generic.List<double> { 1.0, 2.0 };
            var intensities = new System.Collections.Generic.List<double> { 0.1, 0.2 };
            var scan = LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, ranges, intensities);
            ranges[0] = 99.0;
            intensities[1] = 88.0;
            Assert.Equal(1.0, scan.Ranges[0]);
            Assert.Equal(0.2, scan.Intensities[1]);
        }
}
}
