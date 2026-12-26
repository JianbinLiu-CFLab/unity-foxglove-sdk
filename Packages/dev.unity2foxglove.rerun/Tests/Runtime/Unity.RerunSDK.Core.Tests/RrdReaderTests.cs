// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Reads recordings back and compares every value with what was written.

using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using static RrdSampleFiles;

/// <summary>Tests of the two readers with complete files.</summary>
public class RrdReaderTests
{
    [Theory]
    [InlineData((int)RerunRecordingCompression.None)]
    [InlineData((int)RerunRecordingCompression.Lz4)]
    public void ChunksHaveEveryValueThatWasWritten(int compression)
    {
        var chunks = StreamedChunks(EveryKind((RerunRecordingCompression)compression));

        const string row = "timed 1\nframe Sequence 7\nsource_time TimestampNs 1700000000000000123\nelapsed DurationNs -5\n";
        var expected = new[]
        {
            "/world static 1\nViewCoordinates:xyz rerun.archetypes.ViewCoordinates rerun.components.ViewCoordinates [[[3,1,6]]]\n",
            "/plots/value " + row + "Scalars:scalars rerun.archetypes.Scalars rerun.components.Scalar [[0.1]]\n",
            "/logs " + row + "TextLog:text rerun.archetypes.TextLog rerun.components.Text [[Arm 臂]]\n"
                + "TextLog:level rerun.archetypes.TextLog rerun.components.TextLogLevel [[WARN]]\n",
            "/world/arm " + row + "Transform3D:translation rerun.archetypes.Transform3D rerun.components.Translation3D [[[1,2,3]]]\n"
                + "Transform3D:quaternion rerun.archetypes.Transform3D rerun.components.RotationQuat [[[0,0,0.6,0.8]]]\n"
                + "Transform3D:parent_frame rerun.archetypes.Transform3D rerun.components.TransformFrameId [[base]]\n",
            "/world/cam " + row + "Pinhole:image_from_camera rerun.archetypes.Pinhole rerun.components.PinholeProjection [[[5,0,0,0,6,0,2,1,1]]]\n"
                + "Pinhole:resolution rerun.archetypes.Pinhole rerun.components.Resolution [[[4,2]]]\n"
                + "Pinhole:camera_xyz rerun.archetypes.Pinhole rerun.components.ViewCoordinates [[[3,1,6]]]\n"
                + "Pinhole:image_plane_distance rerun.archetypes.Pinhole rerun.components.ImagePlaneDistance [[0.5]]\n"
                + "Pinhole:color rerun.archetypes.Pinhole rerun.components.Color [[16909060]]\n"
                + "Pinhole:line_width rerun.archetypes.Pinhole rerun.components.Radius [[0.25]]\n",
            "/world/image " + row + "EncodedImage:blob rerun.archetypes.EncodedImage rerun.components.Blob [[[0,255,7]]]\n"
                + "EncodedImage:media_type rerun.archetypes.EncodedImage rerun.components.MediaType [[image/png]]\n",
            "/world/box static 1\nBoxes3D:half_sizes rerun.archetypes.Boxes3D rerun.components.HalfSize3D [[[4,5,6]]]\n"
                + "Boxes3D:centers rerun.archetypes.Boxes3D rerun.components.Translation3D [[[1,2,3]]]\n"
                + "Boxes3D:quaternions rerun.archetypes.Boxes3D rerun.components.RotationQuat [[[0,0,0,1]]]\n"
                + "Boxes3D:colors rerun.archetypes.Boxes3D rerun.components.Color [[4278190335]]\n",
            "/world/lines " + row + "LineStrips3D:strips rerun.archetypes.LineStrips3D rerun.components.LineStrip3D [[[[0,0,0],[1,0,0]],[[2,0,0]]]]\n"
                + "LineStrips3D:colors rerun.archetypes.LineStrips3D rerun.components.Color [[5,6]]\n",
            "/world/points " + row + "Points3D:positions rerun.archetypes.Points3D rerun.components.Position3D [[[1,2,3],[4,5,6]]]\n"
                + "Points3D:colors rerun.archetypes.Points3D rerun.components.Color [[8,9]]\n"
                + "Points3D:radii rerun.archetypes.Points3D rerun.components.Radius [[0.5,1.5]]\n",
            "/world/points " + row + "Clear:is_recursive rerun.archetypes.Clear rerun.components.ClearIsRecursive [[true]]\n",
        };
        Assert.Equal(expected.Select(text => "rec app " + text), chunks.Select(chunk =>
            string.Join('\n', TextOf(chunk).Split('\n').Where(line => !line.StartsWith("RowId")))));
    }

