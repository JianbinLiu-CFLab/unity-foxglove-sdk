// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Checks the row that clears an entity and the rows that belong to no time.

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

public sealed class RerunClearAndStaticTests
{
    private static readonly IReadOnlyList<RerunTimelineEntry> AtFrameEight =
        new[] { new RerunTimelineEntry("frame", 8, RerunTimelineKind.Sequence) };

    private static readonly Dictionary<string, Func<IReadOnlyList<RerunTimelineEntry>, EncodedRerunMessage>> RowKinds =
        new Dictionary<string, Func<IReadOnlyList<RerunTimelineEntry>, EncodedRerunMessage>>
        {
            ["TextLog"] = t => new ManagedRerunEncoder().EncodeTextLogMessage("rec", "app", "a", "text", "INFO", t),
            ["Scalars"] = t => new ManagedRerunEncoder().EncodeScalarMessage("rec", "app", "a", 1, t),
            ["Transform3D"] = t => new ManagedRerunEncoder().EncodeTransform3DMessage("rec", "app", "a", 1, 2, 3, 0, 0, 0, 1, t),
            ["Pinhole"] = t => new ManagedRerunEncoder().EncodePinholeMessage("rec", "app", "a", new RerunPinhole(4, 3, 1, 1, 2, 1.5f, 1, 0, 0), t),
            ["EncodedImage"] = t => new ManagedRerunEncoder().EncodeEncodedImageMessage("rec", "app", "a", new byte[] { 1 }, "image/png", t),
            ["Boxes3D"] = t => new ManagedRerunEncoder().EncodeBoxes3DMessage("rec", "app", "a", System.Array.Empty<RerunBox3D>(), t),
            ["LineStrips3D"] = t => new ManagedRerunEncoder().EncodeLineStrips3DMessage("rec", "app", "a", System.Array.Empty<RerunLineStrip3D>(), t),
            ["Points3D"] = t => new ManagedRerunEncoder().EncodePoints3DMessage("rec", "app", "a", System.Array.Empty<RerunPoint3D>(), t),
            ["Clear"] = t => new ManagedRerunEncoder().EncodeClearMessage("rec", "app", "a", true, t)
        };

    public static IEnumerable<object[]> RowKindNames => RowKinds.Keys.Select(name => new object[] { name });

    private static RecordBatch RowOf(EncodedRerunMessage message, out Log.ArrowMsg arrow)
    {
        arrow = Log.ArrowMsg.Parser.ParseFrom(message.RrdPayload);
        using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
        return reader.ReadNextRecordBatch();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearMatchesTheOfficialColumn(bool recursive)
    {
        using var row = RowOf(
            new ManagedRerunEncoder().EncodeClearMessage("rec", "app", "world/robot", recursive, AtFrameEight), out _);

        Assert.Equal("world/robot", row.Schema.Metadata["rerun:entity_path"]);
        var field = row.Schema.GetFieldByName("Clear:is_recursive");
        Assert.Equal("rerun.archetypes.Clear", field.Metadata["rerun:archetype"]);
        Assert.Equal("Clear:is_recursive", field.Metadata["rerun:component"]);
        Assert.Equal("rerun.components.ClearIsRecursive", field.Metadata["rerun:component_type"]);
        var column = Assert.IsType<ListArray>(row.Column("Clear:is_recursive"));
        Assert.Equal(1, column.GetValueLength(0));
        Assert.Equal(recursive, Assert.IsType<BooleanArray>(column.Values).GetValue(0));
    }

    [Theory]
    [MemberData(nameof(RowKindNames))]
    public void RowsWithoutTimelinesAreStatic(string kind)
    {
        var message = RowKinds[kind](System.Array.Empty<RerunTimelineEntry>());
        using var row = RowOf(message, out var arrow);

        Assert.True(message.IsStatic);
        Assert.True(arrow.IsStatic);
        Assert.NotNull(message.ManifestChunkInfo);
        Assert.True(message.ManifestChunkInfo.IsStatic);
        Assert.DoesNotContain(row.Schema.FieldsList, field => field.Name == "frame");
    }

    [Theory]
    [MemberData(nameof(RowKindNames))]
    public void RowsWithATimelineAreNotStatic(string kind)
    {
        var message = RowKinds[kind](AtFrameEight);
        using var row = RowOf(message, out var arrow);

        Assert.False(message.IsStatic);
        Assert.False(arrow.IsStatic);
        Assert.Equal(8, Assert.IsType<Int64Array>(row.Column("frame")).GetValue(0));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void ClearNeedsAPath(string path)
    {
        var file = Path.GetTempFileName();
        try
        {
            using var output = new RerunOutputSession(new RerunOutputSessionOptions { RrdPath = file });
            Assert.Equal(RerunOutputs.None, output.WriteClear(path, false, RerunTimelineSnapshot.Create(1, 1)));
            Assert.Equal(RerunOutputs.File, output.WriteClear("world", false, RerunTimelineSnapshot.Create(1, 1)));
        }
        finally { File.Delete(file); }
    }
}
