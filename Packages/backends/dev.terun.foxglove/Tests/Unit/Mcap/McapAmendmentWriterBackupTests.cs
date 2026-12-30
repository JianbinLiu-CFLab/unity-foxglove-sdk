// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP amendment CRC policy and unique backups.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;
using Unity.FoxgloveSDK.Core;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.Core;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Amends indexed MCAP files without losing the original or an existing backup.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapAmendmentWriterBackupTests
    {
        /// <summary>Amendment attachments carry a CRC by default and none when CRCs are disabled.</summary>
        [Fact]
        public void AmendmentAttachmentsFollowTheCrcPolicy()
        {
            RunInAmendmentDirectory(directory =>
            {
                var crcPath = WriteIndexedRecording(directory, "crc");
                var noCrcPath = WriteIndexedRecording(directory, "no-crc");
                using (var writer = new McapAmendmentWriter(crcPath))
                {
                    writer.AddAttachment("crc.txt", "text/plain", Encoding.UTF8.GetBytes("crc-on"), logTimeNs: 16370, createTimeNs: 16371);
                    writer.Close();
                }
                using (var writer = new McapAmendmentWriter(noCrcPath, enableCrcs: false))
                {
                    writer.AddAttachment("no-crc.txt", "text/plain", Encoding.UTF8.GetBytes("crc-off"), logTimeNs: 16372, createTimeNs: 16373);
                    writer.Close();
                }

                using var crcReader = McapIndexedReader.OpenRead(crcPath, McapSequentialReadLimits.UnlimitedForTests);
                var withCrc = crcReader.ReadAttachment(crcReader.AttachmentIndexes.Single(index => index.Name == "crc.txt"));
                using var noCrcReader = McapIndexedReader.OpenRead(noCrcPath, McapSequentialReadLimits.UnlimitedForTests);
                var withoutCrc = noCrcReader.ReadAttachment(noCrcReader.AttachmentIndexes.Single(index => index.Name == "no-crc.txt"));

                Assert.NotEqual(0u, withCrc.Crc);
                Assert.True(withCrc.CrcValid);
                Assert.Equal(0u, withoutCrc.Crc);
                Assert.True(withoutCrc.CrcValid);
            });
        }

        /// <summary>Amending keeps a pre-existing fixed <c>.bak</c> file and writes a separate unique backup.</summary>
        [Fact]
        public void AmendmentKeepsAnExistingFixedBackupAndWritesAUniqueOne()
        {
            RunInAmendmentDirectory(directory =>
            {
                var path = WriteIndexedRecording(directory, "backup");
                var original = File.ReadAllBytes(path);
                var fixedBackup = path + ".bak";
                File.WriteAllText(fixedBackup, "fixed backup must survive");

                using (var writer = new McapAmendmentWriter(path))
                {
                    writer.AddMetadata("amendment.backup", new Dictionary<string, string> { ["value"] = "backup" });
                    writer.Close();
                }

                Assert.Equal("fixed backup must survive", File.ReadAllText(fixedBackup));
                var uniqueBackup = Assert.Single(BackupsOf(path), backup => backup != fixedBackup);
                Assert.Equal(original, File.ReadAllBytes(uniqueBackup));
            });
        }

        private static void RunInAmendmentDirectory(Action<string> test)
        {
            var directory = Path.Combine(Path.GetTempPath(), "u2f-amend-backup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                test(directory);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private static string WriteIndexedRecording(string directory, string name)
        {
            var path = Path.Combine(directory, name + ".mcap");
            using var file = File.Create(path);
            using var recorder = new McapRecorder(file, null, chunkSizeBytes: 128, leaveOpen: true);
            recorder.AddChannel(1, "/amendment/a", "json", "Amendment.A", "jsonschema", "{\"type\":\"object\"}");
            recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"value\":\"a10\"}"));
            recorder.Close();
            return path;
        }

        private static string[] BackupsOf(string path)
            => Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + "*.bak");

        [Fact]
                public void AmendmentWriterAllowsConcurrentReadersAndDisposeSwallowsCloseFailures()
                {
                    var path = Path.Combine(Path.GetTempPath(), "u2f-amend-shared-" + Guid.NewGuid().ToString("N") + ".mcap");
                    try
                    {
                        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read))
                        using (var recorder = new McapRecorder(stream, null, chunkSizeBytes: 4096, compression: "", leaveOpen: true))
                        {
                            recorder.AddChannel(1, "/amend/shared", "json", "amend.Shared", "jsonschema", "{}");
                            recorder.WriteMessage(1, 1, new byte[] { 1 });
                            recorder.Close();
                        }

                        var original = File.ReadAllBytes(path);
                        var operations = new ThrowingReplaceOperations();
                        var writer = new McapAmendmentWriter(path, enableCrcs: true, operations);
                        using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                            Assert.Equal(original.Length, reader.Length);

                        writer.AddAttachment("pending.txt", "text/plain", new byte[] { 2 }, 1);
                        writer.Dispose();

                        Assert.Equal(1, operations.ReplaceCalls);
                        Assert.Equal(original, File.ReadAllBytes(path));
                    }
                    finally
                    {
                        File.Delete(path);
                    }
                }

        private sealed class ThrowingReplaceOperations : IMcapAmendmentFileOperations
                {
                    public int ReplaceCalls { get; private set; }

                    public void Replace(string sourcePath, string destinationPath, string backupPath)
                    {
                        ReplaceCalls++;
                        throw new IOException("injected replace failure");
                    }

                    public void Move(string sourcePath, string destinationPath)
                        => throw new IOException("unexpected move");

                    public bool Exists(string path) => File.Exists(path);
                }
}
}
