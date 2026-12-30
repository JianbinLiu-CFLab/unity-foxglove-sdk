using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    public sealed class McapSummaryReaderCompatibilityTests
    {
        [Fact]
        public void ContinuesReadingKnownRecordsAfterPrivateSummaryRecord()
        {
            using var stream = new MemoryStream();
            var schema = Encoding.UTF8.GetBytes("{}");
            var metadata = new Dictionary<string, string>();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "private-summary-reader-test");
                writer.WriteSchema(1, "mcap.TestSchema", "jsonschema", schema);
                writer.WriteChannel(1, 1, "/mcap/private-summary", "json", metadata);
                writer.WriteDataEnd();

                var summaryStart = (ulong)writer.Position;
                writer.WriteSchema(1, "mcap.TestSchema", "jsonschema", schema);
                writer.WriteRecord(0x80, new byte[] { 0x12, 0x34 });
                writer.WriteChannel(1, 1, "/mcap/private-summary", "json", metadata);
                writer.WriteFooter(summaryStart, 0, 0);
                writer.WriteMagic();
            }

            stream.Position = 0;
            using var reader = new McapReader(stream);
            var summary = reader.ReadSummary();

            var readSchema = Assert.Single(summary.Schemas);
            Assert.Equal("mcap.TestSchema", readSchema.Name);
            var readChannel = Assert.Single(summary.Channels);
            Assert.Equal(readSchema.Id, readChannel.SchemaId);
            Assert.Equal("/mcap/private-summary", readChannel.Topic);
        }
    }
}
