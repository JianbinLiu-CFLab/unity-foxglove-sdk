// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Checks which rows share a chunk, when they are written, and what the chunk contains.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Xunit;
using Log = Rerun.LogMsg.V1Alpha1;

public sealed class RerunRowMergerTests
{
    private static readonly ManagedRerunEncoder KeepingEncoder =
        new(RerunRecordingCompression.None, RerunPayloadTargets.Rrd, keepSmallRows: true);

    private readonly List<IReadOnlyList<RerunRow>> _chunks = new();
    private readonly RerunRowMerger _merger;

    public RerunRowMergerTests() => _merger = new RerunRowMerger(rows => _chunks.Add(rows), delayMilliseconds: 200);

    private static RerunTimelineEntry[] AtFrame(long frame, string timeline = "frame",
        RerunTimelineKind kind = RerunTimelineKind.Sequence) => new[] { new RerunTimelineEntry(timeline, frame, kind) };

    private static RerunRow ScalarRow(string path, long frame)
        => KeepingEncoder.EncodeScalarMessage("rec", "app", path, frame * 0.5, AtFrame(frame)).Row!;

    private static RecordBatch ColumnsOf(EncodedRerunMessage chunk)
    {
        var arrow = Log.ArrowMsg.Parser.ParseFrom(chunk.RrdPayload);
        using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
        return reader.ReadNextRecordBatch();
    }

    private static long[] FramesOf(EncodedRerunMessage chunk)
        => ((Int64Array)ColumnsOf(chunk).Column("frame")).Values.ToArray();

    [Fact]
    public void RowsOfOneEntityBecomeOneChunk()
    {
        for (var frame = 1; frame <= 3; frame++) _merger.Add(ScalarRow("a", frame), nowMilliseconds: frame);
        _merger.Add(ScalarRow("b", 9), nowMilliseconds: 4);
        _merger.WriteAll();

        Assert.Equal(new[] { 3, 1 }, _chunks.Select(rows => rows.Count));
        var chunk = KeepingEncoder.EncodeRows(_chunks[0]);
        var columns = ColumnsOf(chunk);
        Assert.Equal(3, columns.Length);
        Assert.Equal("a", columns.Schema.Metadata["rerun:entity_path"]);
        Assert.Equal(new long[] { 1, 2, 3 }, FramesOf(chunk));
        var scalars = (ListArray)columns.Column("Scalars:scalars");
        Assert.Equal(new[] { 0.5, 1, 1.5 }, ((DoubleArray)scalars.Values).Values.ToArray());
        Assert.Equal(new[] { 1, 1, 1 }, Enumerable.Range(0, 3).Select(scalars.GetValueLength));
    }

    [Fact]
    public void DifferentColumnsAreNotMixed()
    {
        _merger.Add(ScalarRow("a", 1), 0);
        _merger.Add(KeepingEncoder.EncodeTextLogMessage("rec", "app", "a", "text", "INFO", AtFrame(2)).Row!, 0);
        _merger.WriteAll();

        Assert.Equal(new[] { 1, 1 }, _chunks.Select(rows => rows.Count));
    }

    [Theory]
    [InlineData("step", RerunTimelineKind.Sequence)]
    [InlineData("frame", RerunTimelineKind.DurationNs)]
    public void DifferentTimelinesAreNotMixed(string timeline, RerunTimelineKind kind)
    {
        _merger.Add(ScalarRow("a", 1), 0);
        _merger.Add(KeepingEncoder.EncodeScalarMessage("rec", "app", "a", 2, AtFrame(2, timeline, kind)).Row!, 0);
        _merger.WriteAll();

        Assert.Equal(new[] { 1, 1 }, _chunks.Select(rows => rows.Count));
    }

    [Fact]
    public void DifferentTimelineNamesCannotCollide()
    {
        RerunRow RowOn(params string[] timelines) => KeepingEncoder.EncodeScalarMessage("rec", "app", "a", 1,
            timelines.Select(name => new RerunTimelineEntry(name, 1, RerunTimelineKind.Sequence)).ToArray()).Row!;
        _merger.Add(RowOn("x\ny", "z"), 0);
        _merger.Add(RowOn("x", "y\nz"), 0);
        _merger.Add(RowOn("1:x", "z"), 0);
        _merger.Add(RowOn("x", "1:z"), 0);
        _merger.WriteAll();

        Assert.Equal(new[] { 1, 1, 1, 1 }, _chunks.Select(rows => rows.Count));
    }

