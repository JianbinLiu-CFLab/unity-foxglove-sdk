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
        // The official library joins small chunks when it loads a file, so only the rows can be compared.
        Assert.Equal(expected.RootElement.EnumerateArray().SelectMany(ExpectedRows).Order(StringComparer.Ordinal),
            chunks.SelectMany(FoundRows).Order(StringComparer.Ordinal));
        Assert.All(chunks, chunk => Assert.Equal(("official-sample-1", "official_sample"), (chunk.RecordingId, chunk.ApplicationId)));
        Assert.Equal(chunks.Select(TextOf), StreamedChunks(File.ReadAllBytes(SamplePath("official_recording.rrd"))).Select(TextOf));
    }

    private static IEnumerable<string> ExpectedRows(JsonElement chunk)
    {
        var columns = chunk.GetProperty("columns").EnumerateObject().ToList();
        return Enumerable.Range(0, columns[0].Value.GetArrayLength()).Select(row => RowText(chunk.GetProperty("path").GetString()!,
            chunk.GetProperty("static").GetBoolean(), columns.Select(column => (column.Name, JsonText(column.Value[row])))));
    }

    private static string JsonText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(JsonText)) + "]",
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number when value.GetRawText().Contains('.') => ((float)value.GetDouble()).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        _ => value.GetRawText()
    };

    private static IEnumerable<string> FoundRows(RrdChunk chunk)
        => Enumerable.Range(0, chunk.RowCount).Select(row => RowText(chunk.EntityPath, chunk.IsStatic,
            chunk.Timelines.Select(time => (time.Name, time.Values[row].ToString()))
                .Concat(chunk.Columns.Select(column => (column.Name, ItemText(column.Values, row))))
                .Append(("RowId", RerunTuidGenerator.ToHexString(chunk.RowIds[row]).ToLowerInvariant()))));

    private static string RowText(string path, bool isStatic, IEnumerable<(string Name, string Value)> columns)
        => $"{path}{(isStatic ? " static" : "")} "
            + string.Join(" ", columns.OrderBy(column => column.Name, StringComparer.Ordinal).Select(column => $"{column.Name}={column.Value}"));
}
