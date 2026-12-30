// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP recorder close finalization and replay reload stream disposal tests.

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapStreamOwnershipTests
    {
        [Fact]
                public void RecorderCloseFinalizesAfterFailureAndReleasesOwnedFileStream()
                {
                    using (var ms = new MemoryStream())
                    using (var recorder = new McapRecorder(ms))
                    {
                        var failedField = typeof(McapRecorder).GetField("_recordingFailed", BindingFlags.Instance | BindingFlags.NonPublic);
                        Assert.NotNull(failedField);
                        failedField.SetValue(recorder, true);
                        recorder.Close();
                        Assert.True(HasTrailingMagic(ms.ToArray()));
                    }

                    var path = Path.Combine(Path.GetTempPath(), $"u2f-owned-stream-{Guid.NewGuid():N}.mcap");
                    try
                    {
                        var fileStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                        using (var recorder = new McapRecorder(fileStream, leaveOpen: false))
                        {
                            recorder.WriteMetadata("test", "{}");
                        }

                        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        {
                        }

                        Assert.True(HasTrailingMagic(File.ReadAllBytes(path)));
                    }
                    finally
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }

        [Fact]
                public void ReplayRejectsUnfinalizedFileAndDisposesPreviousStreamOnReload()
                {
                    var unfinalized = Path.Combine(Path.GetTempPath(), $"u2f-unfinalized-{Guid.NewGuid():N}.mcap");
                    var first = Path.Combine(Path.GetTempPath(), $"u2f-replay-first-{Guid.NewGuid():N}.mcap");
                    var second = Path.Combine(Path.GetTempPath(), $"u2f-replay-second-{Guid.NewGuid():N}.mcap");
                    try
                    {
                        var bytes = new byte[64];
                        Buffer.BlockCopy(McapWriter.Magic, 0, bytes, 0, McapWriter.Magic.Length);
                        File.WriteAllBytes(unfinalized, bytes);

                        var logger = new CaptureLogger();
                        var controller = new ReplayController(logger, null, null);
                        controller.Enable(unfinalized, playbackClock: null, recordingEnabled: false);
                        Assert.False(controller.IsEnabled);
                        Assert.Contains(Path.GetFileName(unfinalized), logger.LastError);
                        Assert.Contains("not finalized", logger.LastError);

                        File.WriteAllBytes(first, BuildMinimalSummaryOnlyMcap());
                        File.WriteAllBytes(second, BuildMinimalSummaryOnlyMcap());
                        using var engine = new McapReplayEngine();
                        var streamField = typeof(McapReplayEngine).GetField("_stream", BindingFlags.Instance | BindingFlags.NonPublic);
                        Assert.NotNull(streamField);
                        engine.Load(first);
                        var previousStream = Assert.IsAssignableFrom<Stream>(streamField.GetValue(engine));
                        engine.Load(second);
                        Assert.Throws<ObjectDisposedException>(() => _ = previousStream.Position);
                    }
                    finally
                    {
                        foreach (var path in new[] { unfinalized, first, second })
                        {
                            if (File.Exists(path))
                                File.Delete(path);
                        }
                    }
                }

        private static bool HasTrailingMagic(byte[] bytes)
                {
                    var magic = McapWriter.Magic;
                    if (bytes == null || bytes.Length < magic.Length)
                        return false;
                    for (var i = 0; i < magic.Length; i++)
                    {
                        if (bytes[bytes.Length - magic.Length + i] != magic[i])
                            return false;
                    }
                    return true;
                }

        private static byte[] BuildMinimalSummaryOnlyMcap()
                {
                    var ms = new MemoryStream();
                    var w = new McapWriter(ms, leaveOpen: true);
                    w.WriteMagic();
                    w.WriteHeader("", "test");
                    w.WriteDataEnd();
                    var sumStart = (ulong)ms.Position;
                    var schemaStart = (ulong)ms.Position;
                    w.WriteSchema(1, "test", "jsonschema", new byte[] { 1 });
                    var schemaLen = (ulong)ms.Position - schemaStart;
                    var sumOffStart = (ulong)ms.Position;
                    w.WriteSummaryOffset(0x03, schemaStart, schemaLen);
                    w.WriteFooter(sumStart, sumOffStart, 0);
                    w.WriteMagic();
                    w.Flush();
                    return ms.ToArray();
                }

        private sealed class CaptureLogger : IFoxgloveLogger
                {
                    public string LastError { get; private set; } = string.Empty;
                    public void LogWarning(string message) { }
                    public void LogError(string message) => LastError = message ?? string.Empty;
                }
    }
}
