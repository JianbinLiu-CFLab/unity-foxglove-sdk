// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Runtime behavior tests for SystemInfo schema, identity pose mutability, ProtobufSchemaRegistry, and CameraCalibration auto intrinsics.

using System;
using System.Collections.Generic;
using Foxglove.Schemas;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    public sealed class SchemaBuilderBehaviorTests
    {
        [Fact]
        public void SystemInfoSchemaDefinitionIncludesTelemetryFields()
        {
            Assert.Equal("unity2foxglove.SystemInfo", FoxgloveSchemaDefinitions.SystemInfoSchemaName);

            var registry = new DefaultSchemaRegistry();
            FoxgloveSchemaDefinitions.RegisterCoreSchemas(registry);
            Assert.True(registry.TryGetSchema(FoxgloveSchemaDefinitions.SystemInfoSchemaName, out var definition));

            var schema = JObject.Parse(definition.Content);
            var properties = Assert.IsType<JObject>(schema["properties"]);
            foreach (var field in new[]
                     {
                         "timestamp", "frameTimeMs", "fps", "gcMemoryMB", "monoUsedMemoryMB",
                         "totalAllocatedMemoryMB", "totalReservedMemoryMB", "systemMemorySizeMB",
                         "processorCount", "processorType", "graphicsDeviceName",
                         "graphicsMemorySizeMB", "platform", "unityVersion"
                     })
            {
                Assert.True(properties.ContainsKey(field), "Missing SystemInfo schema property: " + field);
            }
        }

        [Fact]
        public void ProtoBuilderUtilIdentityPosesReturnFreshMutableInstances()
        {
            var jsonA = FoxgloveProtoBuilderUtil.JsonIdentityPose();
            var jsonB = FoxgloveProtoBuilderUtil.JsonIdentityPose();
            Assert.False(ReferenceEquals(jsonA, jsonB));
            jsonA.Position.X = 42.0;
            jsonA.Orientation.W = 0.0;
            Assert.Equal(0.0, jsonB.Position.X);
            Assert.Equal(1.0, jsonB.Orientation.W);

            var protoA = FoxgloveProtoBuilderUtil.ProtoIdentityPose();
            var protoB = FoxgloveProtoBuilderUtil.ProtoIdentityPose();
            Assert.False(ReferenceEquals(protoA, protoB));
            protoA.Position.X = 99.0;
            protoA.Orientation.W = 0.0;
            Assert.Equal(0.0, protoB.Position.X);
            Assert.Equal(1.0, protoB.Orientation.W);
        }

        [Fact]
        public void ProtobufSchemaRegistryRegistersIntoProvidedSchemaRegistry()
        {
            Assert.Equal("Foxglove.Schemas", typeof(ProtobufSchemaRegistry).Namespace);

            var inner = new TrackingSchemaRegistry();
            var protoRegistry = ProtobufSchemaRegistryLoader.FromDefault(inner);
            Assert.NotNull(protoRegistry);
            protoRegistry.RegisterAll();
            Assert.True(inner.RegisteredCount > 0);
        }

        [Fact]
        public void CameraCalibrationBuilderProducesAutoIntrinsicsForJsonAndProtobuf()
        {
            var json = CameraCalibrationMessageBuilder.CreateAutoIntrinsics(1_000_000_000UL, "cam", 640, 480, 60.0);
            var proto = CameraCalibrationMessageBuilder.CreateAutoIntrinsicsProtobuf(1_000_000_000UL, "cam", 640, 480, 60.0);

            Assert.Equal(640U, proto.Width);
            Assert.Equal(480U, proto.Height);
            Assert.Equal("cam", proto.FrameId);
            Assert.Equal("plumb_bob", proto.DistortionModel);
            Assert.Equal(9, proto.K.Count);
            Assert.Equal(9, proto.R.Count);
            Assert.Equal(12, proto.P.Count);
            Assert.Equal(json.K[0], proto.K[0], 6);
            Assert.Equal(json.K[2], proto.K[2], 6);
            Assert.Equal(json.K[4], proto.K[4], 6);
            Assert.Equal(json.K[5], proto.K[5], 6);
        }

        private sealed class TrackingSchemaRegistry : ISchemaRegistry
        {
            private readonly Dictionary<string, SchemaEntry> _schemas = new(StringComparer.Ordinal);
            public int RegisteredCount => _schemas.Count;

            public void Register(SchemaEntry entry)
                => _schemas[entry.Name] = entry;

            public bool TryGetSchema(string name, out SchemaEntry entry)
                => _schemas.TryGetValue(name, out entry);
        }
    }
}
