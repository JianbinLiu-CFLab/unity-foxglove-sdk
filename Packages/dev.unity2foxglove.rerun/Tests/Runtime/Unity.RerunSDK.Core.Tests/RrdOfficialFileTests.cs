// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Reads a recording of the official Python library and compares it with what that library reads.

using System.Text.Json;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using static RrdSampleFiles;

/// <summary>OfficialSample/make_official_recording.py writes both files.</summary>
public class RrdOfficialFileTests
{
    private static string SamplePath(string name) => Path.Combine(AppContext.BaseDirectory, "OfficialSample", name);

    [Fact]
    public void OfficialFileHasTheSameValues()
    {
        using var expected = JsonDocument.Parse(File.ReadAllText(SamplePath("official_recording.json")));
        using var reader = RrdIndexedReader.Open(File.OpenRead(SamplePath("official_recording.rrd")));
        Assert.True(reader.HasIndex);
        Assert.Empty(reader.Warnings);

        var chunks = reader.Chunks.Select(reader.Read).ToList();
        Assert.Equal(expected.RootElement.EnumerateArray().Select(ExpectedText), chunks.Select(FoundText));
        Assert.All(chunks, chunk => Assert.Equal(("official-sample-1", "official_sample"), (chunk.RecordingId, chunk.ApplicationId)));
        Assert.Equal(chunks.Select(TextOf), StreamedChunks(File.ReadAllBytes(SamplePath("official_recording.rrd"))).Select(TextOf));
    }

    private static string ExpectedText(JsonElement chunk)
        => chunk.GetProperty("path").GetString() + (chunk.GetProperty("static").GetBoolean() ? " static\n" : "\n") + string.Concat(
            chunk.GetProperty("columns").EnumerateObject().Select(column => $"{column.Name} {JsonText(column.Value)}\n"));

    private static string JsonText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(JsonText)) + "]",
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number when value.GetRawText().Contains('.') => ((float)value.GetDouble()).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        _ => value.GetRawText()
    };

    private static string FoundText(RrdChunk chunk)
        => chunk.EntityPath + (chunk.IsStatic ? " static\n" : "\n")
            + $"RowId [{string.Join(",", chunk.RowIds.Select(id => RerunTuidGenerator.ToHexString(id).ToLowerInvariant()))}]\n"
            + string.Concat(chunk.Timelines.Select(time => $"{time.Name} [{string.Join(",", time.Values)}]\n"))
            + string.Concat(chunk.Columns.Select(column => $"{column.Name} {TextOf(column.Values)}\n"));
}