    [Fact]
    public void RowsAreWrittenAfterTheDelay()
    {
        _merger.Add(ScalarRow("a", 1), nowMilliseconds: 1000);
        _merger.Add(ScalarRow("b", 1), nowMilliseconds: 1100);
        _merger.Add(ScalarRow("a", 2), nowMilliseconds: 1150);
        _merger.WriteDue(1199);
        Assert.Empty(_chunks);
        _merger.WriteDue(1200);
        Assert.Equal(2, Assert.Single(_chunks).Count);
        _merger.WriteDue(1300);
        Assert.Equal(new[] { 2, 1 }, _chunks.Select(rows => rows.Count));
        _merger.WriteAll();
        Assert.Equal(2, _chunks.Count);
    }

    [Fact]
    public void LargeGroupIsWrittenAtOnce()
    {
        var image = new byte[60_000];
        var expected = 0;
        while (_chunks.Count == 0 && expected < 100)
        {
            _merger.Add(KeepingEncoder.EncodeEncodedImageMessage(
                "rec", "app", "a", image, "image/png", AtFrame(expected)).Row!, nowMilliseconds: 0);
            expected++;
        }
        Assert.Equal(expected, Assert.Single(_chunks).Count);
        Assert.InRange(_chunks[0].Sum(row => row.Bytes),
            RerunRowMerger.MaximumGroupBytes, RerunRowMerger.MaximumGroupBytes + RerunRow.MaximumBytes);

        _merger.Add(ScalarRow("a", 1), nowMilliseconds: 10);
        _merger.WriteDue(209);
        Assert.Single(_chunks);
        _merger.WriteDue(210);
        Assert.Equal(2, _chunks.Count);
    }

    [Fact]
    public void StaticAndLargeRowsAreNotDelayed()
    {
        var fixedRow = KeepingEncoder.EncodeScalarMessage("rec", "app", "a", 1, System.Array.Empty<RerunTimelineEntry>());
        var large = KeepingEncoder.EncodeEncodedImageMessage("rec", "app", "a", new byte[70_000], "image/png", AtFrame(1));

        Assert.Null(fixedRow.Row);
        Assert.Null(large.Row);
        Assert.NotEmpty(fixedRow.RrdPayload);
        Assert.NotEmpty(large.RrdPayload);
        Assert.Empty(KeepingEncoder.EncodeScalarMessage("rec", "app", "a", 1, AtFrame(1)).RrdPayload);
        Assert.Null(new ManagedRerunEncoder().EncodeScalarMessage("rec", "app", "a", 1, AtFrame(1)).Row);
    }

    [Fact]
    public void RowsAreSortedById()
    {
        // Two threads can take their row IDs and chunk IDs in a different order.
        RerunRow RowWith(ulong rowId, ulong chunkId)
        {
            var id = new RerunTuid(5, chunkId);
            return new RerunRow("rec", "app", "a", id, RerunArrowIpcEncoder.BuildScalarRow(
                "a", 0, new RerunTuid(5, rowId), id, AtFrame((long)rowId)), AtFrame((long)rowId));
        }

        Assert.Equal(new long[] { 1, 2, 300 },
            FramesOf(KeepingEncoder.EncodeRows(new[] { RowWith(300, 1), RowWith(2, 7), RowWith(1, 9) })));
    }

    [Fact]
    public void MergedChunkHasItsOwnId()
    {
        var rows = new[] { ScalarRow("a", 1), ScalarRow("a", 2) };
        var single = ColumnsOf(KeepingEncoder.EncodeRows(new[] { rows[0] })).Schema.Metadata["rerun:id"];
        var merged = KeepingEncoder.EncodeRows(rows);
        var id = ColumnsOf(merged).Schema.Metadata["rerun:id"];

        Assert.Equal(RerunTuidGenerator.ToHexString(rows[0].ChunkId), single);
        Assert.DoesNotContain(id, rows.Select(row => RerunTuidGenerator.ToHexString(row.ChunkId)));
        Assert.Equal(id, RerunTuidGenerator.ToHexString(merged.ManifestChunkInfo!.ChunkId));
        Assert.Equal(id, IdOf(Log.ArrowMsg.Parser.ParseFrom(merged.RrdPayload)));
    }

    private static string IdOf(Log.ArrowMsg arrow)
        => arrow.ChunkId.TimeNs.ToString("X16") + arrow.ChunkId.Inc.ToString("X16");

    [Fact]
    public void ManifestHasTheFirstAndLastTime()
    {
        var info = KeepingEncoder.EncodeRows(new[] { ScalarRow("a", 7), ScalarRow("a", 3), ScalarRow("a", 5) })
            .ManifestChunkInfo!;

        var timeline = Assert.Single(info.Timelines);
        Assert.Equal(3, timeline.First);
        Assert.Equal(7, timeline.Last);
        Assert.Equal(3ul, info.RowCount);
        Assert.Equal(3ul, Assert.Single(info.Components).NumRows);
    }