    [Fact]
    public void MergedRowsAreReadInOrder()
    {
        var encoder = new ManagedRerunEncoder(RerunRecordingCompression.Lz4, RerunPayloadTargets.Rrd, keepSmallRows: true);
        var rows = Enumerable.Range(0, 5).Select(i => encoder.EncodeScalarMessage("rec", "app", "a", i * 0.5, FrameTime(i)).Row!).ToList();
        var merged = encoder.EncodeRows(rows);
        var chunk = Assert.Single(StreamedChunks(RecordingOf((_, write) => write(merged))));

        Assert.Equal(5, chunk.RowCount);
        Assert.Equal(rows.Select(row => row.RowId), chunk.RowIds);
        Assert.Equal(new long[] { 0, 1, 2, 3, 4 }, Assert.Single(chunk.Timelines).Values);
        Assert.Equal("[[0],[0.5],[1],[1.5],[2]]", TextOf(Assert.Single(chunk.Columns).Values));
    }

    [Theory]
    [InlineData((int)RerunRecordingCompression.None)]
    [InlineData((int)RerunRecordingCompression.Lz4)]
    public void IndexedAndStreamingReadsAreEqual(int compression)
    {
        var file = EveryKind((RerunRecordingCompression)compression);
        var streamed = StreamedChunks(file);
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));

        Assert.True(reader.HasIndex);
        Assert.Empty(reader.Warnings);
        Assert.Equal(streamed.Select(chunk => (chunk.EntityPath, chunk.ChunkId, chunk.IsStatic, (long)chunk.RowCount)),
            reader.Chunks.Select(entry => (entry.EntityPath, entry.ChunkId, entry.IsStatic, entry.RowCount)));
        Assert.Equal(streamed.Select(TextOf).Reverse(), reader.Chunks.Reverse().Select(entry => TextOf(reader.Read(entry))));
    }

    [Fact]
    public void SpellingsOfOneEntityAreEqual()
    {
        var file = RecordingOf((encoder, write) =>
        {
            foreach (var path in new[] { "arm left/joint", "/arm\\ left//joint/", "arm\\u{0020}left/joint" })
                write(encoder.EncodeScalarMessage("rec", "app", path, 1, FrameTime(1)));
        });
        Assert.All(StreamedChunks(file), chunk => Assert.Equal("/arm\\ left/joint", chunk.EntityPath));
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        Assert.True(reader.HasIndex);
        Assert.All(reader.Chunks, entry => Assert.Equal("/arm\\ left/joint", reader.Read(entry).EntityPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EmptyRecordingHasNoChunks(bool withIndex)
    {
        var file = RecordingOf((_, _) => { }, withIndex: withIndex);
        Assert.Empty(StreamedChunks(file));
        using var reader = RrdIndexedReader.Open(new MemoryStream(file));
        Assert.Empty(reader.Chunks);
        Assert.Empty(reader.Warnings);
    }

    [Fact]
    public void ReaderClosesItsFile()
    {
        var file = new MemoryStream(EveryKind(RerunRecordingCompression.None));
        RrdIndexedReader.Open(file).Dispose();
        Assert.False(file.CanRead);
    }
}
