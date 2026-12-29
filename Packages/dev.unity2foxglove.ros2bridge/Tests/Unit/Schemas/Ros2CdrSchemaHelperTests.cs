// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: ROS2 CDR reader, writer and builder guards for required fields and enum conversion.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Schemas;
using Unity2Foxglove.Ros2Bridge;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests
{
    /// <summary>ROS2 CDR helpers reject impossible lengths, missing required fields and unknown enum values.</summary>
    [Trait("Domain", "Schemas")]
    public sealed class Ros2CdrSchemaHelperTests
    {
        [Fact]
        public void EveryCatalogSchemaHasOneSampleThatRoundTripsThroughCdr()
        {
            var catalogNames = FoxgloveRos2MsgSchemaCatalog.Entries.Select(entry => entry.SchemaName).ToArray();
            var serializers = Ros2CdrSerializerRegistry.Entries;

            Assert.Equal(FoxgloveRos2MsgSchemaCatalog.SourceFileCount, catalogNames.Length);
            Assert.Equal(catalogNames.Length, catalogNames.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(catalogNames.Length, Ros2CdrSerializerRegistry.SerializerCount);
            Assert.Equal(catalogNames.Length, Ros2CdrDeserializerRegistry.DeserializerCount);
            Assert.True(FoxgloveRos2MsgSchemaCatalog.TryGet("sensor_msgs/msg/PointCloud2", out _));
            Assert.Equal(
                catalogNames.OrderBy(name => name, StringComparer.Ordinal),
                serializers.Select(entry => entry.SchemaName).OrderBy(name => name, StringComparer.Ordinal));

            foreach (var entry in serializers)
            {
                var sample = entry.CreateSample();
                Assert.Equal(sample, Ros2CdrDeserializerRegistry.Deserialize(entry.SchemaName, entry.Serialize(sample)));
            }
        }

        [Fact]
        public void SixteenBitIntegersAreAlignedAndRoundTrip()
        {
            var writer = new Ros2CdrWriter();
            writer.WriteUInt8(0xAB);
            writer.WriteInt16(-1234);
            writer.WriteUInt16(4567);
            var bytes = writer.ToArray();
            var reader = new Ros2CdrReader(bytes);

            Assert.Equal(new byte[] { 0x00, 0x01, 0x00, 0x00, 0xAB, 0x00, 0x2E, 0xFB, 0xD7, 0x11 }, bytes);
            Assert.Equal(0xAB, reader.ReadUInt8());
            Assert.Equal(-1234, reader.ReadInt16());
            Assert.Equal(4567, reader.ReadUInt16());
        }

        [Fact]
        public void CdrReaderPreflightsFixedArraysBeforeAllocation()
        {
            var reader = new Ros2CdrReader(new byte[] { 0x00, 0x01, 0x00, 0x00 });
            Assert.True(Throws<InvalidDataException>(() => reader.ReadFloat64Fixed(1000)),
                "134-15A-1: fixed float64 arrays reject impossible lengths before allocation");

            Assert.True(Throws<ArgumentOutOfRangeException>(() => new Ros2CdrReader(new byte[] { 0x00, 0x01, 0x00, 0x00 })
                    .ReadFloat64Fixed(-1)),
                "134-15A-2: fixed float64 arrays reject negative lengths");
        }

        [Fact]
        public void CompressedBuildersRejectMissingRequiredPayloadFields()
        {
            Assert.True(Throws<ArgumentException>(() => Ros2CdrCompressedImageBuilder.Serialize(0, "camera", null, "jpeg")),
                "134-15B-1: compressed image rejects null payload");
            Assert.True(Throws<ArgumentException>(() => Ros2CdrCompressedImageBuilder.Serialize(0, "camera", Array.Empty<byte>(), "jpeg")),
                "134-15B-2: compressed image rejects empty payload");
            Assert.True(Throws<ArgumentException>(() => Ros2CdrCompressedImageBuilder.Serialize(0, "camera", new byte[] { 1 }, null)),
                "134-15B-3: compressed image rejects null format");
            Assert.True(Throws<ArgumentException>(() => Ros2CdrCompressedImageBuilder.Serialize(0, "camera", new byte[] { 1 }, " ")),
                "134-15B-4: compressed image rejects blank format");

            var frame = new PointCloudFrame { UnixNs = 1, FrameId = "map" };
            Assert.True(Throws<ArgumentException>(() => Ros2CdrCompressedPointCloudBuilder.Serialize(frame, new byte[] { 1 }, null)),
                "134-15B-5: compressed point cloud rejects null format");
            Assert.True(Throws<ArgumentException>(() => Ros2CdrCompressedPointCloudBuilder.Serialize(frame, new byte[] { 1 }, "")),
                "134-15B-6: compressed point cloud rejects empty format");
            Assert.True(Ros2CdrCompressedPointCloudBuilder.Serialize(frame, new byte[] { 1 }).Length > 4,
                "134-15B-7: compressed point cloud default Draco format remains usable");
        }

        [Fact]
        public void LaserScanCdrBuilderKeepsRequiredRangeAndFlexibleAngleGuards()
        {
            Assert.True(Throws<ArgumentNullException>(() => Ros2CdrLaserScanBuilder.Serialize(0, "laser", -1, 1, null)),
                "134-15C-1: CDR LaserScan rejects null ranges");
            Assert.True(Throws<ArgumentOutOfRangeException>(() => Ros2CdrLaserScanBuilder.Serialize(0, "laser", double.NaN, 1, new[] { 1.0 })),
                "134-15C-2: CDR LaserScan rejects NaN start angles");
            Assert.True(Throws<ArgumentOutOfRangeException>(() => Ros2CdrLaserScanBuilder.Serialize(0, "laser", -1, double.PositiveInfinity, new[] { 1.0 })),
                "134-15C-3: CDR LaserScan rejects infinite end angles");
            Assert.True(Ros2CdrLaserScanBuilder.Serialize(0, "laser", 1, 1, new[] { 1.0 }).Length > 0,
                "134-15C-4: CDR LaserScan accepts single-beam equal angles");
            Assert.True(Ros2CdrLaserScanBuilder.Serialize(0, "laser", 1, -1, new[] { 1.0 }).Length > 0,
                "134-15C-5: CDR LaserScan accepts reverse or wrapped angle ranges");

            var payload = Ros2CdrLaserScanBuilder.Serialize(0, "laser", -1, 1, new[] { 1.0 }, null);
            var reader = new Ros2CdrReader(payload);
            reader.ReadInt32();
            reader.ReadUInt32();
            Assert.True(reader.ReadString() == "laser"
                  && reader.ReadFloat64Fixed(7).Length == 7
                  && reader.ReadFloat64() == -1
                  && reader.ReadFloat64() == 1
                  && reader.ReadFloat64Sequence().SequenceEqual(new[] { 1.0 })
                  && reader.ReadFloat64Sequence().Length == 0,
                "134-15C-6: CDR LaserScan still accepts null intensities as an empty optional sequence");
        }

        [Fact]
        public void PublisherSchemaNamesUseBuilderConstants()
        {
            Assert.True(Ros2PublisherSchemaNames.FrameTransform == Ros2CdrFrameTransformBuilder.SchemaName,
                "134-15D-1: FrameTransform publisher schema name follows builder constant");
            Assert.True(Ros2PublisherSchemaNames.SceneUpdate == Ros2CdrSceneUpdateBuilder.SchemaName,
                "134-15D-2: SceneUpdate publisher schema name follows builder constant");
            Assert.True(Ros2PublisherSchemaNames.CompressedImage == Ros2CdrCompressedImageBuilder.SchemaName,
                "134-15D-3: CompressedImage publisher schema name follows builder constant");
            Assert.True(Ros2PublisherSchemaNames.CameraCalibration == Ros2CdrCameraCalibrationBuilder.SchemaName,
                "134-15D-4: CameraCalibration publisher schema name follows builder constant");
            Assert.True(Ros2PublisherSchemaNames.LaserScan == Ros2CdrLaserScanBuilder.SchemaName,
                "134-15D-5: LaserScan publisher schema name follows builder constant");
            Assert.True(Ros2PublisherSchemaNames.PointCloud == Ros2CdrPointCloudBuilder.SchemaName,
                "134-15D-6: PointCloud publisher schema name follows builder constant");
            Assert.True(Ros2PublisherSchemaNames.CompressedPointCloud == Ros2CdrCompressedPointCloudBuilder.SchemaName,
                "134-15D-7: CompressedPointCloud publisher schema name follows builder constant");
        }

        [Fact]
        public void Ros2SchemaSetupFailsFastForNullRegistry()
        {
            Assert.True(Throws<ArgumentNullException>(() => Ros2MsgSchemasSetup.RegisterSchemas(null)),
                "134-15E-1: ROS2 msg schema setup rejects null registries at the public boundary");
        }

        [Fact]
        public void CdrPayloadValidatorUsesArgumentNullForNullPayload()
        {
            Assert.True(Throws<ArgumentNullException>(() => Ros2CdrPayloadValidator.Validate(null)),
                "134-15F-1: CDR payload validator reports null payloads with ArgumentNullException");
        }

        [Fact]
        public void SceneUpdateAndPointCloudWritersFailFastForFutureEnumExpansion()
        {
            var deletion = new SceneUpdateMessage
            {
                Deletions = { new SceneEntityDeletion { Id = "future", Type = (SceneEntityDeletionType)256 } }
            };
            Assert.True(Throws<OverflowException>(() => Ros2CdrSceneUpdateBuilder.Serialize(deletion)),
                "134-15G-1: SceneUpdate deletion types outside the uint8 wire range are rejected");

            var frame = new PointCloudFrame { UnixNs = 1, FrameId = "map" };
            frame.Points.Add(new PointCloudPoint(1f, 2f, 3f));
            var layout = PointCloudPackedDataBuilder.BuildLayout(frame);
            layout.Fields[0] = new PointCloudPackedField(layout.Fields[0].Name, layout.Fields[0].Offset, (PointCloudPackedNumericType)99);
            var pointCloudError = Catch<NotSupportedException>(() => Ros2CdrPointCloudBuilder.Serialize(frame, layout));
            Assert.True(pointCloudError != null && pointCloudError.Message.Contains("Unsupported PointCloud packed numeric type"),
                "134-15G-2: PointCloud field types without a ROS2 datatype mapping are rejected");
        }

        [Fact]
        public void SceneUpdateRejectsEveryUnsupportedPrimitiveListWithProductMessage()
        {
            var cases = new (string Field, Action<SceneEntity> Fill)[]
            {
                ("arrows", entity => entity.Arrows.Add(new ArrowPrimitive())),
                ("spheres", entity => entity.Spheres.Add(new SpherePrimitive())),
                ("cylinders", entity => entity.Cylinders.Add(new CylinderPrimitive())),
                ("lines", entity => entity.Lines.Add(new LinePrimitive { Type = LinePrimitiveType.LineList })),
                ("triangles", entity => entity.Triangles.Add(new TriangleListPrimitive())),
                ("texts", entity => entity.Texts.Add(new TextPrimitive())),
                ("models", entity => entity.Models.Add(new ModelPrimitive { Data = new byte[] { 1 } }))
            };

            foreach (var (field, fill) in cases)
            {
                var entity = new SceneEntity { Id = "unsupported" };
                fill(entity);
                var message = new SceneUpdateMessage { Entities = { entity } };
                var ex = Catch<NotSupportedException>(() => Ros2CdrSceneUpdateBuilder.Serialize(message));
                Assert.True(ex != null && ex.Message == $"SceneUpdate {field} serialization is not supported by this CDR builder.",
                    $"134-11J-1/134-15G-3/134-15G-4: SceneUpdate {field} is rejected with the product-facing message");
            }
        }

        [Fact]
        public void Ros2CdrWriterSupportsCapacityHintsAndRejectsNullRequiredSequences()
        {
            var writer = new Ros2CdrWriter(1024);
            writer.WriteString(null);
            writer.WriteByteArray(Array.Empty<byte>());
            writer.WriteFloat64Sequence(Array.Empty<double>());
            writer.WriteUInt32Sequence(null);
            Assert.True(writer.ToArray().Length > 4,
                "134-15H-1: CDR writer capacity-hint constructor preserves normal write behavior");
            Assert.True(Throws<ArgumentNullException>(() => new Ros2CdrWriter().WriteByteArray((byte[])null)),
                "134-15H-2: CDR writer rejects null required byte arrays");
            Assert.True(Throws<ArgumentNullException>(() => new Ros2CdrWriter().WriteFloat64Sequence(null)),
                "134-15H-3: CDR writer rejects null required float64 sequences");
        }

        [Fact]
        public void CdrReaderAndRegistryRejectMalformedPayloadsAndUnknownSchemas()
        {
            Assert.True(Throws<InvalidDataException>(() => new Ros2CdrReader(new byte[] { 0, 1, 0 })),
                "short CDR header fails clearly");
            Assert.True(Throws<NotSupportedException>(() => new Ros2CdrReader(new byte[] { 0, 0, 0, 0 })),
                "big-endian CDR header is rejected");
            Assert.True(Throws<EndOfStreamException>(() => new Ros2CdrReader(new byte[] { 0, 1, 0, 0 }).ReadUInt32()),
                "reads beyond payload fail clearly");
            Assert.True(Throws<InvalidDataException>(() => new Ros2CdrReader(new byte[] { 0, 1, 0, 0, 0xFF, 0xFF, 0xFF, 0x7F }).ReadSequenceLength()),
                "huge sequence lengths fail before allocation");
            Assert.False(Ros2CdrDeserializerRegistry.TryDeserialize("unknown_msgs/msg/Nope", new byte[] { 0, 1, 0, 0 }, out var unsupported));
            Assert.Null(unsupported);
            Assert.True(Throws<InvalidOperationException>(() => Ros2CdrDeserializerRegistry.Deserialize("unknown_msgs/msg/Nope", new byte[] { 0, 1, 0, 0 })));
            Assert.True(Throws<NotSupportedException>(() => Ros2CdrDeserializerRegistry.Deserialize("foxglove_msgs/msg/Log", new byte[] { 0, 0, 0, 0 })));

            var factoryOrder = Ros2BridgeMcapCodecs.CreateFactories();
            Assert.Equal(2, factoryOrder.Count);
            Assert.IsType<McapRos2CdrTypedDecoderFactory>(factoryOrder[0]);
            Assert.IsType<McapRos2CdrDiagnosticDecoderFactory>(factoryOrder[1]);

            Assert.True(FoxgloveRos2MsgSchemaCatalog.TryGet("foxglove_msgs/msg/Log", out var logSchemaEntry));
            var logSchema = new McapSchema { Id = 1, Name = logSchemaEntry.SchemaName, Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding, Data = System.Text.Encoding.UTF8.GetBytes(logSchemaEntry.Content) };
            var logChannel = new McapChannel { Id = 1, SchemaId = 1, Topic = "/cdr/log", MessageEncoding = "cdr" };
            var schemas = new Dictionary<ushort, McapSchema> { [1] = logSchema };
            var channels = new Dictionary<ushort, McapChannel> { [1] = logChannel };
            var throwRegistry = new McapDecodeRegistry(new McapDecodeOptions { DecoderFactories = factoryOrder.ToList(), FailurePolicy = McapDecodeFailurePolicy.Throw }, schemas, channels);
            Assert.True(Throws<InvalidDataException>(() => throwRegistry.Decode(new McapDataLoaderMessage { ChannelId = 1, SchemaId = 1, Topic = "/cdr/log", MessageEncoding = "cdr", Data = new byte[] { 0, 1, 0, 0 } })));

            var fallbackRegistry = new McapDecodeRegistry(new McapDecodeOptions { DecoderFactories = factoryOrder.ToList(), FailurePolicy = McapDecodeFailurePolicy.RawWithProblem }, schemas, channels);
            var fallbackFailed = fallbackRegistry.Decode(new McapDataLoaderMessage { ChannelId = 1, SchemaId = 1, Topic = "/cdr/log", MessageEncoding = "cdr", Data = new byte[] { 0 } });
            Assert.Equal(McapDecodedPayloadKind.Failed, fallbackFailed.Payload.Kind);
            Assert.Contains(fallbackFailed.Problems, p => p.Code == "McapDecodeFailed");
            Assert.Contains(fallbackFailed.Problems, p => p.Code == "McapDecodeDiagnosticFallbackFailed");
        }

        /// <summary>ROS2 schema catalogs reject null registries with explicit registry parameter errors.</summary>
        [Fact]
        public void Ros2SchemaCatalogsRejectNullRegistry()
        {
            var foxgloveEx = Assert.Throws<ArgumentNullException>(() => FoxgloveRos2MsgSchemaCatalog.RegisterSchemas(null));
            Assert.Equal("registry", foxgloveEx.ParamName);
            var standardEx = Assert.Throws<ArgumentNullException>(() => Ros2StandardMsgSchemaCatalog.RegisterSchemas(null));
            Assert.Equal("registry", standardEx.ParamName);
        }

        private static bool Throws<T>(Action action)
            where T : Exception
        {
            return Catch<T>(action) != null;
        }

        private static T Catch<T>(Action action)
            where T : Exception
        {
            try
            {
                action();
                return null;
            }
            catch (T ex)
            {
                return ex;
            }
        }
    }
}
