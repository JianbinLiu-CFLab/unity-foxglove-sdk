// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Regression coverage for ROS 2 schema canonicalization.

using System;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Schemas
{
    [Trait("Phase", "Module8")]
    [Trait("Domain", "Schemas")]
    public sealed class SchemaSerializationP3Tests
    {
        [Fact]
        public void EquivalentRos2MsgWhitespaceAndCommentsAreAccepted()
        {
            Assert.True(
                FoxgloveRos2MsgSchemaCatalog.TryGet(
                    "foxglove_msgs/msg/Log",
                    out var catalogEntry));
            var equivalent = "\uFEFF" + string.Join(
                    "\r\n",
                    catalogEntry.Content
                        .Split('\n')
                        .Select(line => line + "   "))
                + "\r\n   \r\n# generated trailing comment\r\n";

            var decoder = new McapRos2CdrTypedDecoderFactory().TryCreate(
                new McapSchema
                {
                    Name = catalogEntry.SchemaName,
                    Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding,
                    Data = Encoding.UTF8.GetBytes(equivalent)
                },
                new McapChannel { Topic = "/log", MessageEncoding = "cdr" });

            Assert.NotNull(decoder);
        }

        [Fact]
        public void RealRos2MsgFieldChangeIsRejected()
        {
            Assert.True(
                FoxgloveRos2MsgSchemaCatalog.TryGet(
                    "foxglove_msgs/msg/Log",
                    out var catalogEntry));
            var changed = catalogEntry.Content.Replace(
                "string message",
                "string changed_message",
                StringComparison.Ordinal);

            var decoder = new McapRos2CdrTypedDecoderFactory().TryCreate(
                new McapSchema
                {
                    Name = catalogEntry.SchemaName,
                    Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding,
                    Data = Encoding.UTF8.GetBytes(changed)
                },
                new McapChannel { Topic = "/log", MessageEncoding = "cdr" });

            Assert.Null(decoder);
        }

        [Fact]
        public void EmptyLegacySchemaDataRemainsNameGated()
        {
            Assert.True(
                FoxgloveRos2MsgSchemaCatalog.TryGet(
                    "foxglove_msgs/msg/Log",
                    out var catalogEntry));

            var decoder = new McapRos2CdrTypedDecoderFactory().TryCreate(
                new McapSchema
                {
                    Name = catalogEntry.SchemaName,
                    Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding,
                    Data = Array.Empty<byte>()
                },
                new McapChannel { Topic = "/log", MessageEncoding = "cdr" });

            Assert.NotNull(decoder);
        }

        [Fact]
        public void TypedFallbackCachesSchemaMatchBeforePayloadFailures()
        {
            Assert.True(
                FoxgloveRos2MsgSchemaCatalog.TryGet(
                    "foxglove_msgs/msg/Log",
                    out var catalogEntry));
            var schema = new McapSchema
            {
                Name = catalogEntry.SchemaName,
                Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding,
                Data = Encoding.UTF8.GetBytes(catalogEntry.Content)
            };
            var channel = new McapChannel { Topic = "/log", MessageEncoding = "cdr" };
            var decoder = new McapRos2CdrTypedDecoderFactory().TryCreate(schema, channel);
            var fallback = Assert.IsAssignableFrom<IMcapMessageDecoderFailureFallback>(decoder);

            schema.Data = Encoding.UTF8.GetBytes(catalogEntry.Content.Replace(
                "string message",
                "string changed_message",
                StringComparison.Ordinal));
            var recovered = fallback.DecodeFallback(new McapDataLoaderMessage
            {
                SchemaId = schema.Id,
                Topic = channel.Topic,
                MessageEncoding = channel.MessageEncoding,
                Data = new byte[] { 0x00, 0x01, 0x00, 0x00 }
            });

            Assert.True(Assert.IsType<Ros2CdrDiagnosticPayload>(recovered.Value).SchemaKnown);
        }

        [Fact]
        public void TypedFallbackUsesSchemaMetadataCapturedAtCreation()
        {
            Assert.True(
                FoxgloveRos2MsgSchemaCatalog.TryGet(
                    "foxglove_msgs/msg/Log",
                    out var catalogEntry));
            var schema = new McapSchema
            {
                Name = catalogEntry.SchemaName,
                Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding,
                Data = Encoding.UTF8.GetBytes(catalogEntry.Content)
            };
            var channel = new McapChannel { Topic = "/log", MessageEncoding = "cdr" };
            var decoder = new McapRos2CdrTypedDecoderFactory().TryCreate(schema, channel);
            var fallback = Assert.IsAssignableFrom<IMcapMessageDecoderFailureFallback>(decoder);

            schema.Name = "foxglove_msgs/msg/Changed";
            schema.Encoding = "jsonschema";
            var recovered = fallback.DecodeFallback(new McapDataLoaderMessage
            {
                SchemaId = schema.Id,
                Topic = channel.Topic,
                MessageEncoding = channel.MessageEncoding,
                Data = new byte[] { 0x00, 0x01, 0x00, 0x00 }
            });

            Assert.NotNull(recovered);
            var diagnostic = Assert.IsType<Ros2CdrDiagnosticPayload>(recovered.Value);
            Assert.Equal(catalogEntry.SchemaName, diagnostic.SchemaName);
            Assert.True(diagnostic.SchemaKnown);
        }

        [Fact]
        public void DiagnosticFactoryRejectsIncompatibleEncodingBeforeSchemaInspection()
        {
            var decoder = new McapRos2CdrDiagnosticDecoderFactory().TryCreate(
                new McapSchema
                {
                    Name = "foxglove_msgs/msg/Log",
                    Encoding = "jsonschema",
                    Data = new byte[1024 * 1024]
                },
                new McapChannel { Topic = "/log", MessageEncoding = "cdr" });

            Assert.Null(decoder);
        }

        [Fact]
        public void MergedDependencyChangeIsRejectedForTheSameSchemaName()
        {
            Assert.True(
                FoxgloveRos2MsgSchemaCatalog.TryGet(
                    "foxglove_msgs/msg/PoseInFrame",
                    out var catalogEntry));
            var changed = catalogEntry.Content.Replace(
                "MSG: geometry_msgs/Point\nfloat64 x",
                "MSG: geometry_msgs/Point\nfloat64 changed_x",
                StringComparison.Ordinal);
            Assert.NotEqual(catalogEntry.Content, changed);

            var decoder = new McapRos2CdrTypedDecoderFactory().TryCreate(
                new McapSchema
                {
                    Name = catalogEntry.SchemaName,
                    Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding,
                    Data = Encoding.UTF8.GetBytes(changed)
                },
                new McapChannel { Topic = "/pose", MessageEncoding = "cdr" });

            Assert.Null(decoder);
        }
    }
}
