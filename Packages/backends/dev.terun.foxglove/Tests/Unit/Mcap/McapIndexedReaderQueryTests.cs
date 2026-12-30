// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Indexed MCAP queries, record indexes, and stream ownership.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Verifies the indexed reader against generated MCAP data.</summary>
    public sealed class McapIndexedReaderQueryTests
    {
        /// <summary>The indexed reader keeps its option fields and public overloads.</summary>
        [Fact]
        public void IndexedReaderPreservesPublicApiShape()
        {
            var options = typeof(McapReadOptions);
            foreach (var field in new[] { "StartTimeNs", "EndTimeNs", "Topics", "ChannelIds", "MaxMessages" })
                Assert.NotNull(options.GetField(field));

            var reader = typeof(McapIndexedReader);
            Assert.True(typeof(IDisposable).IsAssignableFrom(reader));
            Assert.NotNull(reader.GetConstructor(new[] { typeof(Stream), typeof(bool) }));
            Assert.NotNull(reader.GetMethod(nameof(McapIndexedReader.OpenRead), new[] { typeof(string) }));
            Assert.NotNull(reader.GetMethod(nameof(McapIndexedReader.ReadMessages), new[] { options, typeof(List<McapMessage>) }));
            Assert.NotNull(reader.GetMethod(nameof(McapIndexedReader.ReadAttachment), new[] { typeof(McapAttachmentIndex) }));
            Assert.NotNull(reader.GetMethod(nameof(McapIndexedReader.ReadMetadata), new[] { typeof(McapMetadataIndex) }));
        }

        /// <summary>Summary indexes locate the attachment and metadata contents.</summary>
        [Fact]
        public void IndexedAttachmentsAndMetadataMatchRecordedContents()
        {
            using var stream = BuildIndexedQueryFixture();
            using var reader = new McapIndexedReader(stream, leaveOpen: true);
            Assert.NotNull(reader.Summary);
            Assert.Equal(new[] { "/phase68/a", "/phase68/b" }, reader.Channels.Select(channel => channel.Topic).OrderBy(topic => topic, StringComparer.Ordinal));

            var attachment = reader.ReadAttachment(Assert.Single(reader.AttachmentIndexes));
            Assert.Equal("phase68.txt", attachment.Name);
            Assert.Equal("phase68", Encoding.UTF8.GetString(attachment.Data));
            Assert.True(attachment.CrcValid);

            var metadata = reader.ReadMetadata(Assert.Single(reader.MetadataIndexes));
            Assert.Equal("phase68.metadata", metadata.Name);
            Assert.Equal("{\"ok\":true}", metadata.Metadata["value"]);
        }

        /// <summary>Indexed filtering, ordering, limits and result-list reuse are observable in returned messages.</summary>
        [Fact]
        public void IndexedQueriesKeepOrderingAndReuseResultBuffers()
        {
            using var stream = BuildIndexedQueryFixture();
            using var reader = new McapIndexedReader(stream, leaveOpen: true);
            var allTimes = new ulong[] { 10, 20, 30, 40, 50, 60 };
            var topicATimes = new ulong[] { 10, 30, 50 };
            Assert.Equal(allTimes, reader.ReadMessages().Select(message => message.LogTime));
            var topic = new McapReadOptions { Topics = new List<string> { "/phase68/a" } };
            Assert.Equal(topicATimes, reader.ReadMessages(topic).Select(message => message.LogTime));
            var channel = new McapReadOptions { ChannelIds = new List<ushort> { 2 } };
            Assert.Equal(new ulong[] { 20, 40, 60 }, reader.ReadMessages(channel).Select(message => message.LogTime));
            var union = new McapReadOptions { Topics = topic.Topics, ChannelIds = channel.ChannelIds };
            Assert.Equal(allTimes, reader.ReadMessages(union).Select(message => message.LogTime));
            var inclusive = new McapReadOptions { StartTimeNs = 20, EndTimeNs = 50 };
            Assert.Equal(new ulong[] { 20, 30, 40, 50 }, reader.ReadMessages(inclusive).Select(message => message.LogTime));
            Assert.Empty(reader.ReadMessages(new McapReadOptions { StartTimeNs = 50, EndTimeNs = 20 }));
            Assert.Empty(reader.ReadMessages(new McapReadOptions { Topics = new List<string> { "/phase68/missing" } }));
            Assert.Equal(new ulong[] { 50, 60 }, reader.ReadMessages(new McapReadOptions { MaxMessages = 2 })
                .Select(message => message.LogTime));

            var reusable = new List<McapMessage> { new McapMessage { LogTime = 999 } };
            Assert.Same(reusable, reader.ReadMessages(topic, reusable));
            Assert.Equal(topicATimes, reusable.Select(message => message.LogTime));
        }

        /// <summary>Reader disposal respects the caller's stream ownership.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void IndexedReaderDisposesOnlyOwnedStreams(bool leaveOpen)
        {
            using var stream = BuildIndexedQueryFixture();
            using (var reader = new McapIndexedReader(stream, leaveOpen))
                Assert.NotNull(reader.Summary);

            Assert.Equal(leaveOpen, stream.CanRead);
            Assert.Equal(leaveOpen, stream.CanSeek);
        }

        /// <summary>Indexed reads require a non-null seekable stream.</summary>
        [Fact]
        public void IndexedReaderRejectsNullAndNonSeekableStreams()
        {
            using var bytes = BuildIndexedQueryFixture();
            using var nonSeekable = new IndexedQueryNonSeekableStream(bytes.ToArray());
            Assert.Throws<ArgumentNullException>(() => new McapIndexedReader(null));
            Assert.Throws<NotSupportedException>(() => new McapIndexedReader(nonSeekable));
        }

        /// <summary>An out-of-range corrupt chunk does not poison a valid indexed range.</summary>
        [Fact]
        public void IndexedRangeSkipsCorruptChunksOutsideTheQuery()
        {
            using var clean = new MemoryStream();
            using (var recorder = new McapRecorder(clean, chunkSizeBytes: 80))
            {
                recorder.AddChannel(1, "/phase68/corrupt", "json", "phase68.Corrupt", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes(new string('a', 64)));
                recorder.WriteMessage(1, 100, Encoding.UTF8.GetBytes(new string('b', 64)));
                recorder.Close();
            }

            clean.Position = 0;
            using var summaryReader = new McapReader(clean);
            var chunks = summaryReader.ReadSummary().ChunkIndexes;
            Assert.True(chunks.Count >= 2);
            var corrupted = clean.ToArray();
            var crc = checked((int)chunks[1].ChunkStartOffset + McapWriter.RecordHeaderLength + 3 * sizeof(ulong));
            corrupted[crc] ^= 0x01;

            using var validRange = new McapIndexedReader(new MemoryStream(corrupted));
            var validMessages = validRange.ReadMessages(new McapReadOptions { EndTimeNs = chunks[0].MessageEndTime });
            Assert.Equal(10UL, Assert.Single(validMessages).LogTime);
            using var invalidRange = new McapIndexedReader(new MemoryStream(corrupted));
            Assert.Throws<InvalidDataException>(() =>
                invalidRange.ReadMessages(new McapReadOptions { StartTimeNs = chunks[1].MessageStartTime }));
        }

        private static MemoryStream BuildIndexedQueryFixture()
        {
            var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream))
            {
                recorder.AddChannel(1, "/phase68/a", "json", "phase68.A", "jsonschema", "{\"type\":\"object\"}");
                recorder.AddChannel(2, "/phase68/b", "json", "phase68.B", "jsonschema", "{\"type\":\"object\"}");
                for (var index = 1; index <= 6; index++)
                    recorder.WriteMessage(index % 2 == 0 ? 2U : 1U, (ulong)index * 10, Array.Empty<byte>());
                recorder.WriteMetadata("phase68.metadata", "{\"ok\":true}");
                recorder.AddAttachment("phase68.txt", "text/plain", Encoding.UTF8.GetBytes("phase68"), logTimeNs: 123, createTimeNs: 0);
                recorder.Close();
            }

            stream.Position = 0;
            return stream;
        }

        private sealed class IndexedQueryNonSeekableStream : MemoryStream
        {
            public IndexedQueryNonSeekableStream(byte[] bytes) : base(bytes) { }

            public override bool CanSeek => false;
        }
    }
}
