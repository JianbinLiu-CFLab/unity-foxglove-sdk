// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Recorder close failures and amendment promotion failures leave
//          recoverable output and report where the original is kept.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;
using ZstdSharp;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    public partial class McapSpecComplianceTests
    {
        [Fact]
        [Trait("Evidence", "FaultInjection")]
        public void PartialFinalChunkWriteLeavesARecoverableFileWithoutStatistics()
        {
            using var stream = new FailOnceWriteStream();
            var durablePayload = Enumerable.Repeat((byte)10, 3072).ToArray();
            using (var recorder = new McapRecorder(stream, null, new McapWriterOptions { ChunkSizeBytes = 4096 }, leaveOpen: true))
            {
                recorder.AddChannel(1, "/fault/final-chunk", "json", "Fault.FinalChunk", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, durablePayload);
                var beforeSecondWrite = stream.Position;
                recorder.WriteMessage(1, 20, new byte[2048]);
                Assert.True(stream.Position > beforeSecondWrite);
                stream.ThrowOnceAfterWrittenBytes(3);
                recorder.Close();
            }

            var bytes = SnapshotBytes(stream);
            Assert.True(RecoveredBytesStartWithMagic(bytes), "Recovered file must keep the leading MCAP magic.");
            Assert.True(RecoveredBytesEndWithMagic(bytes), "Recovered file must end with the trailing MCAP magic.");
            using var recovered = new MemoryStream(bytes);
            var summary = new McapReader(recovered).ReadSummary();
            var channel = Assert.Single(summary.Channels);
            Assert.Equal("/fault/final-chunk", channel.Topic);
            Assert.Null(summary.Statistics);
            Assert.Single(summary.ChunkIndexes);
            recovered.Position = 0;
            McapStrictValidator.Validate(recovered);
            var message = Assert.Single(ReadMessages(recovered));
            Assert.Equal(10UL, message.LogTime);
            Assert.Equal(durablePayload, message.Data);
        }

        [Fact]
        [Trait("Evidence", "FaultInjection")]
        public void PersistentWriteFailureDuringChunkFlushIsSurfacedWithoutATrailingMagic()
        {
            long chunkStart;
            using (var probe = new MemoryStream())
            {
                var probeRecorder = StartPersistentFailureRecording(probe);
                chunkStart = probe.Position;
                probeRecorder.Dispose();
            }

            using var stream = new MemoryStream(new byte[chunkStart + 1]);
            using var recorder = StartPersistentFailureRecording(stream);
            Assert.Equal(chunkStart, stream.Position);

            Assert.Throws<NotSupportedException>(() => recorder.Close());
            Assert.False(RecoveredBytesEndWithMagic(stream.ToArray()), "An unrecoverable partial chunk must not look like a finished file.");
        }

        [Fact]
        [Trait("Evidence", "FaultInjection")]
        public void FailedFinalizationLeavesTheRecorderTerminallyClosed()
        {
            using var stream = new FailOnceWriteStream();
            var recorder = new McapRecorder(stream, null, new McapWriterOptions { UseChunking = false }, leaveOpen: true);
            recorder.AddChannel(1, "/fault/finalize", "json", "", "", "");
            recorder.WriteMessage(1, 10UL, new byte[] { 1 });

            stream.ThrowOnceAfterWrittenBytes(0);
            var closeError = Record.Exception(() => recorder.Close());
            var lengthAfterFailedClose = stream.Length;

            Assert.IsType<IOException>(closeError);
            recorder.WriteMessage(1, 20UL, new byte[] { 2 });
            recorder.Close();
            recorder.Dispose();
            Assert.Equal(lengthAfterFailedClose, stream.Length);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DisposeReleasesTheOwnedZstdCompressor(bool failFinalChunkWrite)
        {
            using var stream = new FailOnceWriteStream();
            using var compressor = new Compressor();
            var compressorRequests = 0;
            using var recorder = new McapRecorder(
                stream,
                null,
                new McapWriterOptions { Compression = "zstd" },
                () =>
                {
                    compressorRequests++;
                    return compressor;
                },
                leaveOpen: true);
            recorder.AddChannel(1, "/disposal/zstd", "json", "", "", "");
            var payload = Encoding.UTF8.GetBytes("{}");
            recorder.WriteMessage(1, 10UL, payload);
            Assert.Equal(0, compressorRequests);
            if (failFinalChunkWrite)
                stream.ThrowOnceAfterWrittenBytes(3);

            recorder.Dispose();

            Assert.Equal(1, compressorRequests);
            var output = new byte[Compressor.GetCompressBound(payload.Length)];
            Assert.Throws<ObjectDisposedException>(() => compressor.Wrap(payload, output, 0));
            using var recorded = new MemoryStream(SnapshotBytes(stream));
            var summary = new McapReader(recorded).ReadSummary();
            Assert.Equal(failFinalChunkWrite ? 0 : 1, summary.ChunkIndexes.Count);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DisposeReleasesTheManagedZstdOutputBuffer(bool failFinalChunkWrite)
        {
            using var stream = new FailOnceWriteStream();
            using var recorder = new McapRecorder(
                stream, null, new McapWriterOptions { Compression = "zstd", ChunkSizeBytes = 4096 }, leaveOpen: true);
            recorder.AddChannel(1, "/disposal/zstd-output", "raw", "", "", "");
            recorder.WriteMessage(1, 10UL, new byte[3072]);
            recorder.WriteMessage(1, 20UL, new byte[2048]);
            Assert.True(recorder.RetainedZstdBufferBytes > 0);
            if (failFinalChunkWrite)
                stream.ThrowOnceAfterWrittenBytes(3);

            recorder.Dispose();

            Assert.Equal(0, recorder.RetainedZstdBufferBytes);
            using var recorded = new MemoryStream(SnapshotBytes(stream));
            var logTimes = ReadMessages(recorded).Select(message => message.LogTime).ToArray();
            Assert.Equal(failFinalChunkWrite ? new[] { 10UL } : new[] { 10UL, 20UL }, logTimes);
        }

        [Fact]
        [Trait("Evidence", "FaultInjection")]
        public void FailedPromotionReportsTheUniqueBackupItRestoredFrom()
        {
            var path = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "u2f-mcap-promotion-" + Guid.NewGuid().ToString("N") + ".mcap"));
            File.WriteAllBytes(path, CreateFaultMatrixFixture());
            var original = File.ReadAllBytes(path);
            var operations = new RestoreExercisingFileOperations(path);
            try
            {
                using var amendment = new McapAmendmentWriter(path, enableCrcs: true, operations);
                amendment.AddMetadata("fault", new Dictionary<string, string> { ["stage"] = "promotion" });

                var error = Assert.Throws<IOException>(() => amendment.Close());

                var backup = PromotionBackupNamedIn(error.Message, path);
                Assert.EndsWith(".bak", backup, StringComparison.Ordinal);
                Assert.NotEqual(path + ".bak", backup);
                Assert.True(operations.RestoreAttempted);
                Assert.False(File.Exists(backup));
                Assert.Equal(original, File.ReadAllBytes(path));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                foreach (var backup in Directory.EnumerateFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".*"))
                    File.Delete(backup);
            }
        }

        private static McapRecorder StartPersistentFailureRecording(Stream stream)
        {
            var recorder = new McapRecorder(stream, null, new McapWriterOptions { ChunkSizeBytes = 1024 }, leaveOpen: true);
            recorder.AddChannel(1, "/fault/persistent", "json", "", "", "");
            recorder.WriteMessage(1, 100UL, new byte[] { 4, 5, 6 });
            return recorder;
        }

        private static string PromotionBackupNamedIn(string message, string path)
        {
            var start = message.IndexOf("'" + path + ".", StringComparison.Ordinal);
            Assert.True(start >= 0, message);
            var end = message.IndexOf('\'', start + 1);
            Assert.True(end > start, message);
            return message.Substring(start + 1, end - start - 1);
        }

        private static bool RecoveredBytesStartWithMagic(byte[] bytes)
            => bytes.Length >= McapWriter.Magic.Length && bytes.Take(McapWriter.Magic.Length).SequenceEqual(McapWriter.Magic);

        private static bool RecoveredBytesEndWithMagic(byte[] bytes)
            => bytes.Length >= McapWriter.Magic.Length && bytes.Skip(bytes.Length - McapWriter.Magic.Length).SequenceEqual(McapWriter.Magic);
    }
}
