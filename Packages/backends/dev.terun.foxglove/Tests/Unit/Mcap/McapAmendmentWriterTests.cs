// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: McapAmendmentWriter message preservation, CRC update, and terminal failure state tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapAmendmentWriterTests
    {
        /// <summary>Amendment writer preserves messages, updates DataEnd CRC/statistics, handles failed terminal close, no-op close, and rejects summaryless files.</summary>
                [Fact]
                public void AmendmentWriterPreservesMessagesUpdatesCrcAndEnforcesTerminalFailureState()
                {
                    var indexedPath = CreateIndexedAmendmentFixture(enableDataCrcs: false);
                    var crcPath = CreateIndexedAmendmentFixture(enableDataCrcs: true);
                    var failedPath = CreateIndexedAmendmentFixture(enableDataCrcs: false);
                    var statlessPath = CreateStatlessSummaryFixture();
                    var noopPath = CreateIndexedAmendmentFixture(enableDataCrcs: false);
                    var summarylessPath = CreateSummarylessFixture();
                    try
                    {
                        var before = ReadMessagePayloads(indexedPath);
                        using (var writer = new McapAmendmentWriter(indexedPath))
                        {
                            writer.AddMetadata("amend.new", new Dictionary<string, string> { ["value"] = "{\"added\":true}" });
                            writer.AddAttachment("amend-new.txt", "text/plain", Encoding.UTF8.GetBytes("new attachment"), 14920, 14921);
                            writer.Close();
                        }

                        using (var reader = McapIndexedReader.OpenRead(indexedPath, McapSequentialReadLimits.UnlimitedForTests))
                        {
                            Assert.Equal(before, ReadMessagePayloads(indexedPath));
                            Assert.Equal(new[] { "amend.existing", "amend.new" }, reader.MetadataIndexes.Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal));
                            Assert.Equal(new[] { "amend-existing.txt", "amend-new.txt" }, reader.AttachmentIndexes.Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal));
                            Assert.Equal("{\"added\":true}", reader.ReadMetadata(reader.MetadataIndexes.Single(i => i.Name == "amend.new")).Metadata["value"]);
                            Assert.Equal("new attachment", Encoding.UTF8.GetString(reader.ReadAttachment(reader.AttachmentIndexes.Single(i => i.Name == "amend-new.txt")).Data));
                            Assert.Equal(2UL, reader.Summary.Statistics.MetadataCount);
                            Assert.Equal(2UL, reader.Summary.Statistics.AttachmentCount);
                            Assert.Single(FindBackups(indexedPath));
                        }

                        var originalCrc = ReadDataSectionCrc(crcPath);
                        Assert.NotEqual(0u, originalCrc);
                        using (var writer = new McapAmendmentWriter(crcPath))
                        {
                            writer.AddMetadata("amend.crc", new Dictionary<string, string> { ["value"] = "crc" });
                            writer.Close();
                        }
                        var amendedCrc = ReadDataSectionCrc(crcPath);
                        Assert.True(amendedCrc != 0u && amendedCrc != originalCrc);
                        Assert.Equal(originalCrc, ReadDataSectionCrc(Assert.Single(FindBackups(crcPath))));

                        var failingOps = new FailingReplaceOperations();
                        var failingWriter = new McapAmendmentWriter(failedPath, enableCrcs: true, failingOps);
                        failingWriter.AddMetadata("amend.fail", new Dictionary<string, string> { ["value"] = "fail" });
                        Assert.Throws<IOException>(failingWriter.Close);
                        var terminalError = Assert.Throws<InvalidOperationException>(failingWriter.Close);
                        Assert.Contains("failed terminal state", terminalError.Message, StringComparison.Ordinal);
                        Assert.Equal(1, failingOps.ReplaceCalls);
                        failingWriter.Dispose();
                        Assert.Equal(1, failingOps.ReplaceCalls);

                        using (var writer = new McapAmendmentWriter(statlessPath))
                        {
                            writer.AddMetadata("amend.statless", new Dictionary<string, string> { ["value"] = "statless" });
                            writer.AddAttachment("statless.txt", "text/plain", Encoding.UTF8.GetBytes("statless"), 14930, 14931);
                            writer.Close();
                        }
                        using (var reader = McapIndexedReader.OpenRead(statlessPath, McapSequentialReadLimits.UnlimitedForTests))
                        {
                            Assert.Equal((ushort)1, reader.Summary.Statistics.SchemaCount);
                            Assert.Equal(1U, reader.Summary.Statistics.ChannelCount);
                            Assert.Equal(1UL, reader.Summary.Statistics.MessageCount);
                            Assert.Equal(1UL, reader.Summary.Statistics.MetadataCount);
                            Assert.Equal(1UL, reader.Summary.Statistics.AttachmentCount);
                            Assert.Equal("amend.statless", Assert.Single(reader.MetadataIndexes).Name);
                            Assert.Equal("statless.txt", Assert.Single(reader.AttachmentIndexes).Name);
                        }

                        var beforeLen = new FileInfo(noopPath).Length;
                        using (var writer = new McapAmendmentWriter(noopPath))
                            writer.Close();
                        Assert.Equal(beforeLen, new FileInfo(noopPath).Length);
                        Assert.Empty(FindBackups(noopPath));

                        Assert.Throws<InvalidDataException>(() => new McapAmendmentWriter(summarylessPath));
                    }
                    finally
                    {
                        foreach (var p in new[] { indexedPath, crcPath, failedPath, statlessPath, noopPath, summarylessPath })
                            TryDelete(p);
                    }
                }

        private static string CreateIndexedAmendmentFixture(bool enableDataCrcs)
                {
                    var path = TempPath(enableDataCrcs ? "amend-crc" : "amend");
                    using var fs = File.Create(path);
                    using var rec = new McapRecorder(fs, null, new McapWriterOptions { ChunkSizeBytes = 128, EnableDataCrcs = enableDataCrcs }, leaveOpen: true);
                    rec.AddChannel(1, "/amend/a", "json", "Amend.A", "jsonschema", "{\"type\":\"object\"}");
                    rec.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"v\":\"a10\"}"));
                    rec.WriteMetadata("amend.existing", "{\"existing\":true}");
                    rec.AddAttachment("amend-existing.txt", "text/plain", Encoding.UTF8.GetBytes("existing"), 14910, 14911);
                    rec.Close();
                    return path;
                }

        private static string CreateStatlessSummaryFixture()
                {
                    var path = TempPath("amend-statless");
                    using var fs = File.Create(path);
                    using var writer = new McapWriter(fs, leaveOpen: true);
                    writer.WriteMagic();
                    writer.WriteHeader("amend", "tests");
                    writer.WriteSchema(1, "Amend.Statless", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                    writer.WriteChannel(1, 1, "/amend/statless", "json", new Dictionary<string, string>());
                    writer.WriteMessage(1, 0, 14930, 14930, Encoding.UTF8.GetBytes("{\"v\":\"statless\"}"));
                    writer.WriteDataEnd();
                    var summary = new McapFileSummary();
                    summary.Schemas.Add(new McapSchema { Id = 1, Name = "Amend.Statless", Encoding = "jsonschema", Data = Encoding.UTF8.GetBytes("{}") });
                    summary.Channels.Add(new McapChannel { Id = 1, SchemaId = 1, Topic = "/amend/statless", MessageEncoding = "json", Metadata = new Dictionary<string, string>() });
                    McapSummarySerializer.WriteSummaryAndFooter(writer, summary, writeSummaryOffsets: true, enableSummaryCrc: true);
                    writer.WriteMagic();
                    writer.Flush();
                    return path;
                }

        private static string CreateSummarylessFixture()
                {
                    var path = TempPath("amend-summaryless");
                    using var fs = File.Create(path);
                    using var rec = new McapRecorder(fs, null, new McapWriterOptions { UseChunking = false, RepeatSchemas = false, RepeatChannels = false, UseStatistics = false, UseSummaryOffsets = false, IndexTypes = McapIndexTypes.None }, leaveOpen: true);
                    rec.AddChannel(1, "/amend/summaryless", "json", "Amend.Summaryless", "jsonschema", "{}");
                    rec.WriteMessage(1, 1, Encoding.UTF8.GetBytes("{}"));
                    rec.Close();
                    return path;
                }

        private static uint ReadDataSectionCrc(string path)
                {
                    using var stream = File.OpenRead(path);
                    return new McapReader(stream).ReadTrailerInfo().DataSectionCrc;
                }

        private static IReadOnlyList<string> ReadMessagePayloads(string path)
                {
                    using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                    return reader.ReadMessages(new McapReadOptions { Order = McapReadOrder.FileOrder, MaxMessages = 0 })
                        .Select(m => Encoding.UTF8.GetString(m.Data)).ToList();
                }

        private static string TempPath(string tag) => Path.Combine(Path.GetTempPath(), $"u2f-{tag}-{Guid.NewGuid():N}.mcap");

        private static List<string> FindBackups(string path) => Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + "*.bak").ToList();

        private static void TryDelete(string path)
                {
                    try { if (File.Exists(path)) File.Delete(path); if (File.Exists(path + ".bak")) File.Delete(path + ".bak"); foreach (var b in FindBackups(path)) File.Delete(b); } catch { }
                }

        private sealed class FailingReplaceOperations : IMcapAmendmentFileOperations
                {
                    public int ReplaceCalls;
                    public void Replace(string sourcePath, string destinationPath, string backupPath) { ReplaceCalls++; throw new IOException("injected replace failure"); }
                    public void Move(string sourcePath, string destinationPath) => throw new IOException("unexpected move");
                    public bool Exists(string path) => File.Exists(path);
                }
    }
}
