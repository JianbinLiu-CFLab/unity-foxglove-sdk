// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Verifies ROS 2 Bridge message codec registration, encoding parity, and fail-closed behavior.

using System;
using Google.Protobuf.WellKnownTypes;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Terun
{
    public sealed class Ros2BridgeMessageCodecTests
    {
        [Fact]
        public void RegisteredCodecEncodesSupportedProtobufIdenticallyToRegistry()
        {
            var previous = Ros2BridgeMessageCodec.Current;
            try
            {
                Ros2BridgeGeneratedMessageCodec.Register();
                var log = new Foxglove.Log
                {
                    Timestamp = Timestamp.FromDateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(1700000000)),
                    Level = Foxglove.Log.Types.Level.Info,
                    Message = "bridge-codec-parity",
                    Name = "unit-test",
                    File = "Ros2BridgeMessageCodecTests.cs",
                    Line = 42u
                };
                var expected = Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/Log", log);

                Assert.Equal("cdr", Ros2BridgeMessageCodec.MessageEncoding);
                Assert.Equal("ros2msg", Ros2BridgeMessageCodec.SchemaEncoding);
                Assert.True(Ros2BridgeMessageCodec.SupportsProtobufType(typeof(Foxglove.Log)));
                Assert.True(Ros2BridgeMessageCodec.TryEncodeProtobuf(
                    "foxglove.Log",
                    log,
                    out var schemaName,
                    out var payload,
                    out var reason));
                Assert.Equal("foxglove_msgs/msg/Log", schemaName);
                Assert.Equal(expected, payload);
                Assert.Equal(string.Empty, reason);

                var factories = Ros2BridgeMessageCodec.CreateMcapDecoderFactories();
                Assert.Equal(2, factories.Count);
                Assert.IsType<McapRos2CdrTypedDecoderFactory>(factories[0]);
                Assert.IsType<McapRos2CdrDiagnosticDecoderFactory>(factories[1]);
            }
            finally
            {
                Ros2BridgeMessageCodec.Current = previous;
            }
        }

        [Fact]
        public void RegisteredCodecRejectsLogicalSchemaMismatchWithExactReason()
        {
            var previous = Ros2BridgeMessageCodec.Current;
            try
            {
                Ros2BridgeGeneratedMessageCodec.Register();
                var log = new Foxglove.Log { Message = "mismatch" };

                Assert.False(Ros2BridgeMessageCodec.TryEncodeProtobuf(
                    "Foxglove.FrameTransform",
                    log,
                    out var schemaName,
                    out var payload,
                    out var reason));
                Assert.Null(schemaName);
                Assert.Null(payload);
                Assert.Equal(
                    "Logical schema 'Foxglove.FrameTransform' does not match protobuf CLR type 'Foxglove.Log' or descriptor 'foxglove.Log'.",
                    reason);
            }
            finally
            {
                Ros2BridgeMessageCodec.Current = previous;
            }
        }

        [Fact]
        public void RegisteredCodecRejectsUnsupportedProtobufTypeWithExactReason()
        {
            var previous = Ros2BridgeMessageCodec.Current;
            try
            {
                Ros2BridgeGeneratedMessageCodec.Register();
                var unsupported = new Empty();

                Assert.False(Ros2BridgeMessageCodec.SupportsProtobufType(typeof(Empty)));
                Assert.False(Ros2BridgeMessageCodec.TryEncodeProtobuf(
                    "google.protobuf.Empty",
                    unsupported,
                    out var schemaName,
                    out var payload,
                    out var reason));
                Assert.Null(schemaName);
                Assert.Null(payload);
                Assert.Equal(
                    "ROS2 Bridge has no ordinary mapping for protobuf schema 'google.protobuf.Empty'.",
                    reason);
            }
            finally
            {
                Ros2BridgeMessageCodec.Current = previous;
            }
        }

        [Fact]
        public void UnregisteredCodecFailsClosedWithoutThrowing()
        {
            var previous = Ros2BridgeMessageCodec.Current;
            try
            {
                Ros2BridgeMessageCodec.Current = null;

                Assert.False(Ros2BridgeMessageCodec.SupportsProtobufType(typeof(Foxglove.Log)));
                Assert.False(Ros2BridgeMessageCodec.TryEncodeProtobuf(
                    "foxglove.Log",
                    new Foxglove.Log(),
                    out var schemaName,
                    out var payload,
                    out var reason));
                Assert.Null(schemaName);
                Assert.Null(payload);
                Assert.False(string.IsNullOrWhiteSpace(reason));
                Assert.Empty(Ros2BridgeMessageCodec.CreateMcapDecoderFactories());
            }
            finally
            {
                Ros2BridgeMessageCodec.Current = previous;
            }
        }
    }
}
