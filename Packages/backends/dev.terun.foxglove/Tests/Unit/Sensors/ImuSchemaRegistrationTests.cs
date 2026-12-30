// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: The unity2foxglove.Imu protobuf schema registers from its descriptor set.

using Foxglove.Schemas;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>Registration of the virtual IMU protobuf schema through the protobuf registry loader.</summary>
    [Trait("Domain", "Sensors")]
    public sealed class ImuSchemaRegistrationTests
    {
        [Fact]
        public void ImuSchemaRegistersFromDescriptorSetAndReRegistersIdempotently()
        {
            var schemaRegistry = new DefaultSchemaRegistry();
            var protoRegistry = ProtobufSchemaRegistryLoader.FromBytes(ImuSchema.FileDescriptorSetData, schemaRegistry);
            protoRegistry.RegisterAll();

            Assert.True(schemaRegistry.TryGetSchema(ImuSchema.SchemaName, "protobuf", out var schema),
                "138D-1: unity2foxglove.Imu is registered from ImuSchema");
            Assert.True(schema.RawContent != null && schema.RawContent.Length > 0,
                "138D-2: unity2foxglove.Imu schema bytes are present");
            Assert.True(protoRegistry.GetFileDescriptorSet(ImuSchema.SchemaName) != null,
                "138D-3: Imu descriptor subset is retrievable from protobuf registry");

            protoRegistry.RegisterAll();
            Assert.True(schemaRegistry.TryGetSchema(ImuSchema.SchemaName, "protobuf", out _),
                "138D-4: duplicate schema registration is idempotent");
        }
    }
}
