// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Wire layout of the CompressedAudio, Event and FLOAT16 schema additions, and their ROS 2 interface requirement.

using System.Linq;
using System.Threading;
using Foxglove;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Schemas
{
    [Trait("Domain", "Schemas")]
    public sealed class SyncedFoxgloveSchemaTests
    {
        [Fact]
        public void CompressedAudioFieldsKeepCdrOrderAndProtobufValues()
        {
            var message = new CompressedAudio
            {
                Timestamp = new Timestamp { Seconds = 12, Nanos = 34 },
                Data = ByteString.CopyFrom(5, 6, 7),
                Format = "opus"
            };

            var reader = new Ros2CdrReader(Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/CompressedAudio", message));
            Assert.Equal(12, reader.ReadInt32());
            Assert.Equal(34u, reader.ReadUInt32());
            Assert.Equal(new byte[] { 5, 6, 7 }, reader.ReadByteArray());
            Assert.Equal("opus", reader.ReadString());
            reader.EnsureFullyConsumed();

            Assert.Equal(message, CompressedAudio.Parser.ParseFrom(message.ToByteArray()));
        }

        [Fact]
        public void EventFieldsKeepCdrOrderAndProtobufValues()
        {
            var message = new Event
            {
                StartTime = new Timestamp { Seconds = 12, Nanos = 34 },
                EndTime = new Timestamp { Seconds = 56, Nanos = 78 },
                Metadata = { new KeyValuePair { Key = "first", Value = "1" }, new KeyValuePair { Key = "second", Value = "2" } }
            };

            var reader = new Ros2CdrReader(Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/Event", message));
            Assert.Equal(12, reader.ReadInt32());
            Assert.Equal(34u, reader.ReadUInt32());
            Assert.Equal(56, reader.ReadInt32());
            Assert.Equal(78u, reader.ReadUInt32());
            Assert.Equal(2, reader.ReadSequenceLength());
            Assert.Equal("first", reader.ReadString());
            Assert.Equal("1", reader.ReadString());
            Assert.Equal("second", reader.ReadString());
            Assert.Equal("2", reader.ReadString());
            reader.EnsureFullyConsumed();

            Assert.Equal(message, Event.Parser.ParseFrom(message.ToByteArray()));
        }

        [Fact]
        public void Float16FieldTypeUsesWireValueNine()
        {
            var message = new PackedElementField { Name = "x", Offset = 4, Type = PackedElementField.Types.NumericType.Float16 };

            var reader = new Ros2CdrReader(Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/PackedElementField", message));
            Assert.Equal("x", reader.ReadString());
            Assert.Equal(4u, reader.ReadUInt32());
            Assert.Equal((byte)9, reader.ReadUInt8());
            reader.EnsureFullyConsumed();

            Assert.Equal(message, PackedElementField.Parser.ParseFrom(message.ToByteArray()));
        }

        [Fact]
        public void HealthCheckReportsOlderFoxgloveMsgsPackage()
        {
            var installed = FoxgloveRos2MsgSchemaCatalog.Entries
                .Select(entry => entry.SchemaName)
                .Where(name => name != "foxglove_msgs/msg/CompressedAudio" && name != "foxglove_msgs/msg/Event")
                .ToArray();
            var report = new Ros2BridgeHealthRunner(
                new InterfaceListRunner(installed), new ReadyProbe(), rosDistroProvider: () => "jazzy")
                .Run(new Ros2BridgeHealthOptions(liveMode: true));

            var interfaces = report.Checks.Single(check => check.Id == "interfaces.catalog");
            Assert.Equal(Ros2BridgeHealthStatus.Fail, interfaces.Status);
            Assert.Contains($"{installed.Length}/{installed.Length + 2}", interfaces.Message);
            Assert.Contains("foxglove_msgs/msg/CompressedAudio", interfaces.Message);
        }

        private sealed class InterfaceListRunner : IRos2BridgeCommandRunner
        {
            private readonly string _interfaces;

            public InterfaceListRunner(string[] interfaces) => _interfaces = string.Join("\n", interfaces);

            public Ros2BridgeCommandResult Run(string executable, string arguments, int timeoutMs)
                => Run(executable, arguments, timeoutMs, CancellationToken.None);

            public Ros2BridgeCommandResult Run(string executable, string arguments, int timeoutMs, CancellationToken cancellationToken)
                => new Ros2BridgeCommandResult(0, arguments == "interface package foxglove_msgs" ? _interfaces : "ok", "", false, "", 1);
        }

        private sealed class ReadyProbe : IRos2BridgeHealthProbe
        {
            public Ros2BridgeProbeResult Ping(string host, int port, int timeoutMs)
                => Ping(host, port, timeoutMs, CancellationToken.None);

            public Ros2BridgeProbeResult Ping(string host, int port, int timeoutMs, CancellationToken cancellationToken)
                => new Ros2BridgeProbeResult(true, "ok");
        }
    }
}
