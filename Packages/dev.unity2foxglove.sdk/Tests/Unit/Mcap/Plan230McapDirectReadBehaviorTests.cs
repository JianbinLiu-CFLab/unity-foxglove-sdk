using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    public sealed class Plan230McapDirectReadBehaviorTests
    {
        [Fact]
        public void SummarylessDirectMessagesRemainReadableAndFilterable()
        {
            using var stream = BuildSummarylessFixture();
            using var reader = new McapIndexedReader(stream, leaveOpen: true);

            Assert.Equal(2, reader.Channels.Count);
            Assert.Equal(1, reader.Schemas.Count);
            Assert.Equal(new ulong[] { 10, 20, 30 }, reader.ReadMessages().Select(message => message.LogTime));
            Assert.Equal(
                new ulong[] { 10, 30 },
                reader.ReadMessages(new McapReadOptions { Topics = new List<string> { "/plan230/a" } })
                    .Select(message => message.LogTime));
            Assert.Equal(
                new ulong[] { 20 },
                reader.ReadMessages(new McapReadOptions { ChannelIds = new List<ushort> { 2 } })
                    .Select(message => message.LogTime));
        }

        [Fact]
        public void InvalidOpcodeIsRejectedBeforeAnyMessageIsRead()
        {
            using var stream = BuildInvalidOpcodeFixture();

            Assert.Throws<InvalidDataException>(() => new McapIndexedReader(stream, leaveOpen: true));
        }

        private static MemoryStream BuildSummarylessFixture()
        {
            var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "plan230-direct");
                writer.WriteSchema(1, "plan230.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                writer.WriteChannel(1, 1, "/plan230/a", "json", new Dictionary<string, string>());
                writer.WriteChannel(2, 1, "/plan230/b", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("a10"));
                writer.WriteMessage(2, 1, 20, 20, Encoding.UTF8.GetBytes("b20"));
                writer.WriteMessage(1, 2, 30, 30, Encoding.UTF8.GetBytes("a30"));
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }

            stream.Position = 0;
            return stream;
        }

        private static MemoryStream BuildInvalidOpcodeFixture()
        {
            var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "plan230-invalid");
                writer.WriteRecord(0x00, Array.Empty<byte>());
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }

            stream.Position = 0;
            return stream;
        }
    }
}
