// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Writes small recordings and prints column values for the reader tests.

using System.Globalization;
using Apache.Arrow;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;

/// <summary>Recordings in memory for the reader tests.</summary>
internal static class RrdSampleFiles
{
    internal static readonly RerunTimelineEntry[] SampleTimes =
    {
        new("frame", 7, RerunTimelineKind.Sequence),
        new("source_time", 1_700_000_000_000_000_123, RerunTimelineKind.TimestampNs),
        new("elapsed", -5, RerunTimelineKind.DurationNs),
    };

    internal static RerunTimelineEntry[] FrameTime(long frame) => new[] { new RerunTimelineEntry("frame", frame, RerunTimelineKind.Sequence) };

    /// <summary>Writes one recording: every call of the callback is one message.</summary>
    internal static byte[] RecordingOf(
        Action<ManagedRerunEncoder, Action<EncodedRerunMessage>> log,
        RerunRecordingCompression compression = RerunRecordingCompression.None,
        bool withIndex = true)
    {
        using var file = new MemoryStream();
        var encoder = new ManagedRerunEncoder(compression, RerunPayloadTargets.Rrd);
        var backend = new RrdRerunBackend(new RrdWriter(file));
        backend.Initialize(new RerunRuntime("app", backend));
        backend.Write(encoder.EncodeSetStoreInfoMessage("rec", "app"));
        log(encoder, backend.Write);
        if (withIndex) backend.Shutdown();
        return file.ToArray();
    }

    /// <summary>One row of every kind that the package writes.</summary>
    internal static byte[] EveryKind(RerunRecordingCompression compression) => RecordingOf((encoder, write) =>
    {
        var none = System.Array.Empty<RerunTimelineEntry>();
        write(encoder.EncodeViewCoordinatesMessage("rec", "app", "world", 3, 1, 6));
        write(encoder.EncodeScalarMessage("rec", "app", "/plots/value", 0.1, SampleTimes));
        write(encoder.EncodeTextLogMessage("rec", "app", "logs", "Arm 臂", "WARN", SampleTimes));
        write(encoder.EncodeTransform3DMessage("rec", "app", "world/arm", 1, 2, 3, 0, 0, 0.6f, 0.8f, SampleTimes, "base"));
        write(encoder.EncodePinholeMessage("rec", "app", "world/cam", new RerunPinhole(4, 2, 5, 6, 2, 1, 0.5f, 0x01020304, 0.25f), SampleTimes));
        write(encoder.EncodeEncodedImageMessage("rec", "app", "world/image", new byte[] { 0, 255, 7 }, "image/png", SampleTimes));
        write(encoder.EncodeBoxes3DMessage("rec", "app", "world/box", new[]
        {
            new RerunBox3D(new RerunVec3(1, 2, 3), new RerunVec3(4, 5, 6), new RerunQuat(0, 0, 0, 1), 0xFF0000FF)
        }, none));
        write(encoder.EncodeLineStrips3DMessage("rec", "app", "world/lines", new[]
        {
            new RerunLineStrip3D(new[] { new RerunVec3(0, 0, 0), new RerunVec3(1, 0, 0) }, 5),
            new RerunLineStrip3D(new[] { new RerunVec3(2, 0, 0) }, 6)
        }, SampleTimes));
        write(encoder.EncodePoints3DMessage("rec", "app", "world/points", new[]
        {
            new RerunPoint3D(new RerunVec3(1, 2, 3), 8, 0.5f), new RerunPoint3D(new RerunVec3(4, 5, 6), 9, 1.5f)
        }, SampleTimes));
        write(encoder.EncodeClearMessage("rec", "app", "world/points", true, SampleTimes));
    }, compression);

    internal static List<RrdChunk> StreamedChunks(byte[] file, RrdReadOptions? options = null)
    {
        using var reader = new RrdStreamingReader(new MemoryStream(file), options);
        return RemainingChunks(reader);
    }

    internal static List<RrdChunk> RemainingChunks(RrdStreamingReader reader)
    {
        var chunks = new List<RrdChunk>();
        while (reader.TryRead(out var chunk)) chunks.Add(chunk);
        return chunks;
    }

    /// <summary>All values of a chunk as text, so that two chunks can be compared.</summary>
    internal static string TextOf(RrdChunk chunk)
        => $"{chunk.RecordingId} {chunk.ApplicationId} {chunk.EntityPath} {(chunk.IsStatic ? "static" : "timed")} {chunk.RowCount}\n"
            + $"RowId {string.Join(",", chunk.RowIds.Select(RerunTuidGenerator.ToHexString))}\n"
            + string.Concat(chunk.Timelines.Select(time => $"{time.Name} {time.Kind} {string.Join(",", time.Values)}\n"))
            + string.Concat(chunk.Columns.Select(column => $"{column.Name} {column.Archetype} {column.ComponentType} {TextOf(column.Values)}\n"));

    internal static string TextOf(IArrowArray values)
        => "[" + string.Join(",", Enumerable.Range(0, values.Length).Select(i => ItemText(values, i))) + "]";

    internal static string ItemText(IArrowArray values, int index)
    {
        if (values.IsNull(index)) return "null";
        var invariant = CultureInfo.InvariantCulture;
        return values switch
        {
            StringArray text => text.GetString(index),
            ListArray list => TextOf(list.GetSlicedValues(index)),
            FixedSizeListArray list => TextOf(list.GetSlicedValues(index)),
            BooleanArray flags => flags.GetValue(index) == true ? "true" : "false",
            FloatArray numbers => numbers.GetValue(index)!.Value.ToString("R", invariant),
            DoubleArray numbers => numbers.GetValue(index)!.Value.ToString("R", invariant),
            UInt8Array numbers => numbers.GetValue(index)!.Value.ToString(invariant),
            UInt32Array numbers => numbers.GetValue(index)!.Value.ToString(invariant),
            Int64Array numbers => numbers.GetValue(index)!.Value.ToString(invariant),
            Int32Array numbers => numbers.GetValue(index)!.Value.ToString(invariant),
            _ => $"({values.GetType().Name})"
        };
    }
}
