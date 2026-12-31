// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: ROS2 CDR reader, writer and builder guards for required fields and enum conversion.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity2Foxglove.Ros2Bridge;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Schemas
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

        /// <summary>ROS 2 msg catalog, registry, session/runtime advertisement, and MCAP round-trip contracts hold.</summary>
        [Fact]
        public void Ros2MsgCatalogRegistrySessionAndMcapContractsHold()
        {
            Assert.Equal(43, FoxgloveRos2MsgSchemaCatalog.SourceFileCount);
            Assert.Equal(64, FoxgloveRos2MsgSchemaCatalog.SourceTreeSha256.Length);
            Assert.Equal(43, FoxgloveRos2MsgSchemaCatalog.Entries.Count);
            Assert.Equal(46, FoxgloveRos2MsgSchemaCatalog.TotalRegisteredCount);
            Assert.True(FoxgloveRos2MsgSchemaCatalog.TryGet("foxglove_msgs/msg/PointCloud", out var pc));
            Assert.All(FoxgloveRos2MsgSchemaCatalog.Entries, e => Assert.Equal("ros2msg", e.SchemaEncoding));
            Assert.Contains("MSG: geometry_msgs/Pose", pc.Content, StringComparison.Ordinal);
            Assert.Contains("MSG: foxglove_msgs/PackedElementField", pc.Content, StringComparison.Ordinal);

            var registry = new DefaultSchemaRegistry();
            Ros2MsgSchemasSetup.RegisterSchemas(registry);
            Assert.True(registry.TryGetSchema("foxglove_msgs/msg/PointCloud", out var pcEntry));
            Assert.Equal("ros2msg", pcEntry.Encoding);

            var transport = new CapturingTransport();
            using (var session = new FoxgloveSession("p90-session", transport, schemaRegistry: registry))
            {
                session.EnableRos2BridgeSchemas();
                transport.Connect(1);
                var info = JObject.Parse(transport.LastSentText);
                var encodings = info["supportedEncodings"].ToObject<string[]>();
                Assert.Contains("json", encodings);
                Assert.Contains("cdr", encodings);

                session.RegisterRos2MsgSchemaChannel(1, "/pc", "foxglove_msgs/msg/PointCloud");
                var ch = (JObject)((JArray)JObject.Parse(transport.LastBroadcastText)["channels"])[0];
                Assert.Equal("cdr", ch["encoding"]?.ToString());
                Assert.Equal("ros2msg", ch["schemaEncoding"]?.ToString());
                Assert.Equal("foxglove_msgs/msg/PointCloud", ch["schemaName"]?.ToString());
                Assert.Contains("MSG: geometry_msgs/Pose", ch["schema"]?.ToString() ?? "", StringComparison.Ordinal);

                var ex = Assert.Throws<InvalidOperationException>(() =>
                    session.RegisterSchemaChannel(2, "/implicit", "foxglove_msgs/msg/PointCloud", "cdr"));
                Assert.Contains("explicit schemaEncoding", ex.Message, StringComparison.Ordinal);
            }

            var rtTransport = new CapturingTransport();
            using (var rt = new FoxgloveRuntime(rtTransport, new SystemClock(), new DefaultSchemaRegistry()))
            {
                rt.EnableRos2BridgeSchemas();
                rt.Start("p90-rt", "127.0.0.1", 9090);
                rtTransport.Connect(1);
                Assert.Contains("cdr", JObject.Parse(rtTransport.LastSentText)["supportedEncodings"].ToObject<string[]>());
                rt.RegisterRos2MsgSchemaChannel(1, "/rt_pc", "foxglove_msgs/msg/PointCloud");
                var rtCh = (JObject)((JArray)JObject.Parse(rtTransport.LastBroadcastText)["channels"])[0];
                Assert.Equal("cdr", rtCh["encoding"]?.ToString());
            }

            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, leaveOpen: true))
            using (var s = new FoxgloveSession("p90-mcap", new CapturingTransport(), schemaRegistry: registry))
            {
                s.SetRecorder(recorder);
                s.RegisterRos2MsgSchemaChannel(1, "/pc", "foxglove_msgs/msg/PointCloud");
                recorder.Close();
            }
            stream.Position = 0;
            var summary = new McapReader(stream).ReadSummary();
            Assert.Single(summary.Schemas);
            Assert.Equal("ros2msg", summary.Schemas[0].Encoding);
            Assert.Contains("MSG: geometry_msgs/Pose", Encoding.UTF8.GetString(summary.Schemas[0].Data), StringComparison.Ordinal);
            Assert.Single(summary.Channels);
            Assert.Equal("cdr", summary.Channels[0].MessageEncoding);
        }

        /// <summary>CDR validator, registry lookup/mismatch, fixed arrays, unsupported SceneUpdate primitives, and PointCloud packing parity hold.</summary>
        [Fact]
        public void Ros2CdrPayloadValidatorFixedArraysAndSceneUpdateContractsHold()
        {
            Ros2CdrPayloadValidator.Validate(new Ros2CdrWriter().ToArray());
            Assert.Throws<ArgumentException>(() => Ros2CdrPayloadValidator.Validate(Array.Empty<byte>()));
            Assert.Throws<ArgumentException>(() => Ros2CdrPayloadValidator.Validate(new byte[] { 0, 1, 0 }));
            Assert.Throws<ArgumentException>(() => Ros2CdrPayloadValidator.Validate(new byte[] { 0, 0, 0, 0 }));

            using var session = new FoxgloveSession("p91", new CapturingTransport(), schemaRegistry: new DefaultSchemaRegistry());
            Assert.Throws<ArgumentException>(() => session.PublishRos2Cdr(1, new byte[] { 0, 0, 0, 0 }, 1));
            using var rt = new FoxgloveRuntime(new CapturingTransport(), new SystemClock(), new DefaultSchemaRegistry());
            rt.Start("p91-rt", "127.0.0.1", 9191);
            Assert.Throws<ArgumentNullException>(() => rt.PublishRos2Cdr(1, null, 1));

            Assert.False(Ros2CdrSerializerRegistry.TryGetBySchemaName("foxglove_msgs/msg/Missing", out _));
            Assert.False(Ros2CdrSerializerRegistry.TrySerialize("foxglove_msgs/msg/Missing", new Foxglove.Log(), out _));
            Assert.Throws<InvalidOperationException>(() => Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/Log", new Foxglove.Color()));
            Assert.Throws<ArgumentException>(() => Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/CameraCalibration", new Foxglove.CameraCalibration()));
            Assert.Throws<ArgumentException>(() => Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/Odometry", new Foxglove.Odometry
            {
                Pose = new Foxglove.Pose { Position = new Foxglove.Vector3(), Orientation = new Foxglove.Quaternion { W = 1 } },
                LinearVelocity = new Foxglove.Vector3(),
                AngularVelocity = new Foxglove.Vector3()
            }));
            Assert.Throws<ArgumentException>(() => Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/LocationFix", new Foxglove.LocationFix()));

            var scene = new SceneUpdateMessage();
            scene.Entities.Add(new SceneEntity
            {
                FrameId = "world",
                Id = "s",
                Spheres = new List<SpherePrimitive> { new SpherePrimitive() }
            });
            Assert.Throws<NotSupportedException>(() => Ros2CdrSceneUpdateBuilder.Serialize(scene));
        }

        /// <summary>Encoding policy, bridge output policy, U2R2 framing, loopback TCP client, publisher, and runtime reconnect/stop contracts hold.</summary>
        [Fact]
        public void Ros2BridgePolicyFrameWriterLoopbackAndPublisherContractsHold()
        {
            Assert.Equal("cdr", Ros2BridgeMcapCodecs.MessageEncoding);
            Assert.Equal("ros2msg", Ros2BridgeMcapCodecs.SchemaEncoding);
            Assert.Equal(PublisherEffectiveEncoding.MsgPack,
                PublisherEncodingPolicy.Resolve(GlobalEncoding.MsgPack, false, PublisherEncodingOverride.Json, true, true, true).Effective);
            Assert.Equal(PublisherEffectiveEncoding.Unsupported,
                PublisherEncodingPolicy.Resolve(GlobalEncoding.MsgPack, false, PublisherEncodingOverride.Json, false, true, false).Effective);
            Assert.Equal(PublisherEffectiveEncoding.Json,
                PublisherEncodingPolicy.Resolve(GlobalEncoding.Protobuf, false, PublisherEncodingOverride.Json, true, false, false).Effective);

            Assert.Equal(Ros2BridgeEffectiveOutput.Disabled,
                Ros2BridgeOutputPolicy.Resolve(false, true, true, Ros2BridgeOutputOverride.Enabled, true).Effective);
            Assert.Equal(Ros2BridgeEffectiveOutput.Enabled,
                Ros2BridgeOutputPolicy.Resolve(true, false, true, Ros2BridgeOutputOverride.Enabled, true).Effective);
            Assert.Equal(Ros2BridgeEffectiveOutput.Disabled,
                Ros2BridgeOutputPolicy.Resolve(true, true, true, Ros2BridgeOutputOverride.Disabled, true).Effective);
            Assert.Equal(Ros2BridgeEffectiveOutput.Enabled,
                Ros2BridgeOutputPolicy.Resolve(true, true, false, Ros2BridgeOutputOverride.Disabled, true).Effective);
            Assert.Equal(Ros2BridgeEffectiveOutput.Unsupported,
                Ros2BridgeOutputPolicy.Resolve(true, true, true, Ros2BridgeOutputOverride.Enabled, false).Effective);

            var frame = new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/FrameTransform", "cdr", 1_700_094_000_000_000_000UL, 7, new byte[] { 0, 1, 0, 0, 9, 8, 7 });
            var wire = Ros2BridgeFrameWriter.Write(frame);
            Assert.Equal(new[] { (byte)'U', (byte)'2', (byte)'R', (byte)'2' }, wire.Take(4).ToArray());
            Assert.Equal((ushort)1, BitConverter.ToUInt16(wire, 4));
            Assert.Equal((ushort)0, BitConverter.ToUInt16(wire, 6));
            var hLen = checked((int)BitConverter.ToUInt32(wire, 8));
            var pLen = checked((int)BitConverter.ToUInt32(wire, 12));
            Assert.Equal(frame.PayloadMemory.Length, pLen);
            var hJson = JObject.Parse(Encoding.UTF8.GetString(wire, 16, hLen));
            Assert.Equal("publish", hJson["op"]?.ToString());
            Assert.Equal("/unity/tf", hJson["topic"]?.ToString());
            Assert.Equal(7UL, hJson["sequence"]?.Value<ulong>());
            Assert.Equal(frame.PayloadMemory.ToArray(), wire.Skip(16 + hLen).ToArray());

            Assert.Throws<ArgumentException>(() => new Ros2BridgeFrame("unity/tf", "foxglove_msgs/msg/FrameTransform", "cdr", 1, 1, new byte[] { 1 }));
            Assert.Throws<ArgumentException>(() => new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/Missing", "cdr", 1, 1, new byte[] { 1 }));
            Assert.Throws<ArgumentException>(() => new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/FrameTransform", "json", 1, 1, new byte[] { 1 }));
            Assert.Throws<ArgumentException>(() => new Ros2BridgeFrame("/unity/tf", "foxglove_msgs/msg/FrameTransform", "cdr", 1, 1, Array.Empty<byte>()));
            Assert.Throws<ArgumentException>(() => Ros2BridgeTcpClient.ValidateLoopbackHost("0.0.0.0"));
            Assert.Throws<ArgumentException>(() => Ros2BridgeTcpClient.ValidateLoopbackHost("192.168.1.10"));

            using (var server = new TcpListener(IPAddress.Loopback, 0))
            {
                server.Start();
                var port = ((IPEndPoint)server.LocalEndpoint).Port;
                var serverTask = Task.Run(() =>
                {
                    using var c = server.AcceptTcpClient();
                    c.ReceiveTimeout = 5000;
                    using var s = c.GetStream();
                    var fixedHdr = ReadExact(s, 16);
                    var hl = checked((int)BitConverter.ToUInt32(fixedHdr, 8));
                    var pl = checked((int)BitConverter.ToUInt32(fixedHdr, 12));
                    var hdr = JObject.Parse(Encoding.UTF8.GetString(ReadExact(s, hl)));
                    return (Topic: hdr["topic"]?.ToString(), Payload: ReadExact(s, pl));
                });
                try
                {
                    using (var client = new Ros2BridgeTcpClient())
                    {
                        client.Connect("127.0.0.1", port, 5000);
                        client.Send(frame, 5000);
                        Assert.True(serverTask.Wait(5000), "Loopback bridge server did not receive the frame in time.");
                        client.Disconnect();
                        Assert.False(client.IsConnected);
                    }
                }
                finally
                {
                    server.Stop();
                    if (!serverTask.IsCompleted)
                        serverTask.Wait(2000);
                }
                var received = serverTask.GetAwaiter().GetResult();
                Assert.Equal("/unity/tf", received.Topic);
                Assert.Equal(frame.PayloadMemory.ToArray(), received.PayloadMemory.ToArray());
            }

            var fakeSink = new FakeBridgeSink();
            var pub = new Ros2BridgePublisher(fakeSink);
            var tf = new Foxglove.FrameTransform { ParentFrameId = "w", ChildFrameId = "c", Translation = new Foxglove.Vector3(), Rotation = new Foxglove.Quaternion { W = 1 } };
            pub.Publish("/unity/tf", "foxglove_msgs/msg/FrameTransform", tf, 100UL);
            Assert.Single(fakeSink.Frames);
            Assert.Throws<InvalidOperationException>(() => pub.Publish("/unity/tf", "foxglove_msgs/msg/Missing", tf, 100UL));
            Assert.Throws<ArgumentNullException>(() => pub.Publish("/unity/tf", "foxglove_msgs/msg/FrameTransform", null, 100UL));

            var factory = new ReconnectingSinkFactory { FailConnects = 1 };
            using (var runtime = new Ros2BridgeRuntime("127.0.0.1", 8767, 8, 10, 100, factory.Create))
            {
                runtime.Start(enabled: true, autoConnect: false);
                Assert.False(runtime.TryEnqueue(frame, out var disabledReason));
                Assert.Contains("auto-connect is disabled", disabledReason, StringComparison.Ordinal);
                Assert.Equal(0, runtime.GetStatsSnapshot().DroppedFrames);
                runtime.Stop();
            }
            using (var runtime = new Ros2BridgeRuntime("127.0.0.1", 8767, 8, 10, 100, factory.Create))
            {
                runtime.Start(enabled: true, autoConnect: true);
                Assert.True(runtime.TryEnqueue(frame, out _));
                Assert.True(SpinWait.SpinUntil(() => runtime.GetStatsSnapshot().SentFrames == 1, 5000));
                Assert.Equal(0, runtime.GetStatsSnapshot().FailedFrames);
                runtime.Stop();
                Assert.True(factory.DisconnectedBeforeDispose);
            }
        }

        /// <summary>Topic normalization, portable QoS profiles, QoS frame headers, health report classification, and health codec hold.</summary>
        [Fact]
        public void Ros2BridgeTopicProfileQosHeaderAndHealthContractsHold()
        {
            Assert.True(Ros2BridgeTopicProfile.TryResolveRos2BridgeTopic("/robot1/", "/unity//point_cloud", "", out var prefixed, out _));
            Assert.Equal("/robot1/unity/point_cloud", prefixed);
            Assert.True(Ros2BridgeTopicProfile.TryResolveRos2BridgeTopic("/robot1", "/unity/point_cloud", "/lidar/front", out var overridden, out _));
            Assert.Equal("/lidar/front", overridden);
            Assert.False(Ros2BridgeTopicProfile.TryNormalizeRos2BridgeNamespace("robot1", out _, out _));
            Assert.False(Ros2BridgeTopicProfile.TryNormalizeRos2BridgeTopic("/", out _, out _));
            Assert.False(Ros2BridgeTopicProfile.TryResolveRos2BridgeTopic("", "/unity/bad topic", "", out _, out _));
            Assert.False(Ros2BridgeTopicProfile.IsValidRos2TopicName("/1sensor/data"));
            Assert.False(Ros2BridgeTopicProfile.IsValidRos2TopicName("/sensor/2data"));
            Assert.True(Ros2BridgeTopicProfile.IsValidRos2TopicName("/_sensor/data_2"));
            Assert.True(Ros2BridgeTopicProfile.IsValidRos2TopicName("/sensor/a2"));

            var sensor = TerunRos2QosProfileResolver.FromProfile(TerunQosProfile.SensorData);
            Assert.Equal(TerunQosReliability.BestEffort, sensor.Reliability);
            Assert.Equal(TerunQosDurability.Volatile, sensor.Durability);
            Assert.Equal(5, sensor.Depth);
            var invalid = TerunRos2QosProfileResolver.Resolve(TerunQosProfile.Default, false, default, false, default, false, TerunQosHistory.KeepAll, true, 1, true, TerunResolvedQos.Default);
            Assert.False(invalid.Success);
            Assert.Equal(TerunQosDiagnosticCode.DepthRequiresKeepLast, invalid.DiagnosticCode);

            var profiled = new Ros2BridgeFrame("/lidar/front", "foxglove_msgs/msg/PointCloud", "cdr", 100UL, 2, new byte[] { 0, 1, 0, 0, 2 }, TerunResolvedQos.SensorData);
            var profiledWire = Ros2BridgeFrameWriter.Write(profiled);
            var profiledHdr = JObject.Parse(Encoding.UTF8.GetString(profiledWire, 16, checked((int)BitConverter.ToUInt32(profiledWire, 8))));
            Assert.Equal("sensor_data", profiledHdr["profileName"]?.ToString());
            Assert.Equal("best_effort", profiledHdr["qos"]?["reliability"]?.ToString());

            var offline = new Ros2BridgeHealthRunner(new StubCommandRunner(true), new StubProbe(true), () => DateTimeOffset.FromUnixTimeMilliseconds(1)).Run(new Ros2BridgeHealthOptions(liveMode: false));
            Assert.Equal(Ros2BridgeHealthSummary.NeedsSetup, offline.Summary);
            Assert.Equal(7, offline.Checks.Count);
            Assert.Equal(Ros2BridgeHealthStatus.Pass, offline.Checks[0].Status);

            var ready = new Ros2BridgeHealthRunner(new StubCommandRunner(true), new StubProbe(true), () => DateTimeOffset.FromUnixTimeMilliseconds(1), () => "jazzy").Run(new Ros2BridgeHealthOptions(liveMode: true));
            Assert.Equal(Ros2BridgeHealthSummary.Ready, ready.Summary);
            var down = new Ros2BridgeHealthRunner(new StubCommandRunner(true), new StubProbe(false), () => DateTimeOffset.FromUnixTimeMilliseconds(1), () => "jazzy").Run(new Ros2BridgeHealthOptions(liveMode: true));
            Assert.Equal(Ros2BridgeHealthSummary.SidecarNotRunning, down.Summary);
            var wsl = new Ros2BridgeHealthRunner(new StubCommandRunner(false, launchFail: true), new StubProbe(true), () => DateTimeOffset.FromUnixTimeMilliseconds(1), () => "jazzy").Run(new Ros2BridgeHealthOptions(liveMode: true));
            Assert.Equal(Ros2BridgeHealthSummary.Ready, wsl.Summary);
            Assert.Equal(Ros2BridgeHealthStatus.Warning, wsl.Checks.Single(c => c.Id == "ros2.cli").Status);

            var pong = Ros2BridgeU2R2HealthCodec.ParseHealthPong(Ros2BridgeU2R2HealthCodec.WriteHealthPongForTests("req-1"), "req-1");
            Assert.Equal("ok", pong.Status);
            Assert.Throws<FormatException>(() => Ros2BridgeU2R2HealthCodec.ParseHealthPong(Ros2BridgeU2R2HealthCodec.WriteHealthPongForTests("wrong"), "req-1"));
        }

        /// <summary>Frame payload defensive copies, health cancellation, runtime Connect validation, newline rejection, and oversize errors hold.</summary>
        [Fact]
        public void Ros2BridgeFrameOwnershipCancellationConnectAndErrorContractsHold()
        {
            var originalPayload = new byte[] { 0, 1, 0, 0, 10, 20, 30, 40 };
            var frame = new Ros2BridgeFrame("/unity2foxglove/test", "foxglove_msgs/msg/Log", Ros2BridgeFrame.CdrEncoding, 123UL, 7UL, originalPayload);
#pragma warning disable CS0618
            var first = frame.Payload;
            var second = frame.Payload;
            Assert.NotSame(first, second);
            first[4] = 99;
            first[5] = 98;
            Assert.Equal(10, second[4]);
            Assert.Equal(originalPayload, frame.Payload);
#pragma warning restore CS0618

            var wire = Ros2BridgeFrameWriter.Write(frame);
            var headerLen = checked((int)BitConverter.ToUInt32(wire, 8));
            var payloadLen = checked((int)BitConverter.ToUInt32(wire, 12));
            Assert.Equal(originalPayload, wire.AsSpan(16 + headerLen, payloadLen).ToArray());

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var runner = new Ros2BridgeHealthRunner(new StubCommandRunner(true), new StubProbe(true), () => DateTimeOffset.FromUnixTimeMilliseconds(1));
            Assert.Throws<OperationCanceledException>(() => runner.Run(new Ros2BridgeHealthOptions(liveMode: false, cancellationToken: cts.Token)));

            using var runtime = new Ros2BridgeRuntime("127.0.0.1", 8767, 4, 100, 100, () => new FakeBridgeSink());
            Assert.Throws<InvalidOperationException>(() => runtime.Connect("127.0.0.1", 9999, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => runtime.Connect("127.0.0.1", 8767, 0));

            Assert.Throws<ArgumentException>(() => new Ros2BridgeFrame("/bad\ntopic", "foxglove_msgs/msg/Log", Ros2BridgeFrame.CdrEncoding, 1UL, 1UL, originalPayload));
            Assert.False(Ros2BridgeTopicProfile.TryNormalizeRos2BridgeNamespace("/ns\nfoo", out _, out _));

            var oversize = new Ros2BridgeFrame("/unity2foxglove/test", "foxglove_msgs/msg/Log", Ros2BridgeFrame.CdrEncoding, 1UL, 1UL, new byte[Ros2BridgeFrameWriter.MaxPayloadBytes + 1]);
            var oversizeEx = Assert.Throws<ArgumentException>(() => Ros2BridgeFrameWriter.Measure(oversize));
            Assert.Contains($"{Ros2BridgeFrameWriter.MaxPayloadBytes + 1} bytes", oversizeEx.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Phase 94 maximum", oversizeEx.Message, StringComparison.Ordinal);
        }

        /// <summary>Standard sensor_msgs PointCloud2, CompressedImage, and CameraInfo schemas resolve and register without changing the 43-entry Foxglove snapshot.</summary>
        [Fact]
        public void StandardSensorPointCloud2CompressedImageAndCameraInfoSchemasRegister()
        {
            Assert.Equal("foxglove_msgs/msg/PointCloud", Ros2CdrPointCloudBuilder.SchemaName);
            Assert.Equal(Ros2CdrPointCloudBuilder.SchemaName, Ros2PublisherSchemaNames.PointCloud);
            Assert.Equal("sensor_msgs/msg/PointCloud2", Ros2CdrSensorPointCloud2Builder.SchemaName);
            Assert.Equal("sensor_msgs/msg/CompressedImage", Ros2PublisherSchemaNames.SensorCompressedImage);
            Assert.Equal("sensor_msgs/msg/CameraInfo", Ros2PublisherSchemaNames.SensorCameraInfo);

            Assert.Equal(43, FoxgloveRos2MsgSchemaCatalog.SourceFileCount);
            Assert.Equal(43, FoxgloveRos2MsgSchemaCatalog.Entries.Count);

            Assert.True(FoxgloveRos2MsgSchemaCatalog.TryGet(Ros2PublisherSchemaNames.SensorPointCloud2, out var pc2Entry));
            Assert.Contains("sensor_msgs/PointField", pc2Entry.Content, StringComparison.Ordinal);
            Assert.Contains("MSG: sensor_msgs/PointField", pc2Entry.Content, StringComparison.Ordinal);

            Assert.True(FoxgloveRos2MsgSchemaCatalog.TryGet(Ros2PublisherSchemaNames.SensorCompressedImage, out var imgEntry));
            Assert.Contains("std_msgs/Header header", imgEntry.Content, StringComparison.Ordinal);
            Assert.Contains("uint8[] data", imgEntry.Content, StringComparison.Ordinal);

            Assert.True(FoxgloveRos2MsgSchemaCatalog.TryGet(Ros2PublisherSchemaNames.SensorCameraInfo, out var infoEntry));
            Assert.Contains("sensor_msgs/RegionOfInterest roi", infoEntry.Content, StringComparison.Ordinal);
            Assert.Contains("float64[9] k", infoEntry.Content, StringComparison.Ordinal);
            Assert.Contains("float64[12] p", infoEntry.Content, StringComparison.Ordinal);

            var registry = new DefaultSchemaRegistry();
            Ros2MsgSchemasSetup.RegisterSchemas(registry);
            Assert.True(registry.TryGetSchema(Ros2PublisherSchemaNames.SensorPointCloud2, "ros2msg", out var pc2Reg));
            Assert.Contains("std_msgs/Header", pc2Reg.Content, StringComparison.Ordinal);
            Assert.True(registry.TryGetSchema(Ros2PublisherSchemaNames.SensorCompressedImage, "ros2msg", out _));
            Assert.True(registry.TryGetSchema(Ros2PublisherSchemaNames.SensorCameraInfo, "ros2msg", out _));
        }

        /// <summary>Generated standard CDR writer and direct reader round-trip Log and reject trailing root bytes.</summary>
        [Fact]
        public void GeneratedStandardLogCdrRoundTripsAndRejectsTrailingBytes()
        {
            var expected = Ros2CdrSampleFactory.CreateLogSample();
            var payload = Ros2CdrGeneratedSerializers.Serialize(expected);
            Assert.True(Ros2CdrDeserializerRegistry.TryGetByClrType(typeof(global::Foxglove.Log), out var entry));
            Assert.Equal("foxglove_msgs/msg/Log", entry.SchemaName);
            Assert.Equal(expected, entry.Deserialize(payload));
            Assert.Throws<InvalidDataException>(() => entry.Deserialize(payload.Concat(new byte[] { 0xff }).ToArray()));
        }

        /// <summary>Full 30-byte SLAM PointCloud2 CDR preserves all eight PointField names, offsets, ROS datatypes, stride, data bytes, and is_dense.</summary>
        [Fact]
        public void SensorPointCloud2CdrPreservesFullEightFieldSlamLayout()
        {
            var frame = new PointCloudFrame
            {
                UnixNs = 1_700_000_123_456_789_012UL,
                FrameId = "os_lidar",
                EmitAbsoluteTimeNs = true
            };
            frame.Points.Add(new PointCloudPoint(1f, 2f, 3f) { Intensity = 0.5f, Reflectivity = 0.25f, Ring = 7, TimeOffsetSeconds = 0.001f });
            frame.Points.Add(new PointCloudPoint(4f, 5f, 6f) { Intensity = 0.75f, Reflectivity = 0.5f, Ring = 8, TimeOffsetSeconds = 0.002f });

            var packed = PointCloudPackedDataBuilder.Build(frame);
            Assert.Equal(30U, packed.PointStride);
            Assert.Equal(60, packed.Data.Length);

            var payload = Ros2CdrSensorPointCloud2Builder.Serialize(frame);
            var reader = new Ros2CdrReader(payload);
            Assert.Equal(1700000123, reader.ReadInt32());
            Assert.Equal(456789012U, reader.ReadUInt32());
            Assert.Equal("os_lidar", reader.ReadString());
            Assert.Equal(1U, reader.ReadUInt32());
            Assert.Equal(2U, reader.ReadUInt32());

            var fieldCount = checked((int)reader.ReadUInt32());
            var fields = Enumerable.Range(0, fieldCount)
                .Select(_ => (Name: reader.ReadString(), Offset: reader.ReadUInt32(), Datatype: reader.ReadUInt8(), Count: reader.ReadUInt32()))
                .ToArray();
            var expected = new (string Name, uint Offset, byte Datatype, uint Count)[]
            {
                ("x", 0U, 7, 1U),
                ("y", 4U, 7, 1U),
                ("z", 8U, 7, 1U),
                ("intensity", 12U, 7, 1U),
                ("reflectivity", 16U, 7, 1U),
                ("ring", 20U, 4, 1U),
                ("time_offset", 22U, 7, 1U),
                ("t", 26U, 6, 1U),
            };
            Assert.Equal(expected, fields);
            Assert.False(reader.ReadBool());
            Assert.Equal(30U, reader.ReadUInt32());
            Assert.Equal(60U, reader.ReadUInt32());
            Assert.Equal(packed.Data, reader.ReadByteArray());
            Assert.True(reader.ReadBool());
            Assert.Equal(0, reader.RemainingBytes);
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            var buf = new byte[count];
            var off = 0;
            while (off < count)
            {
                var n = stream.Read(buf, off, count - off);
                if (n <= 0) throw new EndOfStreamException();
                off += n;
            }
            return buf;
        }

        /// <summary>Full-schema WebSocket publish, MCAP recording, Replay pass-through, and BridgeFrameWriter product coverage hold.</summary>
        [Fact]
        public void Ros2FullSchemaWebSocketMcapAndReplayPassThroughHold()
        {
            const ulong sampleTimeNs = 1_700_093_000_000_000_000UL;
            var samples = Ros2CdrSerializerRegistry.Entries
                .Select(entry => (Topic: "/phase93/" + entry.ClrType.Name, entry.SchemaName, Payload: entry.Serialize(entry.CreateSample())))
                .ToList();
            Assert.Equal(FoxgloveRos2MsgSchemaCatalog.SourceFileCount, samples.Count);
            Assert.Equal(samples.Count, samples.Select(s => s.SchemaName).Distinct(StringComparer.Ordinal).Count());

            var requiredProductSchemas = new[]
            {
                "foxglove_msgs/msg/FrameTransform",
                "foxglove_msgs/msg/SceneUpdate",
                "foxglove_msgs/msg/CompressedImage",
                "foxglove_msgs/msg/CameraCalibration",
                "foxglove_msgs/msg/LaserScan",
                "foxglove_msgs/msg/PointCloud",
            };
            foreach (var schemaName in requiredProductSchemas)
                Assert.True(Ros2CdrSerializerRegistry.TryGetBySchemaName(schemaName, out _), "Missing product serializer: " + schemaName);

            foreach (var sample in samples)
            {
                var bridgeFrame = new Ros2BridgeFrame("/unity2foxglove/samples/test", sample.SchemaName, Ros2BridgeFrame.CdrEncoding, sampleTimeNs, 1UL, sample.Payload);
                Assert.True(Ros2BridgeFrameWriter.Write(bridgeFrame).Length > sample.Payload.Length, sample.SchemaName);
            }

            var registry = new DefaultSchemaRegistry();
            Ros2MsgSchemasSetup.RegisterSchemas(registry);

            var productTransport = new CapturingTransport();
            using (var runtime = new FoxgloveRuntime(productTransport, new SystemClock(), registry))
            {
                runtime.Start("ros2-product-boundary", "127.0.0.1", 9393);
                productTransport.Connect(1);
            }
            var serverInfo = productTransport.SentTexts.Select(JObject.Parse).First(o => o["op"]?.ToString() == "serverInfo");
            Assert.DoesNotContain("cdr", serverInfo["supportedEncodings"].Select(v => v.ToString()));

            var wsTransport = new CapturingTransport();
            using (var session = new FoxgloveSession("ros2-full-ws", wsTransport, schemaRegistry: registry))
            {
                session.EnableRos2BridgeSchemas();
                wsTransport.Connect(1);
                for (var i = 0; i < samples.Count; i++)
                {
                    var channelId = (uint)(i + 1);
                    session.RegisterRos2MsgSchemaChannel(channelId, samples[i].Topic, samples[i].SchemaName);
                    var advertised = (JObject)((JArray)JObject.Parse(wsTransport.LastBroadcastText)["channels"])[0];
                    Assert.Equal("cdr", advertised["encoding"]?.ToString());
                    Assert.Equal("ros2msg", advertised["schemaEncoding"]?.ToString());
                    Assert.Equal(samples[i].SchemaName, advertised["schemaName"]?.ToString());
                    wsTransport.ReceiveText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":" + (300 + i) + ",\"channelId\":" + channelId + "}]}");
                    session.PublishRos2Cdr(channelId, samples[i].Payload, sampleTimeNs + (ulong)i);
                }
            }
            Assert.Equal(samples.Count, wsTransport.SentBinaries.Count);

            var tempPath = Path.Combine(Path.GetTempPath(), "ros2_full_schemas_" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var file = File.Create(tempPath))
                using (var recorder = new McapRecorder(file, leaveOpen: true))
                using (var session = new FoxgloveSession("ros2-full-mcap", new CapturingTransport(), schemaRegistry: registry))
                {
                    session.SetRecorder(recorder);
                    for (var i = 0; i < samples.Count; i++)
                    {
                        var channelId = (uint)(i + 1);
                        session.RegisterRos2MsgSchemaChannel(channelId, samples[i].Topic, samples[i].SchemaName);
                        session.PublishRos2Cdr(channelId, samples[i].Payload, sampleTimeNs + (ulong)i);
                    }
                    session.SetRecorder(null);
                    recorder.Close();
                }

                using (var readStream = File.OpenRead(tempPath))
                using (var indexed = new McapIndexedReader(readStream, leaveOpen: true))
                {
                    Assert.Equal(samples.Count, indexed.Schemas.Count);
                    Assert.All(indexed.Schemas, s => Assert.Equal("ros2msg", s.Encoding));
                    Assert.Equal(samples.Count, indexed.Channels.Count);
                    Assert.All(indexed.Channels, c => Assert.Equal("cdr", c.MessageEncoding));
                    Assert.Equal(samples.Count, indexed.ReadMessages().Count);
                }

                var replayTransport = new CapturingTransport();
                using (var replayRuntime = new FoxgloveRuntime(replayTransport, new SystemClock(), new DefaultSchemaRegistry()))
                {
                    replayRuntime.EnableReplay(tempPath);
                    replayRuntime.Start("ros2-full-replay", "127.0.0.1", 9394);
                    var replayChannels = replayTransport.SentTexts
                        .Select(JObject.Parse)
                        .Where(o => o["op"]?.ToString() == "advertise")
                        .SelectMany(o => (JArray)o["channels"])
                        .Cast<JObject>()
                        .ToList();
                    Assert.Equal(samples.Count, replayChannels.Count);
                    Assert.All(replayChannels, c =>
                    {
                        Assert.Equal("cdr", c["encoding"]?.ToString());
                        Assert.Equal("ros2msg", c["schemaEncoding"]?.ToString());
                    });
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }

        private sealed class CapturingTransport : IFoxgloveTransport
        {
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public bool IsRunning { get; private set; }
            public string LastSentText;
            public string LastBroadcastText;
            public List<string> SentTexts { get; } = new List<string>();
            public List<byte[]> SentBinaries { get; } = new List<byte[]>();
            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) { LastBroadcastText = json; SentTexts.Add(json); }
            public void BroadcastBinary(byte[] data) => SentBinaries.Add(data);
            public void SendText(uint clientId, string json) { LastSentText = json; SentTexts.Add(json); }
            public void SendBinary(uint clientId, byte[] data) => SentBinaries.Add(data);
            public void Dispose() { }
            public void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
            public void ReceiveText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
        }

        private sealed class FakeBridgeSink : IRos2BridgeSink
        {
            public List<Ros2BridgeFrame> Frames { get; } = new List<Ros2BridgeFrame>();
            public bool IsConnected => true;
            public void Connect(string host, int port, int timeoutMs) { }
            public void Disconnect() { }
            public void Send(Ros2BridgeFrame frame, int timeoutMs) => Frames.Add(frame);
            public void Dispose() { }
        }

        private sealed class ReconnectingSinkFactory
        {
            public int FailConnects;
            public bool DisconnectedBeforeDispose;
            public IRos2BridgeSink Create() => new Sink(this);
            private sealed class Sink : IRos2BridgeSink
            {
                private readonly ReconnectingSinkFactory _owner;
                private bool _disconnected;
                public Sink(ReconnectingSinkFactory owner) => _owner = owner;
                public bool IsConnected { get; private set; }
                public void Connect(string host, int port, int timeoutMs)
                {
                    if (_owner.FailConnects-- > 0) throw new InvalidOperationException("transient");
                    IsConnected = true;
                }
                public void Send(Ros2BridgeFrame frame, int timeoutMs) { }
                public void Disconnect() { _disconnected = true; IsConnected = false; }
                public void Dispose() { _owner.DisconnectedBeforeDispose = _disconnected; IsConnected = false; }
            }
        }

        private sealed class StubCommandRunner : IRos2BridgeCommandRunner
        {
            private readonly bool _ok;
            private readonly bool _launchFail;
            public StubCommandRunner(bool ok, bool launchFail = false) { _ok = ok; _launchFail = launchFail; }
            public Ros2BridgeCommandResult Run(string exe, string args, int timeoutMs)
            {
                if (_launchFail) return new Ros2BridgeCommandResult(-1, "", "", false, "file not found", 1);
                if (!_ok) return new Ros2BridgeCommandResult(1, "", "missing", false, "", 1);
                var stdout = args.StartsWith("pkg prefix", StringComparison.Ordinal)
                    ? "/opt/ros/jazzy"
                    : args.StartsWith("interface package foxglove_msgs", StringComparison.Ordinal)
                        ? string.Join(Environment.NewLine, FoxgloveRos2MsgSchemaCatalog.Entries.Select(e => e.SchemaName))
                        : "ros2 help";
                return new Ros2BridgeCommandResult(0, stdout, "", false, "", 1);
            }
            public Ros2BridgeCommandResult Run(string exe, string args, int timeoutMs, CancellationToken ct) => Run(exe, args, timeoutMs);
        }

        private sealed class StubProbe : IRos2BridgeHealthProbe
        {
            private readonly bool _ok;
            public StubProbe(bool ok) => _ok = ok;
            public Ros2BridgeProbeResult Ping(string host, int port, int timeoutMs) =>
                _ok ? new Ros2BridgeProbeResult(true, "ok", "unity2foxglove_ros2_bridge", "0.1.0", 1)
                    : new Ros2BridgeProbeResult(false, "refused", durationMs: 1);
            public Ros2BridgeProbeResult Ping(string host, int port, int timeoutMs, CancellationToken ct) => Ping(host, port, timeoutMs);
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
