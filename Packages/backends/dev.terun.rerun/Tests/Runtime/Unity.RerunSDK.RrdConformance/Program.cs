// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.RrdConformance
// Purpose: CLI adapter bridging Terun rerun.rrd spec scenes with the managed RRD writer and readers.

using System.Globalization;
using System.Text;
using System.Text.Json;
using Apache.Arrow;
using Apache.Arrow.Types;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;

namespace Unity.RerunSDK.Tests.RrdConformance;

/// <summary>Executes write, read-streamed, and read-indexed commands for rerun.rrd conformance.</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 4 && string.Equals(args[0], "write", StringComparison.Ordinal))
            {
                WriteScene(args[1], args[2], args[3]);
                return 0;
            }
            if (args.Length == 2 && string.Equals(args[0], "read-streamed", StringComparison.Ordinal))
            {
                ReadRecording(args[1], indexed: false);
                return 0;
            }
            if (args.Length == 2 && string.Equals(args[0], "read-indexed", StringComparison.Ordinal))
            {
                ReadRecording(args[1], indexed: true);
                return 0;
            }

            Console.Error.WriteLine("Usage: write <scene.json> <unmerged-none|merged-none|merged-lz4> <out.rrd> | read-streamed <in.rrd> | read-indexed <in.rrd>");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }

    private static void WriteScene(string scenePath, string mode, string outputPath)
    {
        var (compression, mergeRows) = mode switch
        {
            "unmerged-none" => (RerunRecordingCompression.None, false),
            "merged-none" => (RerunRecordingCompression.None, true),
            "merged-lz4" => (RerunRecordingCompression.Lz4, true),
            _ => throw new ArgumentException($"Unsupported write mode: '{mode}'."),
        };

        using var doc = JsonDocument.Parse(File.ReadAllText(scenePath, System.Text.Encoding.UTF8));
        var root = doc.RootElement;
        var appId = root.GetProperty("applicationId").GetString() ?? "terun_spec_rrd";
        var recordingId = $"terun-csharp-{mode}";

        var encoder = new ManagedRerunEncoder(compression, RerunPayloadTargets.Rrd, keepSmallRows: mergeRows);
        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        using var writer = new RrdWriter(fs);
        var backend = new RrdRerunBackend(writer);
        var runtime = new RerunRuntime(appId, backend, recordingId);
        backend.Initialize(runtime);
        backend.Write(encoder.EncodeSetStoreInfoMessage(recordingId, appId));

        RerunRowMerger? merger = mergeRows
            ? new RerunRowMerger(rows => backend.Write(encoder.EncodeRows(rows)), delayMilliseconds: 60_000)
            : null;

        foreach (var entry in root.GetProperty("entries").EnumerateArray())
        {
            var msg = EncodeEntry(encoder, recordingId, appId, entry);
            if (msg.Row != null)
                merger!.Add(msg.Row, 0);
            else
                backend.Write(msg);
        }

        merger?.WriteAll();
        backend.Shutdown();
    }

    private static EncodedRerunMessage EncodeEntry(
        ManagedRerunEncoder encoder,
        string recordingId,
        string appId,
        JsonElement entry)
    {
        var entityPath = entry.GetProperty("entityPath").GetString()
            ?? throw new InvalidDataException("Missing entityPath.");
        var isStatic = entry.GetProperty("static").GetBoolean();
        var timelines = isStatic ? System.Array.Empty<RerunTimelineEntry>() : ReadTimelines(entry.GetProperty("timelines"));
        var archetype = entry.GetProperty("archetype").GetString()
            ?? throw new InvalidDataException("Missing archetype.");
        var data = entry.GetProperty("data");

        return archetype switch
        {
            "ViewCoordinates" => EncodeViewCoordinates(encoder, recordingId, appId, entityPath, data),
            "Boxes3D" => EncodeBoxes3D(encoder, recordingId, appId, entityPath, data, timelines),
            "Scalars" => encoder.EncodeScalarMessage(recordingId, appId, entityPath, data.GetProperty("value").GetDouble(), timelines),
            "TextLog" => encoder.EncodeTextLogMessage(
                recordingId,
                appId,
                entityPath,
                data.GetProperty("text").GetString() ?? string.Empty,
                data.GetProperty("level").GetString() ?? "INFO",
                timelines),
            "Transform3D" => EncodeTransform3D(encoder, recordingId, appId, entityPath, data, timelines),
            "Points3D" => EncodePoints3D(encoder, recordingId, appId, entityPath, data, timelines),
            "LineStrips3D" => EncodeLineStrips3D(encoder, recordingId, appId, entityPath, data, timelines),
            "EncodedImage" => encoder.EncodeEncodedImageMessage(
                recordingId,
                appId,
                entityPath,
                Convert.FromHexString(data.GetProperty("blobHex").GetString() ?? string.Empty),
                data.GetProperty("mediaType").GetString() ?? string.Empty,
                timelines),
            "Clear" => encoder.EncodeClearMessage(recordingId, appId, entityPath, data.GetProperty("recursive").GetBoolean(), timelines),
            _ => throw new NotSupportedException($"Unsupported archetype: '{archetype}'."),
        };
    }

    private static RerunTimelineEntry[] ReadTimelines(JsonElement array)
    {
        var list = new List<RerunTimelineEntry>();
        foreach (var item in array.EnumerateArray())
        {
            var name = item.GetProperty("name").GetString() ?? throw new InvalidDataException("Missing timeline name.");
            var kindText = item.GetProperty("kind").GetString() ?? throw new InvalidDataException("Missing timeline kind.");
            var kind = kindText switch
            {
                "sequence" => RerunTimelineKind.Sequence,
                "duration_ns" => RerunTimelineKind.DurationNs,
                "timestamp_ns" => RerunTimelineKind.TimestampNs,
                _ => throw new NotSupportedException($"Unsupported timeline kind: '{kindText}'."),
            };
            var rawVal = item.GetProperty("valueInt64").GetString()
                ?? throw new InvalidDataException("Missing timeline valueInt64.");
            var val = long.Parse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture);
            list.Add(new RerunTimelineEntry(name, val, kind));
        }
        return list.ToArray();
    }

    private static EncodedRerunMessage EncodeViewCoordinates(
        ManagedRerunEncoder encoder,
        string recordingId,
        string appId,
        string entityPath,
        JsonElement data)
    {
        var xyz = data.GetProperty("xyz");
        return encoder.EncodeViewCoordinatesMessage(
            recordingId,
            appId,
            entityPath,
            xyz[0].GetByte(),
            xyz[1].GetByte(),
            xyz[2].GetByte());
    }

    private static EncodedRerunMessage EncodeBoxes3D(
        ManagedRerunEncoder encoder,
        string recordingId,
        string appId,
        string entityPath,
        JsonElement data,
        RerunTimelineEntry[] timelines)
    {
        var boxes = new List<RerunBox3D>();
        foreach (var b in data.GetProperty("boxes").EnumerateArray())
        {
            boxes.Add(new RerunBox3D(
                ReadVec3(b.GetProperty("center")),
                ReadVec3(b.GetProperty("halfSize")),
                ReadQuat(b.GetProperty("rotationXyzw")),
                b.GetProperty("colorRgba").GetUInt32()));
        }
        return encoder.EncodeBoxes3DMessage(recordingId, appId, entityPath, boxes, timelines);
    }

    private static EncodedRerunMessage EncodeTransform3D(
        ManagedRerunEncoder encoder,
        string recordingId,
        string appId,
        string entityPath,
        JsonElement data,
        RerunTimelineEntry[] timelines)
    {
        var t = ReadVec3(data.GetProperty("translation"));
        var q = ReadQuat(data.GetProperty("rotationXyzw"));
        return encoder.EncodeTransform3DMessage(recordingId, appId, entityPath, t.X, t.Y, t.Z, q.X, q.Y, q.Z, q.W, timelines);
    }

    private static EncodedRerunMessage EncodePoints3D(
        ManagedRerunEncoder encoder,
        string recordingId,
        string appId,
        string entityPath,
        JsonElement data,
        RerunTimelineEntry[] timelines)
    {
        var points = new List<RerunPoint3D>();
        foreach (var p in data.GetProperty("points").EnumerateArray())
        {
            points.Add(new RerunPoint3D(
                ReadVec3(p.GetProperty("position")),
                p.GetProperty("colorRgba").GetUInt32(),
                p.GetProperty("radius").GetSingle()));
        }
        return encoder.EncodePoints3DMessage(recordingId, appId, entityPath, points, timelines);
    }

    private static EncodedRerunMessage EncodeLineStrips3D(
        ManagedRerunEncoder encoder,
        string recordingId,
        string appId,
        string entityPath,
        JsonElement data,
        RerunTimelineEntry[] timelines)
    {
        var strips = new List<RerunLineStrip3D>();
        foreach (var s in data.GetProperty("strips").EnumerateArray())
        {
            var pts = new List<RerunVec3>();
            foreach (var p in s.GetProperty("points").EnumerateArray())
                pts.Add(ReadVec3(p));
            strips.Add(new RerunLineStrip3D(pts.ToArray(), s.GetProperty("colorRgba").GetUInt32()));
        }
        return encoder.EncodeLineStrips3DMessage(recordingId, appId, entityPath, strips, timelines);
    }

    private static RerunVec3 ReadVec3(JsonElement arr)
        => new(arr[0].GetSingle(), arr[1].GetSingle(), arr[2].GetSingle());

    private static RerunQuat ReadQuat(JsonElement arr)
        => new(arr[0].GetSingle(), arr[1].GetSingle(), arr[2].GetSingle(), arr[3].GetSingle());

    private static void ReadRecording(string inputPath, bool indexed)
    {
        var options = new RrdReadOptions { Strict = true };
        var chunks = new List<RrdChunk>();

        if (indexed)
        {
            using var reader = RrdIndexedReader.Open(File.OpenRead(inputPath), options);
            if (!reader.HasIndex)
                throw new InvalidDataException("Expected indexed .rrd file with a valid footer index.");
            if (reader.IsTruncated || reader.Warnings.Count > 0)
                throw new InvalidDataException($"Indexed reader reported warnings or truncation: {string.Join("; ", reader.Warnings)}");
            foreach (var entry in reader.Chunks)
                chunks.Add(reader.Read(entry));
        }
        else
        {
            using var reader = new RrdStreamingReader(File.OpenRead(inputPath), options);
            while (reader.TryRead(out var chunk))
                chunks.Add(chunk);
            if (reader.IsTruncated || reader.Warnings.Count > 0)
                throw new InvalidDataException($"Streaming reader reported warnings or truncation: {string.Join("; ", reader.Warnings)}");
        }

        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WritePropertyName("rows");
            json.WriteStartArray();

            foreach (var chunk in chunks)
            {
                if (chunk.UnsupportedColumns.Count > 0)
                    throw new InvalidDataException($"Unsupported Arrow columns on '{chunk.EntityPath}': {string.Join(", ", chunk.UnsupportedColumns)}");
                if (string.Equals(chunk.EntityPath, "/__properties", StringComparison.Ordinal)
                    && chunk.IsStatic
                    && chunk.Columns.All(c => c.Name.StartsWith("RecordingInfo:", StringComparison.Ordinal)))
                {
                    continue;
                }
                if (chunk.RowCount == 0)
                    throw new InvalidDataException($"Unexpected 0-row chunk on '{chunk.EntityPath}'.");

                for (var row = 0; row < chunk.RowCount; row++)
                {
                    json.WriteStartObject();
                    json.WriteString("entityPath", chunk.EntityPath);
                    json.WriteBoolean("static", chunk.IsStatic);

                    json.WritePropertyName("timelines");
                    json.WriteStartObject();
                    foreach (var tl in chunk.Timelines)
                    {
                        if (string.Equals(tl.Name, "log_time", StringComparison.Ordinal)
                            || string.Equals(tl.Name, "log_tick", StringComparison.Ordinal))
                        {
                            continue;
                        }
                        json.WritePropertyName(tl.Name);
                        json.WriteStartObject();
                        json.WriteString("kind", TimelineKindName(tl.Kind));
                        json.WriteString("valueInt64", tl.Values[row].ToString(CultureInfo.InvariantCulture));
                        json.WriteEndObject();
                    }
                    json.WriteEndObject();

                    json.WritePropertyName("components");
                    json.WriteStartObject();
                    foreach (var col in chunk.Columns)
                    {
                        if (col.Values.IsNull(row))
                            continue;
                        json.WritePropertyName(col.Name);
                        json.WriteStartObject();
                        json.WriteString("type", ResolveLeafType(col.Values.Data.DataType));
                        json.WritePropertyName("values");
                        WriteArrowItem(json, col.Values, row);
                        json.WriteEndObject();
                    }
                    json.WriteEndObject();

                    json.WriteEndObject();
                }
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.Write(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }

    private static string TimelineKindName(RerunTimelineKind kind) => kind switch
    {
        RerunTimelineKind.Sequence => "sequence",
        RerunTimelineKind.DurationNs => "duration_ns",
        RerunTimelineKind.TimestampNs => "timestamp_ns",
        _ => throw new NotSupportedException($"Unsupported timeline kind: {kind}."),
    };

    private static string ResolveLeafType(IArrowType type)
    {
        var cur = type;
        while (true)
        {
            if (cur is ListType listType) cur = listType.ValueDataType;
            else if (cur is FixedSizeListType fixedListType) cur = fixedListType.ValueDataType;
            else break;
        }
        return cur switch
        {
            DoubleType => "float64",
            FloatType => "float32",
            UInt8Type => "uint8",
            UInt32Type => "uint32",
            Int64Type => "int64",
            Int32Type => "int32",
            BooleanType => "bool",
            StringType => "string",
            _ => throw new NotSupportedException($"Unsupported Arrow leaf type: {cur.Name}."),
        };
    }

    private static void WriteArrowItem(Utf8JsonWriter writer, IArrowArray array, int index)
    {
        if (array.IsNull(index))
        {
            writer.WriteNullValue();
            return;
        }
        switch (array)
        {
            case ListArray list:
                WriteArrowArray(writer, list.GetSlicedValues(index));
                break;
            case FixedSizeListArray fixedList:
                WriteArrowArray(writer, fixedList.GetSlicedValues(index));
                break;
            case DoubleArray doubles:
                writer.WriteNumberValue(doubles.GetValue(index)!.Value);
                break;
            case FloatArray floats:
                writer.WriteNumberValue(floats.GetValue(index)!.Value);
                break;
            case UInt8Array bytes:
                writer.WriteNumberValue(bytes.GetValue(index)!.Value);
                break;
            case UInt32Array u32:
                writer.WriteNumberValue(u32.GetValue(index)!.Value);
                break;
            case Int64Array i64:
                writer.WriteNumberValue(i64.GetValue(index)!.Value);
                break;
            case Int32Array i32:
                writer.WriteNumberValue(i32.GetValue(index)!.Value);
                break;
            case BooleanArray bools:
                writer.WriteBooleanValue(bools.GetValue(index)!.Value);
                break;
            case StringArray strings:
                writer.WriteStringValue(strings.GetString(index));
                break;
            default:
                throw new NotSupportedException($"Unsupported Arrow array type: {array.GetType().Name}.");
        }
    }

    private static void WriteArrowArray(Utf8JsonWriter writer, IArrowArray array)
    {
        writer.WriteStartArray();
        for (var i = 0; i < array.Length; i++)
            WriteArrowItem(writer, array, i);
        writer.WriteEndArray();
    }
}
