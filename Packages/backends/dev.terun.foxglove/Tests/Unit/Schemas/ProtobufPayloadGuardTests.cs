// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: ProtobufPayloadGuard bomb rejection and bundled schema acceptance tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System;
using Foxglove;
using Google.Protobuf;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Schemas")]
    public sealed class ProtobufPayloadGuardTests
    {
        [Fact]
                public void ProtobufPayloadGuard_RejectsOversizedPayloadAndRepeatedElementBomb()
                {
                    var oversized = new byte[1024];
                    Assert.Throws<InvalidDataException>(() =>
                        ProtobufPayloadGuard.ValidatePayload(oversized, maxBytes: 512, maxElements: 100));

                    // 500 empty length-delimited repeated elements (tag 0x0A, length 0x00) in 1000 bytes.
                    var bomb = new byte[1000];
                    for (var i = 0; i < bomb.Length; i += 2)
                    {
                        bomb[i] = 0x0A;
                        bomb[i + 1] = 0x00;
                    }

                    Assert.Throws<InvalidDataException>(() =>
                        ProtobufPayloadGuard.ValidatePayload(bomb, maxBytes: 4096, maxElements: 100));
                }

        [Fact]
                public void ProtobufPayloadGuard_AcceptsRealisticSensorPayloadsAndNestedMcapMessages()
                {
                    // Realistic JPEG-framed CompressedImage (SOI/APP0/JFIF/.../EOI).
                    var imageBytes = new byte[256 * 1024];
                    imageBytes[0] = 0xFF; imageBytes[1] = 0xD8; imageBytes[2] = 0xFF; imageBytes[3] = 0xE0;
                    imageBytes[4] = 0x00; imageBytes[5] = 0x10;
                    Encoding.ASCII.GetBytes("JFIF\0").CopyTo(imageBytes, 6);
                    for (var i = 16; i < imageBytes.Length - 2; i++)
                        imageBytes[i] = (byte)((i * 31 + 17) & 0xFF);
                    imageBytes[imageBytes.Length - 2] = 0xFF; imageBytes[imageBytes.Length - 1] = 0xD9;

                    var compressedImage = new CompressedImage
                    {
                        FrameId = "camera_rgb",
                        Format = "jpeg",
                        Data = ByteString.CopyFrom(imageBytes)
                    };
                    var rawImage = compressedImage.ToByteArray();
                    ProtobufPayloadGuard.ValidatePayload(rawImage);
                    var parsedImage = Assert.IsType<CompressedImage>(
                        ReplayProtobufParser.Parse("Foxglove.CompressedImage", rawImage));
                    Assert.Equal(imageBytes.Length, parsedImage.Data.Length);

                    // Opaque binary bytes starting with valid protobuf tags followed by non-protobuf bytes
                    // must not false-positive even under a tight element budget.
                    var deceptiveBlob = new byte[1002];
                    for (var i = 0; i < 1000; i += 2)
                    {
                        deceptiveBlob[i] = 0x08;
                        deceptiveBlob[i + 1] = 0x01;
                    }
                    deceptiveBlob[1000] = 0xFF;
                    deceptiveBlob[1001] = 0xFF;
                    var deceptiveImage = new CompressedImage
                    {
                        FrameId = "camera_blob",
                        Format = "jpeg",
                        Data = ByteString.CopyFrom(deceptiveBlob)
                    }.ToByteArray();
                    ProtobufPayloadGuard.ValidatePayload(deceptiveImage, maxBytes: 4096, maxElements: 100);

                    // Real IEEE-754 float32 XYZI PointCloud (8,192 points * 16 bytes = 128 KiB).
                    var cloudBytes = new byte[8192 * 16];
                    for (var pt = 0; pt < 8192; pt++)
                    {
                        var off = pt * 16;
                        BitConverter.GetBytes(pt * 0.01f).CopyTo(cloudBytes, off);
                        BitConverter.GetBytes((pt % 64) * 0.05f).CopyTo(cloudBytes, off + 4);
                        BitConverter.GetBytes(1.5f).CopyTo(cloudBytes, off + 8);
                        BitConverter.GetBytes(0.75f).CopyTo(cloudBytes, off + 12);
                    }
                    var pointCloud = new PointCloud
                    {
                        FrameId = "lidar_top",
                        PointStride = 16,
                        Pose = new Pose
                        {
                            Position = new Vector3 { X = 1, Y = 2, Z = 3 },
                            Orientation = new Quaternion { W = 1 }
                        },
                        Data = ByteString.CopyFrom(cloudBytes)
                    };
                    pointCloud.Fields.Add(new PackedElementField { Name = "x", Offset = 0, Type = PackedElementField.Types.NumericType.Float32 });
                    pointCloud.Fields.Add(new PackedElementField { Name = "y", Offset = 4, Type = PackedElementField.Types.NumericType.Float32 });
                    pointCloud.Fields.Add(new PackedElementField { Name = "z", Offset = 8, Type = PackedElementField.Types.NumericType.Float32 });
                    pointCloud.Fields.Add(new PackedElementField { Name = "intensity", Offset = 12, Type = PackedElementField.Types.NumericType.Float32 });

                    var rawCloud = pointCloud.ToByteArray();
                    ProtobufPayloadGuard.ValidatePayload(rawCloud);
                    var parsedCloud = Assert.IsType<PointCloud>(
                        ReplayProtobufParser.Parse("Foxglove.PointCloud", rawCloud));
                    Assert.Equal(cloudBytes.Length, parsedCloud.Data.Length);
                    Assert.Equal(4, parsedCloud.Fields.Count);

                    // Complex nested SceneUpdate round-tripped through a real MCAP file.
                    var scene = new SceneUpdate();
                    var entity = new SceneEntity { Id = "robot-1", FrameId = "map" };
                    entity.Metadata.Add(new Foxglove.KeyValuePair { Key = "source", Value = "replay" });
                    entity.Cubes.Add(new CubePrimitive
                    {
                        Pose = new Pose
                        {
                            Position = new Vector3 { X = 1, Y = 2, Z = 3 },
                            Orientation = new Quaternion { W = 1 }
                        },
                        Size = new Vector3 { X = 0.5, Y = 0.5, Z = 0.5 },
                        Color = new Color { R = 0.2, G = 0.6, B = 0.9, A = 1.0 }
                    });
                    scene.Entities.Add(entity);

                    using var ms = new MemoryStream();
                    using (var recorder = new McapRecorder(ms, new ConsoleLogger(), leaveOpen: true))
                    {
                        recorder.AddChannel(1, "/scene", "protobuf", "foxglove.SceneUpdate", "protobuf", string.Empty);
                        recorder.WriteMessage(1, 1000UL, scene.ToByteArray());
                        recorder.Close();
                    }
                    ms.Position = 0;
                    using var reader = new McapIndexedReader(ms, leaveOpen: true);
                    var msg = Assert.Single(reader.ReadMessages());
                    var parsedScene = Assert.IsType<SceneUpdate>(
                        ReplayProtobufParser.Parse("Foxglove.SceneUpdate", msg.Data));
                    Assert.Equal("robot-1", Assert.Single(parsedScene.Entities).Id);
                }

        [Fact]
                public void ProtobufPayloadGuard_AcceptsAllBundledSchemas()
                {
                    var samples = FoxgloveProtoSampleFactory.CreateAll();
                    Assert.NotEmpty(samples);

                    foreach (var sample in samples)
                    {
                        var raw = sample.Message.ToByteArray();
                        ProtobufPayloadGuard.ValidatePayload(raw);
                        var parsed = Assert.IsAssignableFrom<IMessage>(
                            ReplayProtobufParser.Parse(sample.CatalogEntry.ClrType.FullName, raw));
                        Assert.Equal(sample.Message, parsed);
                    }
                }
    }
}
