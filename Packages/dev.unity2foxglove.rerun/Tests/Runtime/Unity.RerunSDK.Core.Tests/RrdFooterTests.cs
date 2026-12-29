// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Exercises Phase9 Rrd Footer Tests behavior for release and regression validation.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Util;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Xunit;
using static RrdSampleFiles;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;
/// <summary>
/// Regression tests for Phase9 RRD Footer Tests.
/// They do not run together with other tests, because one of them measures the memory of the whole process.
/// </summary>
[Collection(nameof(RerunBusyThreadPoolTests))]
public class RrdFooterTests
{
    private const int StreamHeaderSize = 12;
    private const uint StreamFooterCrcSeed = 7850921;

    private static readonly List<RerunTimelineEntry> Timeline = new()
    {
        new("frame", 1, RerunTimelineKind.Sequence)
    };

    [Fact]
    public void Backend_shutdown_writes_end_footer_and_stream_footer()
    {
        var bytes = WriteScalarRrd(callFlushBeforeShutdown: false);

        var footer = ReadStreamFooter(bytes);
        Assert.True(footer.Start > StreamHeaderSize);
        Assert.True(footer.Length > 0);

        var footerPayload = new byte[footer.Length];
        System.Array.Copy(bytes, (long)footer.Start, footerPayload, 0, footerPayload.Length);
        Assert.Equal(footer.Crc, XxHash32.Compute(footerPayload, StreamFooterCrcSeed));

        var endHeaderOffset = (long)footer.Start - RrdConstants.MessageHeaderSize;
        Assert.Equal(RrdConstants.MsgKindEnd, BitConverter.ToUInt64(bytes, (int)endHeaderOffset));
        Assert.Equal(footer.Length, BitConverter.ToUInt64(bytes, (int)endHeaderOffset + 8));

        var rrdFooter = RerunLogMsg.RrdFooter.Parser.ParseFrom(footerPayload);
        Assert.Single(rrdFooter.Manifests);
        Assert.NotNull(rrdFooter.Manifests[0].StoreId);
        Assert.NotNull(rrdFooter.Manifests[0].SorbetSchema);
        Assert.NotNull(rrdFooter.Manifests[0].Data);
        Assert.True(rrdFooter.Manifests[0].HasSorbetSchemaSha256);
        Assert.Equal(32, rrdFooter.Manifests[0].SorbetSchemaSha256.Length);
    }

    [Fact]
    public void Backend_flush_does_not_finalize_rrd()
    {
        var bytes = WriteScalarRrd(callFlushBeforeShutdown: true);

        var footer = ReadStreamFooter(bytes);
        Assert.True(footer.Start > StreamHeaderSize);
        Assert.True(footer.Length > 0);
    }

    [Fact]
    public void FooterHasTheFirstAndLastTime()
    {
        var encoder = new ManagedRerunEncoder(RerunRecordingCompression.None, RerunPayloadTargets.Rrd, keepSmallRows: true);
        var rows = new long[] { 7, 3, 5 }.Select(frame => encoder.EncodeScalarMessage(
            "rec", "app", "a", frame, new[] { new RerunTimelineEntry("frame", frame, RerunTimelineKind.Sequence) }).Row!);
        using var file = new MemoryStream();
        var backend = new RrdRerunBackend(new RrdWriter(file));
        backend.Initialize(new RerunRuntime("app", backend));
        backend.Write(encoder.EncodeSetStoreInfoMessage("rec", "app"));
        backend.Write(encoder.EncodeRows(rows.ToList()));
        backend.Shutdown();

        using var index = IndexOf(file.ToArray());
        Assert.Equal(1, index.Length);
        Assert.Equal(3ul, ((UInt64Array)index.Column("chunk_num_rows")).GetValue(0));
        foreach (var column in new[] { "frame", "frame:Scalars:scalars" })
        {
            Assert.Equal(3, ((Int64Array)index.Column(column + ":start")).GetValue(0));
            Assert.Equal(7, ((Int64Array)index.Column(column + ":end")).GetValue(0));
        }
    }

