// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Core schema catalog and FrameTransform and SceneUpdate wire shapes.

using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Schemas
{
    /// <summary>Verifies registered core schemas and serialized message fields.</summary>
    public sealed class CoreSchemaWireMessageTests
    {
        /// <summary>Core schemas are registered under their wire names with parseable JSON.</summary>
        [Theory]
        [InlineData("foxglove.FrameTransform")]
        [InlineData("foxglove.SceneUpdate")]
        [InlineData(FoxgloveSchemaDefinitions.LogSchemaName)]
        public void CoreSchemasRegisterParseableJson(string name)
        {
            var registry = new DefaultSchemaRegistry();
            FoxgloveSchemaDefinitions.RegisterCoreSchemas(registry);
            Assert.True(registry.TryGetSchema(name, out var schema));
            Assert.Equal("jsonschema", schema.Encoding);
            Assert.Contains(name, JObject.Parse(schema.Content).ToString(Formatting.None));
        }

        /// <summary>Frame transforms use the Foxglove snake-case frame identifiers.</summary>
        [Fact]
        public void FrameTransformSerializesWireFieldNames()
        {
            var transform = JObject.FromObject(new FrameTransformMessage
            {
                Timestamp = new FoxgloveTime { Sec = 1, Nsec = 2 },
                ParentFrameId = "world",
                ChildFrameId = "child",
                Translation = new FoxgloveVector3 { X = 1, Y = 2, Z = 3 },
                Rotation = new FoxgloveQuaternion { W = 1 }
            });

            Assert.Equal("world", (string)transform["parent_frame_id"]);
            Assert.Equal("child", (string)transform["child_frame_id"]);
            Assert.Equal(1.0, (double)transform["translation"]["x"]);
            Assert.Equal(1.0, (double)transform["rotation"]["w"]);
        }

        /// <summary>Scene primitives are arrays and deletions live on the enclosing update.</summary>
        [Fact]
        public void SceneUpdatePreservesPrimitiveArraysAndNumericDeletionType()
        {
            var scene = JObject.FromObject(new SceneUpdateMessage
            {
                Entities = new List<SceneEntity>
                {
                    new SceneEntity
                    {
                        Id = "e1",
                        FrameId = "unity_world",
                        Timestamp = new FoxgloveTime { Sec = 1 },
                        Lifetime = new FoxgloveDuration(),
                        Cubes = new List<CubePrimitive>
                        {
                            new CubePrimitive
                            {
                                Size = new FoxgloveVector3 { X = 1, Y = 1, Z = 1 },
                                Pose = new FoxglovePose { Orientation = new FoxgloveQuaternion { W = 1 } },
                                Color = new FoxgloveColor { G = 1, A = 1 }
                            }
                        }
                    }
                },
                Deletions = new List<SceneEntityDeletion>
                {
                    new SceneEntityDeletion { Type = SceneEntityDeletionType.All, Id = "test", Timestamp = new FoxgloveTime { Sec = 1 } }
                }
            });

            var entity = Assert.Single(Assert.IsType<JArray>(scene["entities"]));
            Assert.Equal("e1", (string)entity["id"]);
            Assert.Equal("unity_world", (string)entity["frame_id"]);
            Assert.Null(entity["deletions"]);
            foreach (var field in new[] { "arrows", "cubes", "spheres", "cylinders", "lines", "triangles", "texts", "models", "metadata" })
                Assert.IsType<JArray>(entity[field]);
            Assert.Equal(1.0, (double)Assert.Single((JArray)entity["cubes"])["size"]["x"]);
            var deletion = Assert.Single(Assert.IsType<JArray>(scene["deletions"]));
            Assert.Equal(JTokenType.Integer, deletion["type"].Type);
            Assert.Equal(1, (int)deletion["type"]);
        }
    }
}