    [Theory]
    [MemberData(nameof(MergeableKinds))]
    public void EveryKindOfRowCanBeMerged(string kind)
    {
        var encode = Kinds[kind];
        var rows = new[] { encode(1, 0).Row!, encode(2, 2).Row!, encode(3, 1).Row! };
        var singles = rows.Select(row => ColumnsOf(KeepingEncoder.EncodeRows(new[] { row }))).ToList();
        var merged = ColumnsOf(KeepingEncoder.EncodeRows(rows));

        Assert.Equal(3, merged.Length);
        for (var column = 0; column < merged.ColumnCount; column++)
            for (var row = 0; row < rows.Length; row++)
                Assert.Equal(ValuesIn(singles[row].Column(column).Data, 0), ValuesIn(merged.Column(column).Data, row));
    }

    public static IEnumerable<object[]> MergeableKinds => Kinds.Keys.Select(name => new object[] { name });

    private static readonly Dictionary<string, Func<long, int, EncodedRerunMessage>> Kinds = new()
    {
        ["TextLog"] = (t, n) => KeepingEncoder.EncodeTextLogMessage("rec", "app", "a", new string('\u81C2', n), "INFO", AtFrame(t)),
        ["Scalars"] = (t, n) => KeepingEncoder.EncodeScalarMessage("rec", "app", "a", n, AtFrame(t)),
        ["Transform3D"] = (t, n) => KeepingEncoder.EncodeTransform3DMessage("rec", "app", "a", n, 2, 3, 0, 0, 0, 1, AtFrame(t)),
        ["Pinhole"] = (t, n) => KeepingEncoder.EncodePinholeMessage("rec", "app", "a", new RerunPinhole(4 + n, 3, 1, 1, 2, 1.5f, 1, 0, 0), AtFrame(t)),
        ["EncodedImage"] = (t, n) => KeepingEncoder.EncodeEncodedImageMessage("rec", "app", "a", Enumerable.Range(1, n).Select(i => (byte)i).ToArray(), "image/png", AtFrame(t)),
        ["Boxes3D"] = (t, n) => KeepingEncoder.EncodeBoxes3DMessage("rec", "app", "a", Enumerable.Range(1, n).Select(i => new RerunBox3D(new RerunVec3(i, 0, 0), new RerunVec3(1, 1, i), new RerunQuat(0, 0, 0, 1), (uint)i)).ToList(), AtFrame(t)),
        ["LineStrips3D"] = (t, n) => KeepingEncoder.EncodeLineStrips3DMessage("rec", "app", "a", Enumerable.Range(1, n).Select(i => new RerunLineStrip3D(new[] { new RerunVec3(i, 0, 0), new RerunVec3(0, i, 0) }, (uint)i)).ToList(), AtFrame(t)),
        ["Points3D"] = (t, n) => KeepingEncoder.EncodePoints3DMessage("rec", "app", "a", Enumerable.Range(1, n).Select(i => new RerunPoint3D(new RerunVec3(i, 0, 0), (uint)i, 1)).ToList(), AtFrame(t)),
        ["Clear"] = (t, n) => KeepingEncoder.EncodeClearMessage("rec", "app", "a", n == 2, AtFrame(t)),
    };

    /// Writes one value with everything below it as text, independent of offsets and padding.
    private static string ValuesIn(ArrayData data, int index)
    {
        var array = ArrowArrayFactory.BuildArray(data);
        switch (array)
        {
            case ListArray list:
                return "[" + string.Join(",", Enumerable.Range(list.ValueOffsets[index], list.GetValueLength(index))
                    .Select(i => ValuesIn(list.Values.Data, i))) + "]";
            case FixedSizeListArray tuple:
                var size = ((Apache.Arrow.Types.FixedSizeListType)data.DataType).ListSize;
                return "(" + string.Join(",", Enumerable.Range(index * size, size)
                    .Select(i => ValuesIn(tuple.Values.Data, i))) + ")";
            case Apache.Arrow.Arrays.FixedSizeBinaryArray id: return Convert.ToHexString(id.GetBytes(index));
            case StringArray text: return text.GetString(index);
            case BooleanArray flag: return flag.GetValue(index).ToString()!;
            case DoubleArray number: return number.GetValue(index).ToString()!;
            case FloatArray number: return number.GetValue(index).ToString()!;
            case Int64Array number: return number.GetValue(index).ToString()!;
            case UInt32Array number: return number.GetValue(index).ToString()!;
            case UInt8Array number: return number.GetValue(index).ToString()!;
            default: throw new NotSupportedException(array.GetType().Name);
        }
    }
}