    [Fact]
    public void ALongRecordingKeepsLittleMemoryPerChunk()
    {
        const int chunks = 5000;
        var encoder = new ManagedRerunEncoder(RerunRecordingCompression.None, RerunPayloadTargets.Rrd);
        var backend = new RrdRerunBackend(new RrdWriter(Stream.Null));
        backend.Initialize(new RerunRuntime("app", backend));
        void Write(int frame) => backend.Write(encoder.EncodeTransform3DMessage(
            "rec", "app", $"world/arm_{frame % 20}", 1, 2, 3, 0, 0, 0, 1, FrameTime(frame)));
        for (var frame = 0; frame < 20; frame++) Write(frame);
        var before = GC.GetTotalMemory(forceFullCollection: true);
        for (var frame = 0; frame < chunks; frame++) Write(frame);

        Assert.InRange((GC.GetTotalMemory(forceFullCollection: true) - before) / chunks, long.MinValue, 400);
        GC.KeepAlive(backend);
    }

    [Fact]
    public void StoppingALongRecordingCopiesItsIndexOnlyAFewTimes()
    {
        var encoder = new ManagedRerunEncoder(RerunRecordingCompression.None, RerunPayloadTargets.Rrd);
        var file = new MemoryStream(32 * 1024 * 1024);
        var backend = new RrdRerunBackend(new RrdWriter(file));
        backend.Initialize(new RerunRuntime("app", backend));
        var message = encoder.EncodeTransform3DMessage("rec", "app", "world/arm", 1, 2, 3, 0, 0, 0, 1, FrameTime(1));
        for (var chunk = 0; chunk < 20000; chunk++) backend.Write(message);

        var sizeWithoutIndex = file.Length;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        backend.Shutdown();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

        Assert.InRange(allocated / (double)(file.Length - sizeWithoutIndex), 0, 3);
    }

