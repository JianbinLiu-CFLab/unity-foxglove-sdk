// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Writing and enumerating MCAP private records at top level, in chunks and in amendments.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>MCAP private record API, opcode validation and enumeration through every reader path.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapPrivateRecordTests
    {
        [Fact]
        public void ApiShape()
        {
            Assert.True(typeof(McapWriter).GetMethod("WritePrivateRecord", new[] { typeof(byte), typeof(byte[]) }) != null,
                "149C-1: McapWriter exposes WritePrivateRecord");
            Assert.True(typeof(McapReader).GetMethod("ReadPrivateRecords") != null,
                "149C-2: McapReader exposes private record reading");
            Assert.True(typeof(McapIndexedReader).GetMethod("EnumeratePrivateRecords", new[] { typeof(bool) }) != null,
                "149C-3: McapIndexedReader exposes private record enumeration");
            Assert.True(typeof(McapAmendmentWriter).GetMethod("AddPrivateRecord", new[] { typeof(byte), typeof(byte[]) }) != null,
                "149C-4: McAP amendment writer exposes private record amendment");
        }

        [Fact]
        public void WriterOpcodeValidation()
        {
            using var stream = new MemoryStream();
            using var writer = new McapWriter(stream, leaveOpen: true);
            Assert.True(Throws<ArgumentOutOfRangeException>(() => writer.WritePrivateRecord(0x0F, Array.Empty<byte>())),
                "149C-5: WritePrivateRecord rejects standard opcodes");
            writer.WritePrivateRecord(0x80, null);
            writer.WritePrivateRecord(0xFF, Array.Empty<byte>());
            Assert.True(stream.Length == McapWriter.RecordHeaderLength * 2,
                "149C-6: WritePrivateRecord accepts private opcode bounds");
        }

        [Fact]
        public void TopLevelPrivateRecordRoundtrip()
        {
            var bytes = BuildTopLevelPrivateFixture();
            using var stream = new MemoryStream(bytes);
            var reader = new McapReader(stream);
            var records = reader.ReadPrivateRecords(dataSectionEndOffset: (ulong)bytes.Length - McapWriter.MagicLength);
            Assert.True(records.Count == 2,
                "149C-7: top-level private record count roundtrips");
            Assert.True(records[0].Opcode == 0x80
                    && Encoding.UTF8.GetString(records[0].Data) == "phase149c-top"
                    && !records[0].InChunk
                    && records[0].Offset > 0,
                "149C-8: top-level private record payload and offset roundtrip");
            Assert.True(records[1].Opcode == 0xFF && records[1].Data.Length == 0,
                "149C-9: empty private payload roundtrips");
        }

        [Fact]
        public void IndexedReaderPrivateRecordEnumeration()
        {
            var path = CreateAmendableFixture();
            try
            {
                using (var amendment = new McapAmendmentWriter(path))
                {
                    amendment.AddPrivateRecord(0x81, Encoding.UTF8.GetBytes("phase149c-indexed"));
                    amendment.Close();
                }

                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                var privateRecords = reader.EnumeratePrivateRecords().ToList();
                var messages = reader.ReadMessages(new McapReadOptions { Order = McapReadOrder.FileOrder });

                Assert.True(privateRecords.Count == 1 && privateRecords[0].Opcode == 0x81,
                    "149C-10: indexed reader surfaces amended private records");
                Assert.True(messages.Count == 2
                        && Encoding.UTF8.GetString(messages[0].Data).Contains("one", StringComparison.Ordinal)
                        && Encoding.UTF8.GetString(messages[1].Data).Contains("two", StringComparison.Ordinal),
                    "149C-11: message readers skip private records");
                Assert.True(reader.Summary.Statistics != null
                        && reader.Summary.Statistics.MessageCount == 2
                        && reader.Summary.Statistics.MetadataCount == 0
                        && reader.Summary.Statistics.AttachmentCount == 0,
                    "149C-12: private records do not alter summary statistics");
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void ChunkPrivateRecordEnumeration()
        {
            var path = CreateChunkPrivateFixture();
            try
            {
                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                var privateRecords = reader.EnumeratePrivateRecords(includeChunkRecords: true).ToList();
                Assert.True(privateRecords.Count == 1
                        && privateRecords[0].Opcode == 0x82
                        && privateRecords[0].InChunk
                        && Encoding.UTF8.GetString(privateRecords[0].Data) == "phase149c-chunk",
                    "149C-13: private records inside chunks roundtrip");
                Assert.True(!reader.EnumeratePrivateRecords(includeChunkRecords: false).Any(),
                    "149C-14: private record enumeration can skip chunk records");
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void AmendmentPrivateRecordRoundtrip()
        {
            var path = CreateAmendableFixture();
            try
            {
                using (var amendment = new McapAmendmentWriter(path))
                {
                    amendment.AddPrivateRecord(0x83, Encoding.UTF8.GetBytes("phase149c-amended"));
                    amendment.Close();
                }

                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                var privateRecords = reader.EnumeratePrivateRecords().ToList();
                var messages = reader.ReadMessages(new McapReadOptions { Order = McapReadOrder.FileOrder });
                Assert.True(privateRecords.Single().Opcode == 0x83
                        && Encoding.UTF8.GetString(privateRecords.Single().Data) == "phase149c-amended",
                    "149C-15: amendment private record payload roundtrips");
                Assert.True(messages.Count == 2,
                    "149C-16: amendment preserves existing messages");
            }
            finally
            {
                TryDelete(path);
            }
        }

        private static byte[] BuildTopLevelPrivateFixture()
        {
            using var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("phase149c", "unity2foxglove-tests");
                writer.WritePrivateRecord(0x80, Encoding.UTF8.GetBytes("phase149c-top"));
                writer.WritePrivateRecord(0xFF, null);
                writer.WriteDataEnd();
                writer.WriteMagic();
            }

            return stream.ToArray();
        }

        private static string CreateAmendableFixture()
        {
            var path = TempPath();
            using (var fs = File.Create(path))
            using (var recorder = new McapRecorder(fs, null, chunkSizeBytes: 128, leaveOpen: true))
            {
                recorder.AddChannel(1, "/phase149c/a", "json", "phase149c.A", "jsonschema", "{}");
                recorder.WriteMessage(1, 1, Payload("one"));
                recorder.WriteMessage(1, 2, Payload("two"));
                recorder.Close();
            }

            return path;
        }

        private static string CreateChunkPrivateFixture()
        {
            var path = TempPath();
            using (var fs = File.Create(path))
            using (var writer = new McapWriter(fs, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("phase149c", "unity2foxglove-tests");
                using var chunkRecords = new MemoryStream();
                using (var chunkWriter = new McapWriter(chunkRecords, leaveOpen: true))
                {
                    chunkWriter.WritePrivateRecord(0x82, Encoding.UTF8.GetBytes("phase149c-chunk"));
                    chunkWriter.Flush();
                }

                var chunkBytes = chunkRecords.ToArray();
                writer.WriteChunk(0, 0, (ulong)chunkBytes.Length, 0, "", (ulong)chunkBytes.Length, chunkBytes);
                writer.WriteDataEnd();
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }

            return path;
        }

        private static byte[] Payload(string value)
            => Encoding.UTF8.GetBytes("{\"value\":\"" + value + "\"}");

        private static string TempPath()
            => Path.Combine(Path.GetTempPath(), "unity2foxglove-phase149c-" + Guid.NewGuid().ToString("N") + ".mcap");

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Best-effort cleanup for validation temp files.
            }
        }

        private static bool Throws<TException>(Action action)
            where TException : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (TException)
            {
                return true;
            }
        }
    }
}
