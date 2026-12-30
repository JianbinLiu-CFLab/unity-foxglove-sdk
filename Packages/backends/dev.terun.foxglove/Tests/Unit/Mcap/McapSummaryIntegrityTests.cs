// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP summary CRC validation, limits, and empty message statistics tests.

using System.IO;
using System.Text.RegularExpressions;
using System.Text;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapSummaryIntegrityTests
    {
        [Fact]
                public void EmptyMessageStatistics()
                {
                    using var ms = new MemoryStream();
                    var logger = new ConsoleLogger();
                    using var recorder = new McapRecorder(ms, logger);

                    var data = Encoding.UTF8.GetBytes("attachment only, no messages");
                    recorder.AddAttachment("empty.txt", "text/plain", data, 100, 200);
                    recorder.Close();

                    ms.Position = 0;
                    var reader = new McapReader(ms);
                    var summary = reader.ReadSummary();

                    Assert.True(summary.Statistics.MessageCount == 0, "34B-2: message count is 0");
                    Assert.True(summary.Statistics.MessageStartTime == 0, "34B-2b: message start time is 0 for empty recording");
                    Assert.True(summary.Statistics.MessageEndTime == 0, "34B-2c: message end time is 0 for empty recording");
                }

        [Fact]
                public void SummaryCrcRoundtrip()
                {
                    using var ms = new MemoryStream();
                    var logger = new ConsoleLogger();
                    using var recorder = new McapRecorder(ms, logger);

                    recorder.AddChannel(1, "/crc_test", "json", "test.Crc", "jsonschema", "{\"type\":\"object\"}");
                    var payload = Encoding.UTF8.GetBytes("{\"x\":1}");
                    recorder.WriteMessage(1, 1000, payload);
                    recorder.Close();

                    ms.Position = 0;
                    var reader = new McapReader(ms);
                    var summary = reader.ReadSummary();

                    Assert.True(summary.Schemas.Count > 0, "34C-1: summary CRC roundtrip succeeds — schemas loaded");
                    Assert.True(summary.Statistics != null, "34C-1b: summary CRC roundtrip succeeds — statistics loaded");
                }

        [Fact]
                public void SummaryCrcMismatchRejected()
                {
                    using var ms = new MemoryStream();
                    var logger = new ConsoleLogger();
                    using (var recorder = new McapRecorder(ms, logger))
                    {
                        recorder.AddChannel(1, "/bad_crc", "json", "test.CrcFail", "jsonschema", "{\"type\":\"object\"}");
                        recorder.WriteMessage(1, 1000, Encoding.UTF8.GetBytes("{}"));
                        recorder.Close();
                    }

                    var allBytes = ms.ToArray();
                    var footerIdx = allBytes.Length
                        - McapWriter.MagicLength
                        - McapWriter.RecordHeaderLength
                        - McapWriter.FooterContentLength;
                    var crcOffset = footerIdx + McapWriter.RecordHeaderLength + 2 * sizeof(ulong);
                    allBytes[crcOffset] ^= 0x01;

                    using var corrupt = new MemoryStream(allBytes, writable: false);
                    using var reader = new McapReader(corrupt);
                    var error = Assert.Throws<InvalidDataException>(() => reader.ReadSummary());
                    Assert.Contains("summary CRC mismatch", error.Message, StringComparison.OrdinalIgnoreCase);
                }

        [Fact]
                public void SummaryAllocationHonorsCumulativeLimit()
                {
                    using var stream = new MemoryStream();
                    using (var recorder = new McapRecorder(stream, new ConsoleLogger()))
                    {
                        recorder.AddChannel(1, "/summary-limit", "json", "summary.Limit", "jsonschema", "{}");
                        recorder.Close();
                    }

                    stream.Position = 0;
                    Assert.Throws<InvalidDataException>(() =>
                        new McapReader(stream).ReadSummary(summarySizeLimit: 1));

                    stream.Position = 0;
                    Assert.Throws<InvalidDataException>(() =>
                        new McapIndexedReader(
                            stream,
                            leaveOpen: true,
                            sequentialReadLimits: null,
                            readOptions: new McapReadOptions { SummarySizeLimit = 1 }));

                    stream.Position = 0;
                    Assert.Throws<InvalidDataException>(() =>
                        McapStrictValidator.Validate(
                            stream,
                            new McapStrictValidationOptions { SummarySizeLimit = 1 }));
                }

        [Fact]
                public void SummaryCrcOptOutIsHonoredForSummaryPresentFiles()
                {
                    var bytes = CreateSummaryWithBadCrc();

                    using var rejecting = new MemoryStream(bytes, writable: false);
                    Assert.Throws<InvalidDataException>(() => new McapReader(rejecting).ReadSummary(validateCrcs: true));

                    using var permissive = new MemoryStream(bytes, writable: false);
                    var summary = new McapReader(permissive).ReadSummary(validateCrcs: false);
                    Assert.NotEmpty(summary.Schemas);
                }

        [Fact]
                public void StrictSummaryCrcOptOutIsHonored()
                {
                    var bytes = CreateSummaryWithBadCrc();

                    using var rejecting = new MemoryStream(bytes, writable: false);
                    Assert.Throws<InvalidDataException>(() => McapStrictValidator.Validate(rejecting));

                    using var permissive = new MemoryStream(bytes, writable: false);
                    var summary = McapStrictValidator.Validate(
                        permissive,
                        new McapStrictValidationOptions { ValidateCrcs = false });
                    Assert.NotEmpty(summary.Schemas);
                }

        [Fact]
                public void ZeroSummaryCrcBackwardCompatibility()
                {
                    using var ms = new MemoryStream();
                    var writer = new McapWriter(ms, leaveOpen: true);
                    writer.WriteMagic();
                    writer.WriteHeader("", "test");
                    writer.WriteDataEnd();

                    var sumStart = (ulong)ms.Position;
                    var schemaRelStart = 0UL;
                    writer.WriteSchema(1, "test.OldSchema", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
                    var schemaLen = (ulong)ms.Position - sumStart - schemaRelStart;
                    var sumOffStart = (ulong)ms.Position;
                    if (schemaLen > 0) writer.WriteSummaryOffset(0x03, sumStart + schemaRelStart, schemaLen);
                    writer.WriteFooter(sumStart, sumOffStart, 0);
                    writer.WriteMagic();
                    writer.Flush();
                    ms.Position = 0;

                    var reader = new McapReader(ms);
                    var summary = reader.ReadSummary();
                    Assert.True(summary.Schemas.Count == 1, "34C-3: zero-CRC file loads without error");
                    Assert.True(summary.Schemas[0].Name == "test.OldSchema", "34C-3b: zero-CRC file schema name is correct");
                }

        [Fact]
                public void ZeroSummaryCrcRejectsInvalidSummaryStart()
                {
                    using var ms = new MemoryStream();
                    var writer = new McapWriter(ms, leaveOpen: true);
                    writer.WriteMagic();
                    writer.WriteHeader("", "test");
                    writer.WriteDataEnd();

                    var sumStart = (ulong)ms.Position;
                    var schemaRelStart = 0UL;
                    writer.WriteSchema(1, "test.BadFooter", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
                    var schemaLen = (ulong)ms.Position - sumStart - schemaRelStart;
                    var sumOffStart = (ulong)ms.Position;
                    writer.WriteSummaryOffset(0x03, sumStart + schemaRelStart, schemaLen);
                    writer.WriteFooter(sumStart, sumOffStart, 0);
                    writer.WriteMagic();
                    writer.Flush();

                    var allBytes = ms.ToArray();
                    var footerIdx = allBytes.Length
                        - McapWriter.MagicLength
                        - McapWriter.RecordHeaderLength
                        - McapWriter.FooterContentLength;
                    var invalidSummaryStart = (ulong)(allBytes.Length - 1);
                    WriteU64LE(allBytes, footerIdx + 1 + 8, invalidSummaryStart);

                    using var corrupt = new MemoryStream(allBytes);
                    try
                    {
                        var reader = new McapReader(corrupt);
                        reader.ReadSummary();
                        Assert.Fail("34C-4: zero-CRC invalid summary_start should throw");
                    }
                    catch (InvalidDataException ex)
                    {
                        Assert.True(ex.Message.Contains("summary_start"),
                            "34C-4: zero-CRC invalid summary_start rejected");
                    }
                }

        private static byte[] CreateSummaryWithBadCrc()
                {
                    using var stream = new MemoryStream();
                    var logger = new ConsoleLogger();
                    using (var recorder = new McapRecorder(stream, logger))
                    {
                        recorder.AddChannel(1, "/round4/f02/crc", "json", "round4.Crc", "jsonschema", "{}");
                        recorder.WriteMessage(1, 1, Encoding.UTF8.GetBytes("{}"));
                        recorder.Close();
                    }

                    var bytes = stream.ToArray();
                    var footerOffset = bytes.Length - McapWriter.MagicLength - McapWriter.RecordHeaderLength - McapWriter.FooterContentLength;
                    var summaryCrcOffset = footerOffset + 1 + sizeof(ulong) + sizeof(ulong) + sizeof(ulong);
                    bytes[summaryCrcOffset] = 0x12;
                    bytes[summaryCrcOffset + 1] = 0x34;
                    bytes[summaryCrcOffset + 2] = 0x56;
                    bytes[summaryCrcOffset + 3] = 0x78;
                    return bytes;
                }

        private static void WriteU64LE(byte[] bytes, int offset, ulong value)
                {
                    bytes[offset] = (byte)value;
                    bytes[offset + 1] = (byte)(value >> 8);
                    bytes[offset + 2] = (byte)(value >> 16);
                    bytes[offset + 3] = (byte)(value >> 24);
                    bytes[offset + 4] = (byte)(value >> 32);
                    bytes[offset + 5] = (byte)(value >> 40);
                    bytes[offset + 6] = (byte)(value >> 48);
                    bytes[offset + 7] = (byte)(value >> 56);
                }

        private static void WriteU64LE(Stream stream, ulong value)
                {
                    stream.WriteByte((byte)value);
                    stream.WriteByte((byte)(value >> 8));
                    stream.WriteByte((byte)(value >> 16));
                    stream.WriteByte((byte)(value >> 24));
                    stream.WriteByte((byte)(value >> 32));
                    stream.WriteByte((byte)(value >> 40));
                    stream.WriteByte((byte)(value >> 48));
                    stream.WriteByte((byte)(value >> 56));
                }
    }
}