    [Theory]
    [InlineData("", 0x02CC5D05u)]
    [InlineData("a", 0x550D7456u)]
    [InlineData("abc", 0x32D153FFu)]
    [InlineData("Nobody inspects the spammish repetition", 0xE2293B2Fu)]
    public void ChecksumIsTheSameForEverySplit(string text, uint expected)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);
        Assert.Equal(expected, XxHash32.Compute(bytes, 0));
        for (var first = 0; first <= bytes.Length; first++)
            for (var second = first; second <= bytes.Length; second++)
            {
                var hash = new XxHash32.Running(0);
                hash.Append(bytes, 0, first);
                hash.Append(bytes, first, second - first);
                hash.Append(bytes, second, bytes.Length - second);
                Assert.Equal(expected, hash.Result);
            }
    }

    [Fact]
    public void ChunksWithOtherColumnsOrTimelinesKeepTheirOwnValues()
    {
        using var index = IndexOf(RecordingOf((encoder, write) =>
        {
            write(encoder.EncodeScalarMessage("rec", "app", "a", 1, FrameTime(1)));
            write(encoder.EncodeTextLogMessage("rec", "app", "b", "text", "INFO", SampleTimes));
            write(encoder.EncodeScalarMessage("rec", "app", "c", 2, SampleTimes));
            write(encoder.EncodeScalarMessage("rec", "app", "d", 3, System.Array.Empty<RerunTimelineEntry>()));
            write(encoder.EncodeScalarMessage("rec", "app", "a", 4, FrameTime(9)));
        }));

        long?[] Times(string column) => Enumerable.Range(0, index.Length)
            .Select(row => index.Column(column) switch
            {
                Int64Array numbers => numbers.GetValue(row),
                TimestampArray times => times.GetValue(row),
                DurationArray durations => durations.GetValue(row),
                var other => throw new InvalidDataException(other.GetType().Name),
            }).ToArray();
        ulong?[] Counts(string column) => Enumerable.Range(0, index.Length)
            .Select(row => ((UInt64Array)index.Column(column)).GetValue(row)).ToArray();
        bool?[] Flags(string column) => Enumerable.Range(0, index.Length)
            .Select(row => ((BooleanArray)index.Column(column)).GetValue(row)).ToArray();

        Assert.Equal(new[] { "a", "b", "c", "d", "a" }, Enumerable.Range(0, index.Length)
            .Select(row => ((StringArray)index.Column("chunk_entity_path")).GetString(row)));
        Assert.Equal(new bool?[] { false, false, false, true, false }, Flags("chunk_is_static"));
        Assert.Equal(new bool?[] { false, false, false, true, false }, Flags("Scalars:scalars:has_static_data"));
        Assert.Equal(new long?[] { 1, 7, 7, null, 9 }, Times("frame:start"));
        Assert.Equal(new long?[] { null, -5, -5, null, null }, Times("elapsed:end"));
        Assert.Equal(new long?[] { 1, null, 7, null, 9 }, Times("frame:Scalars:scalars:start"));
        Assert.Equal(new long?[] { null, null, -5, null, null }, Times("elapsed:Scalars:scalars:end"));
        Assert.Equal(new ulong?[] { 1, 0, 1, 0, 1 }, Counts("frame:Scalars:scalars:num_rows"));
        Assert.Equal(new ulong?[] { 0, 1, 0, 0, 0 }, Counts("frame:TextLog:text:num_rows"));
    }

    private static RecordBatch IndexOf(byte[] file)
    {
        var place = ReadStreamFooter(file);
        var manifest = RerunLogMsg.RrdFooter.Parser.ParseFrom(file, (int)place.Start, (int)place.Length).Manifests.Single();
        using var reader = new ArrowStreamReader(new MemoryStream(manifest.Data.Payload.ToByteArray()));
        return reader.ReadNextRecordBatch();
    }

    private static byte[] WriteScalarRrd(bool callFlushBeforeShutdown)
    {
        var encoder = new ManagedRerunEncoder();
        const string recordingId = "phase9-footer-test";
        const string appId = "unity2rerun_phase9";

        using var ms = new MemoryStream();
        using var writer = new RrdWriter(ms);
        var backend = new RrdRerunBackend(writer);
        var runtime = new RerunRuntime(appId, backend);

        backend.Initialize(runtime);
        backend.Write(encoder.EncodeSetStoreInfoMessage(recordingId, appId));
        backend.Write(encoder.EncodeScalarMessage(recordingId, appId, "metrics/fps", 60.0, Timeline));

        if (callFlushBeforeShutdown)
        {
            backend.Flush();
            backend.Write(encoder.EncodeScalarMessage(recordingId, appId, "metrics/fps", 61.0, Timeline));
        }

        backend.Shutdown();
        return ms.ToArray();
    }

    private static (ulong Start, ulong Length, uint Crc) ReadStreamFooter(byte[] bytes)
    {
        Assert.True(bytes.Length >= RrdConstants.StreamFooterFixedSize);

        var fixedOffset = bytes.Length - 12;
        Assert.Equal((byte)'R', bytes[fixedOffset]);
        Assert.Equal((byte)'R', bytes[fixedOffset + 1]);
        Assert.Equal((byte)'F', bytes[fixedOffset + 2]);
        Assert.Equal((byte)'2', bytes[fixedOffset + 3]);
        Assert.Equal((byte)'F', bytes[fixedOffset + 4]);
        Assert.Equal((byte)'O', bytes[fixedOffset + 5]);
        Assert.Equal((byte)'O', bytes[fixedOffset + 6]);
        Assert.Equal((byte)'T', bytes[fixedOffset + 7]);
        Assert.Equal(1u, BitConverter.ToUInt32(bytes, fixedOffset + 8));

        var dynamicOffset = bytes.Length - RrdConstants.StreamFooterFixedSize;
        var start = BitConverter.ToUInt64(bytes, dynamicOffset);
        var len = BitConverter.ToUInt64(bytes, dynamicOffset + 8);
        var crc = BitConverter.ToUInt32(bytes, dynamicOffset + 16);
        return (start, len, crc);
    }
}
