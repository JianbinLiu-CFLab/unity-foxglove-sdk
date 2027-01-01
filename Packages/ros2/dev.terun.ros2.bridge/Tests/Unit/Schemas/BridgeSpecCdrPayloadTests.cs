// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Schemas;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Schemas
{
    /// <summary>Verifies Ros2CdrWriter and ROS 2 message CDR builders against payload.cdr spec vectors.</summary>
    public sealed class BridgeSpecCdrPayloadTests
    {
        [Fact]
        public void AllDeclaredCdrPayloadVectorsPass()
        {
            var vectors = BridgeSpecVectorLoader.LoadActiveVectors("payload.cdr");
            Assert.NotEmpty(vectors);

            var executed = 0;
            foreach (var vector in vectors)
            {
                Assert.Equal("bytes", vector.Level);
                var kind = vector.Input.Value<string>("kind");
                byte[] actual;
                if (string.Equals(kind, "primitives", StringComparison.Ordinal))
                    actual = EncodePrimitives((JArray)vector.Input["ops"]);
                else if (string.Equals(kind, "ros2-message", StringComparison.Ordinal))
                    actual = EncodeRos2Message(vector.Input);
                else
                    throw new InvalidOperationException($"Unrecognized payload.cdr kind '{kind}' on '{vector.Id}'.");

                var actualHex = Convert.ToHexString(actual).ToLowerInvariant();
                var expectedHex = vector.Expected.Value<string>("hex");
                Assert.True(string.Equals(expectedHex, actualHex, StringComparison.Ordinal), $"{vector.Id}: expected={expectedHex}, actual={actualHex}");
                executed++;
            }

            Assert.Equal(vectors.Count, executed);
            Assert.True(executed > 0);
        }

        private static byte[] EncodePrimitives(JArray ops)
        {
            var writer = new Ros2CdrWriter();
            foreach (var item in ops)
            {
                var op = (JObject)item;
                var typeName = op.Value<string>("type");
                var valueToken = op["value"];
                switch (typeName)
                {
                    case "bool":
                        writer.WriteBool(valueToken.Value<bool>());
                        break;
                    case "uint8":
                        writer.WriteUInt8(valueToken.Value<byte>());
                        break;
                    case "int16":
                        writer.WriteInt16(valueToken.Value<short>());
                        break;
                    case "uint16":
                        writer.WriteUInt16(valueToken.Value<ushort>());
                        break;
                    case "int32":
                        writer.WriteInt32(valueToken.Value<int>());
                        break;
                    case "uint32":
                        writer.WriteUInt32(valueToken.Value<uint>());
                        break;
                    case "i64":
                        writer.WriteInt64(long.Parse(valueToken.Value<string>(), CultureInfo.InvariantCulture));
                        break;
                    case "u64":
                        writer.WriteUInt64(ulong.Parse(valueToken.Value<string>(), CultureInfo.InvariantCulture));
                        break;
                    case "float32":
                        writer.WriteFloat32((float)ParseSpecialDouble(valueToken));
                        break;
                    case "float64":
                        writer.WriteFloat64(ParseSpecialDouble(valueToken));
                        break;
                    case "string":
                        writer.WriteString(valueToken.Value<string>());
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported CDR primitive op '{typeName}'.");
                }
            }
            return writer.ToArray();
        }

        private static byte[] EncodeRos2Message(JObject input)
        {
            var schemaName = input.Value<string>("schemaName");
            var sampleTimeNs = BridgeSpecVectorLoader.ParseU64String(input, "sampleTimeNs");
            switch (schemaName)
            {
                case Ros2CdrFrameTransformBuilder.SchemaName:
                {
                    var t = BridgeSpecVectorLoader.ReadDoubleArray(input["translation"]);
                    var q = BridgeSpecVectorLoader.ReadDoubleArray(input["rotationXyzw"]);
                    return Ros2CdrFrameTransformBuilder.Serialize(new FrameTransformMessage
                    {
                        Timestamp = FoxgloveTimeUtil.ToFoxgloveTime(sampleTimeNs),
                        ParentFrameId = input.Value<string>("parentFrameId"),
                        ChildFrameId = input.Value<string>("childFrameId"),
                        Translation = new FoxgloveVector3 { X = t[0], Y = t[1], Z = t[2] },
                        Rotation = new FoxgloveQuaternion { X = q[0], Y = q[1], Z = q[2], W = q[3] }
                    });
                }
                case Ros2CdrSceneUpdateBuilder.SchemaName:
                {
                    var size = BridgeSpecVectorLoader.ReadDoubleArray(input["cubeSize"]);
                    var color = BridgeSpecVectorLoader.ReadDoubleArray(input["cubeColorRgba"]);
                    return Ros2CdrSceneUpdateBuilder.Serialize(new SceneUpdateMessage
                    {
                        Entities = new List<SceneEntity>
                        {
                            new SceneEntity
                            {
                                Id = input.Value<string>("entityId"),
                                FrameId = input.Value<string>("frameId"),
                                Timestamp = FoxgloveTimeUtil.ToFoxgloveTime(sampleTimeNs),
                                Lifetime = new FoxgloveDuration(),
                                Cubes = new List<CubePrimitive>
                                {
                                    new CubePrimitive
                                    {
                                        Pose = new FoxglovePose
                                        {
                                            Position = new FoxgloveVector3(),
                                            Orientation = new FoxgloveQuaternion { W = 1 }
                                        },
                                        Size = new FoxgloveVector3 { X = size[0], Y = size[1], Z = size[2] },
                                        Color = new FoxgloveColor { R = color[0], G = color[1], B = color[2], A = color[3] }
                                    }
                                }
                            }
                        }
                    });
                }
                case Ros2CdrCompressedImageBuilder.SchemaName:
                    return Ros2CdrCompressedImageBuilder.Serialize(
                        sampleTimeNs,
                        input.Value<string>("frameId"),
                        BridgeSpecVectorLoader.ParseHex(input.Value<string>("dataHex")),
                        input.Value<string>("format"));
                case Ros2CdrCameraCalibrationBuilder.SchemaName:
                    return Ros2CdrCameraCalibrationBuilder.Serialize(
                        sampleTimeNs,
                        input.Value<string>("frameId"),
                        input.Value<uint>("width"),
                        input.Value<uint>("height"),
                        input.Value<string>("distortionModel"),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["d"]),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["k"]),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["r"]),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["p"]));
                case Ros2CdrSensorCompressedImageBuilder.SchemaName:
                    return Ros2CdrSensorCompressedImageBuilder.Serialize(
                        sampleTimeNs,
                        input.Value<string>("frameId"),
                        BridgeSpecVectorLoader.ParseHex(input.Value<string>("dataHex")),
                        input.Value<string>("format"));
                case Ros2CdrSensorCameraInfoBuilder.SchemaName:
                    return Ros2CdrSensorCameraInfoBuilder.Serialize(
                        sampleTimeNs,
                        input.Value<string>("frameId"),
                        input.Value<uint>("width"),
                        input.Value<uint>("height"),
                        input.Value<string>("distortionModel"),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["d"]),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["k"]),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["r"]),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["p"]));
                case Ros2CdrLaserScanBuilder.SchemaName:
                    return Ros2CdrLaserScanBuilder.Serialize(
                        sampleTimeNs,
                        input.Value<string>("frameId"),
                        input.Value<double>("startAngle"),
                        input.Value<double>("endAngle"),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["ranges"]),
                        BridgeSpecVectorLoader.ReadDoubleArray(input["intensities"]));
                case Ros2CdrPointCloudBuilder.SchemaName:
                    return Ros2CdrPointCloudBuilder.Serialize(BuildPointCloudFrame(sampleTimeNs, input));
                case Ros2CdrSensorPointCloud2Builder.SchemaName:
                    return Ros2CdrSensorPointCloud2Builder.Serialize(BuildPointCloudFrame(sampleTimeNs, input));
                case Ros2CdrCompressedPointCloudBuilder.SchemaName:
                    return Ros2CdrCompressedPointCloudBuilder.Serialize(
                        new PointCloudFrame { UnixNs = sampleTimeNs, FrameId = input.Value<string>("frameId") },
                        BridgeSpecVectorLoader.ParseHex(input.Value<string>("dataHex")),
                        input.Value<string>("format"));
                default:
                    throw new InvalidOperationException($"Unsupported CDR schema '{schemaName}'.");
            }
        }

        private static PointCloudFrame BuildPointCloudFrame(ulong sampleTimeNs, JObject input)
        {
            var frame = new PointCloudFrame { UnixNs = sampleTimeNs, FrameId = input.Value<string>("frameId") };
            foreach (var ptToken in (JArray)input["points"])
            {
                var pt = BridgeSpecVectorLoader.ReadDoubleArray(ptToken);
                frame.Points.Add(new PointCloudPoint((float)pt[0], (float)pt[1], (float)pt[2]) { Intensity = (float)pt[3] });
            }
            return frame;
        }

        private static double ParseSpecialDouble(JToken token)
        {
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer)
                return token.Value<double>();
            var text = token.Value<string>()?.ToLowerInvariant();
            if (text == "-0.0") return -0.0d;
            if (text == "+inf" || text == "inf" || text == "+infinity" || text == "infinity") return double.PositiveInfinity;
            if (text == "-inf" || text == "-infinity") return double.NegativeInfinity;
            throw new InvalidOperationException($"Unsupported CDR float marker '{text}'.");
        }
    }
}
