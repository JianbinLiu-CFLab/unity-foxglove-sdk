// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Checks the row that clears an entity.

using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Xunit;
using Log = Rerun.LogMsg.V1Alpha1;

public sealed class RerunClearTests
{
    private static readonly RerunTimelineEntry[] AtFrameEight =
        { new RerunTimelineEntry("frame", 8, RerunTimelineKind.Sequence) };

    private static RecordBatch RowOf(EncodedRerunMessage message)
    {
        var arrow = Log.ArrowMsg.Parser.ParseFrom(message.RrdPayload);
        using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
        return reader.ReadNextRecordBatch();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearMatchesTheOfficialColumn(bool recursive)
    {
        using var row = RowOf(
            new ManagedRerunEncoder().EncodeClearMessage("rec", "app", "world/robot", recursive, AtFrameEight));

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
