// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Behavior coverage for McapReader borrowed-stream disposal and McapReplayEngine handle release.

using System;
using System.IO;
using System.Reflection;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class McapReplayEngineOwnershipTests
    {
        /// <summary>Verifies disposing McapReader releases its scratch buffer without closing the borrowed stream.</summary>
        [Fact]
        public void McapReaderDisposeLeavesBorrowedStreamOpen()
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, leaveOpen: true))
            {
                recorder.AddChannel(1, "/ownership", "json", "Ownership.Msg", "jsonschema", "{}");
                recorder.WriteMessage(1, 10UL, new byte[] { 1, 2, 3 });
                recorder.Close();
            }

            stream.Position = 0;
            using (var reader = new McapReader(stream))
            {
                var summary = reader.ReadSummary();
                Assert.Single(summary.Channels);
            }

            Assert.True(stream.CanRead);
            Assert.True(stream.CanSeek);
            stream.Position = 0;
            Assert.True(stream.ReadByte() >= 0);
        }

        /// <summary>Verifies disposing McapReplayEngine releases the underlying MCAP file handle.</summary>
        [Fact]
        public void McapReplayEngineDisposeReleasesFileHandle()
        {
            var path = Path.Combine(Path.GetTempPath(), "mcap-owner-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (var recorder = new McapRecorder(fs, leaveOpen: true))
                {
                    recorder.AddChannel(1, "/ownership", "json", "Ownership.Msg", "jsonschema", "{}");
                    recorder.WriteMessage(1, 10UL, new byte[] { 4, 5, 6 });
                    recorder.Close();
                }

                var engine = new McapReplayEngine();
                engine.Load(path);
                var readerField = typeof(McapReplayEngine).GetField("_reader", BindingFlags.Instance | BindingFlags.NonPublic);
                var bufferField = typeof(McapReader).GetField("_recordContentBuffer", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(readerField);
                Assert.NotNull(bufferField);
                var reader = Assert.IsType<McapReader>(readerField.GetValue(engine));
                Assert.NotNull(bufferField.GetValue(reader));

                engine.Dispose();

                Assert.Null(bufferField.GetValue(reader));
                using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.True(exclusive.Length > 0);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
    }
}
