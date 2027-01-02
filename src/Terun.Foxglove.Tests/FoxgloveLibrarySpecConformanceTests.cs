// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Foxglove.Tests
// Purpose: Executes Unity-independent Plan 246 spec vectors against Terun.Foxglove public APIs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Xunit;

namespace Terun.Foxglove.Tests
{
    /// <summary>Verifies Plan 246 WS binary frame and MessagePack payload vectors against Terun.Foxglove.dll.</summary>
    public sealed class FoxgloveLibrarySpecConformanceTests
    {
        /// <summary>Runs all active spec/vectors/foxglove.ws vectors against BinaryEncoding.</summary>
        [Fact]
        public void AllFoxgloveWsSpecVectorsPassAgainstLibraryPublicApi()
        {
            var vectors = LoadVectors("foxglove.ws");
            Assert.NotEmpty(vectors);

            var executed = 0;
            foreach (var vector in vectors)
            {
                var frameType = vector.Input.GetProperty("frameType").GetString();
                switch (vector.Level)
                {
                    case "bytes":
                        AssertServerBytesVector(vector.Id, frameType, vector.Input, vector.Expected);
                        break;
                    case "decoded":
                        AssertClientDecodedVector(vector.Id, frameType, vector.Input, vector.Expected);
                        break;
                    case "reject":
                        AssertRejectVector(vector.Id, frameType, vector.Input);
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported foxglove.ws level '{vector.Level}' on '{vector.Id}'.");
                }
                executed++;
            }

            Assert.Equal(vectors.Count, executed);
        }

        /// <summary>Runs all active spec/vectors/payload.msgpack vectors against FoxgloveMsgPackWriter/Reader.</summary>
        [Fact]
        public void AllMsgPackSpecVectorsPassAgainstLibraryPublicApi()
        {
            var vectors = LoadVectors("payload.msgpack");
            Assert.NotEmpty(vectors);

            var executed = 0;
            foreach (var vector in vectors)
            {
                var kind = vector.Input.GetProperty("kind").GetString();
                if (string.Equals(vector.Level, "bytes", StringComparison.Ordinal))
                {
                    using var writer = new FoxgloveMsgPackWriter();
                    if (string.Equals(kind, "topic-map", StringComparison.Ordinal))
                        WriteMsgPackMapEntries(writer, vector.Input.GetProperty("entries"), sortKeys: true);
                    else if (string.Equals(kind, "value", StringComparison.Ordinal))
                        WriteMsgPackNode(writer, vector.Input.GetProperty("value"));
                    else
                        throw new InvalidOperationException($"Unrecognized msgpack bytes kind '{kind}' on '{vector.Id}'.");

                    var expectedHex = vector.Expected.GetProperty("hex").GetString();
                    var actualHex = Convert.ToHexString(writer.ToArray()).ToLowerInvariant();
                    Assert.True(string.Equals(expectedHex, actualHex, StringComparison.Ordinal), $"{vector.Id}: expected={expectedHex}, actual={actualHex}");
                }
                else if (string.Equals(vector.Level, "decoded", StringComparison.Ordinal)
                    && string.Equals(kind, "nan-map", StringComparison.Ordinal))
                {
                    using var writer = new FoxgloveMsgPackWriter();
                    var entries = EnumerateToList(vector.Input.GetProperty("entries"));
                    writer.WriteMapHeader(entries.Count);
                    foreach (var entry in entries)
                    {
                        writer.WriteString(entry.GetProperty("key").GetString());
                        var typeName = entry.GetProperty("type").GetString();
                        if (string.Equals(typeName, "float32", StringComparison.Ordinal))
                            writer.WriteFloat((float)ParseSpecialDouble(entry.GetProperty("value")));
                        else if (string.Equals(typeName, "float64", StringComparison.Ordinal))
                            writer.WriteDouble(ParseSpecialDouble(entry.GetProperty("value")));
                        else
                            throw new InvalidOperationException($"Unsupported nan-map type '{typeName}' on '{vector.Id}'.");
                    }

                    var bytes = writer.ToArray();
                    var reader = new FoxgloveMsgPackReader(bytes, FoxgloveMsgPackReadLimits.ForPayloadBytes(bytes.Length));
                    Assert.True(reader.TryReadMapHeader(out var count), reader.Error);
                    Assert.Equal(entries.Count, count);
                    var expectedEntries = EnumerateToList(vector.Expected.GetProperty("entries"));
                    Assert.Equal(entries.Count, expectedEntries.Count);
                    foreach (var exp in expectedEntries)
                    {
                        Assert.True(reader.TryReadString(out var key), reader.Error);
                        Assert.Equal(exp.GetProperty("key").GetString(), key);
                        var typeName = exp.GetProperty("type").GetString();
                        if (string.Equals(typeName, "float32", StringComparison.Ordinal))
                        {
                            Assert.True(reader.TryReadSingle(out var f32), reader.Error);
                            Assert.True(float.IsNaN(f32));
                        }
                        else if (string.Equals(typeName, "float64", StringComparison.Ordinal))
                        {
                            Assert.True(reader.TryReadDouble(out var f64), reader.Error);
                            Assert.True(double.IsNaN(f64));
                        }
                        else
                        {
                            throw new InvalidOperationException($"Unsupported nan-map type '{typeName}' on '{vector.Id}'.");
                        }
                    }
                    Assert.True(reader.TryComplete(), reader.Error);
                }
                else
                {
                    throw new InvalidOperationException($"Unsupported payload.msgpack vector '{vector.Id}' ({vector.Level}/{kind}).");
                }
                executed++;
            }

            Assert.Equal(vectors.Count, executed);
        }

        private static List<JsonElement> EnumerateToList(JsonElement array)
        {
            var list = new List<JsonElement>();
            foreach (var item in array.EnumerateArray())
                list.Add(item);
            return list;
        }

        private static void WriteMsgPackMapEntries(FoxgloveMsgPackWriter writer, JsonElement entriesEl, bool sortKeys)
        {
            var entries = EnumerateToList(entriesEl);
            if (sortKeys)
            {
                entries.Sort((a, b) => string.CompareOrdinal(
                    a.GetProperty("key").GetString(),
                    b.GetProperty("key").GetString()));
            }

            writer.WriteMapHeader(entries.Count);
            foreach (var entry in entries)
            {
                writer.WriteString(entry.GetProperty("key").GetString());
                WriteMsgPackNode(writer, entry.GetProperty("value"));
            }
        }

        private static void WriteMsgPackNode(FoxgloveMsgPackWriter writer, JsonElement node)
        {
            var typeName = node.GetProperty("type").GetString();
            switch (typeName)
            {
                case "nil":
                    writer.WriteNil();
                    break;
                case "bool":
                    writer.WriteBool(node.GetProperty("value").GetBoolean());
                    break;
                case "int32":
                    writer.WriteInt32(node.GetProperty("value").GetInt32());
                    break;
                case "i64":
                    writer.WriteInt64(long.Parse(node.GetProperty("value").GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture));
                    break;
                case "u64":
                    writer.WriteUInt64(ulong.Parse(node.GetProperty("value").GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture));
                    break;
                case "float32":
                    writer.WriteFloat((float)ParseSpecialDouble(node.GetProperty("value")));
                    break;
                case "float64":
                    writer.WriteDouble(ParseSpecialDouble(node.GetProperty("value")));
                    break;
                case "string":
                    writer.WriteString(node.GetProperty("value").GetString());
                    break;
                case "bin":
                    writer.WriteBinary(Convert.FromHexString(node.GetProperty("hex").GetString()));
                    break;
                case "array":
                    var items = EnumerateToList(node.GetProperty("items"));
                    writer.WriteArrayHeader(items.Count);
                    foreach (var item in items)
                        WriteMsgPackNode(writer, item);
                    break;
                case "map":
                    WriteMsgPackMapEntries(writer, node.GetProperty("entries"), sortKeys: true);
                    break;
                case "vector2":
                    writer.WriteMapHeader(2);
                    WriteFloatField(writer, "x", node.GetProperty("x").GetSingle());
                    WriteFloatField(writer, "y", node.GetProperty("y").GetSingle());
                    break;
                case "vector3":
                    writer.WriteMapHeader(3);
                    WriteFloatField(writer, "x", node.GetProperty("x").GetSingle());
                    WriteFloatField(writer, "y", node.GetProperty("y").GetSingle());
                    WriteFloatField(writer, "z", node.GetProperty("z").GetSingle());
                    break;
                case "quaternion":
                    writer.WriteMapHeader(4);
                    WriteFloatField(writer, "x", node.GetProperty("x").GetSingle());
                    WriteFloatField(writer, "y", node.GetProperty("y").GetSingle());
                    WriteFloatField(writer, "z", node.GetProperty("z").GetSingle());
                    WriteFloatField(writer, "w", node.GetProperty("w").GetSingle());
                    break;
                case "color":
                    writer.WriteMapHeader(4);
                    WriteFloatField(writer, "r", node.GetProperty("r").GetSingle());
                    WriteFloatField(writer, "g", node.GetProperty("g").GetSingle());
                    WriteFloatField(writer, "b", node.GetProperty("b").GetSingle());
                    WriteFloatField(writer, "a", node.GetProperty("a").GetSingle());
                    break;
                default:
                    throw new NotSupportedException($"Unsupported MessagePack node type '{typeName}'.");
            }
        }

        private static void WriteFloatField(FoxgloveMsgPackWriter writer, string name, float value)
        {
            writer.WriteString(name);
            writer.WriteFloat(value);
        }

        private static double ParseSpecialDouble(JsonElement val)
        {
            if (val.ValueKind == JsonValueKind.String)
            {
                return val.GetString() switch
                {
                    "-0.0" => -0.0d,
                    "+inf" => double.PositiveInfinity,
                    "-inf" => double.NegativeInfinity,
                    "nan" => double.NaN,
                    var other => double.Parse(other, CultureInfo.InvariantCulture),
                };
            }
            return val.GetDouble();
        }

        private static void AssertServerBytesVector(string id, string frameType, JsonElement input, JsonElement expected)
        {
            byte[] actual;
            switch (frameType)
            {
                case "server.message-data":
                    actual = BinaryEncoding.EncodeServerMessageData(
                        input.GetProperty("subscriptionId").GetUInt32(),
                        ParseU64(input, "logTimeNs"),
                        Convert.FromHexString(input.GetProperty("payloadHex").GetString()));
                    break;
                case "server.time":
                    actual = BinaryEncoding.EncodeTime(ParseU64(input, "timestampNs"));
                    break;
                case "server.service-call-response":
                    actual = BinaryEncoding.EncodeServerServiceCallResponse(
                        input.GetProperty("serviceId").GetUInt32(),
                        input.GetProperty("callId").GetUInt32(),
                        input.GetProperty("encoding").GetString(),
                        Convert.FromHexString(input.GetProperty("payloadHex").GetString()));
                    break;
                case "server.fetch-asset-response":
                    var requestId = input.GetProperty("requestId").GetUInt32();
                    var status = input.GetProperty("status").GetString();
                    if (string.Equals(status, "success", StringComparison.Ordinal))
                        actual = BinaryEncoding.EncodeFetchAssetResponseSuccess(
                            requestId,
                            Convert.FromHexString(input.GetProperty("payloadHex").GetString()));
                    else if (string.Equals(status, "error", StringComparison.Ordinal))
                        actual = BinaryEncoding.EncodeFetchAssetResponseError(
                            requestId,
                            input.GetProperty("errorMessage").GetString());
                    else
                        throw new InvalidOperationException($"Unsupported fetch-asset-response status '{status}' on '{id}'.");
                    break;
                case "server.playback-state":
                    var reqEl = input.GetProperty("requestId");
                    var reqId = reqEl.ValueKind == JsonValueKind.Null ? null : reqEl.GetString();
                    actual = BinaryEncoding.EncodePlaybackState(
                        input.GetProperty("status").GetByte(),
                        ParseU64(input, "currentTimeNs"),
                        input.GetProperty("playbackSpeed").GetSingle(),
                        input.GetProperty("didSeek").GetBoolean(),
                        reqId);
                    break;
                default:
                    throw new InvalidOperationException($"Unrecognized server frameType '{frameType}' on '{id}'.");
            }

            var expectedHex = expected.GetProperty("hex").GetString();
            var actualHex = Convert.ToHexString(actual).ToLowerInvariant();
            Assert.True(string.Equals(expectedHex, actualHex, StringComparison.Ordinal), $"{id}: expected={expectedHex}, actual={actualHex}");
        }

        private static void AssertClientDecodedVector(string id, string frameType, JsonElement input, JsonElement expected)
        {
            var frame = Convert.FromHexString(input.GetProperty("hex").GetString());
            switch (frameType)
            {
                case "client.message-data":
                    Assert.True(BinaryEncoding.TryDecodeClientMessageData(frame, out var channelId, out var payload), id);
                    Assert.Equal(expected.GetProperty("channelId").GetUInt32(), channelId);
                    Assert.Equal(expected.GetProperty("payloadHex").GetString(), Convert.ToHexString(payload).ToLowerInvariant());
                    break;
                case "client.service-call-request":
                    Assert.True(BinaryEncoding.TryDecodeClientServiceCallRequest(frame, out var serviceId, out var callId, out var encoding, out var reqPayload), id);
                    Assert.Equal(expected.GetProperty("serviceId").GetUInt32(), serviceId);
                    Assert.Equal(expected.GetProperty("callId").GetUInt32(), callId);
                    Assert.Equal(expected.GetProperty("encoding").GetString(), encoding);
                    Assert.Equal(expected.GetProperty("payloadHex").GetString(), Convert.ToHexString(reqPayload).ToLowerInvariant());
                    break;
                case "client.playback-control-request":
                    Assert.True(BinaryEncoding.TryDecodePlaybackControlRequest(frame, out var command, out var speed, out var hasSeek, out var seekTimeNs, out var requestId), id);
                    Assert.Equal(expected.GetProperty("command").GetByte(), command);
                    Assert.Equal(expected.GetProperty("playbackSpeed").GetSingle(), speed);
                    Assert.Equal(expected.GetProperty("hasSeek").GetBoolean(), hasSeek);
                    Assert.Equal(ParseU64(expected, "seekTimeNs"), seekTimeNs);
                    Assert.Equal(expected.GetProperty("requestId").GetString(), requestId);
                    break;
                default:
                    throw new InvalidOperationException($"Unrecognized client frameType '{frameType}' on '{id}'.");
            }
        }

        private static void AssertRejectVector(string id, string frameType, JsonElement input)
        {
            var frame = Convert.FromHexString(input.GetProperty("hex").GetString());
            switch (frameType)
            {
                case "client.message-data":
                    Assert.False(BinaryEncoding.TryDecodeClientMessageData(frame, out _, out _), id);
                    break;
                case "client.service-call-request":
                    Assert.False(BinaryEncoding.TryDecodeClientServiceCallRequest(frame, out _, out _, out _, out _), id);
                    break;
                case "client.playback-control-request":
                    Assert.False(BinaryEncoding.TryDecodePlaybackControlRequest(frame, out _, out _, out _, out _, out _), id);
                    break;
                default:
                    throw new InvalidOperationException($"Unrecognized reject frameType '{frameType}' on '{id}'.");
            }
        }

        private static ulong ParseU64(JsonElement parent, string name)
            => ulong.Parse(parent.GetProperty(name).GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture);

        private sealed class VectorRecord
        {
            public string Id { get; set; }
            public string Level { get; set; }
            public JsonElement Input { get; set; }
            public JsonElement Expected { get; set; }
        }

        private static List<VectorRecord> LoadVectors(string capability)
        {
            var dir = Path.Combine(LocateRepoRoot(), "spec", "vectors", capability);
            var files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
            var all = new List<VectorRecord>();
            foreach (var file in files)
                all.AddRange(LoadVectorsFromFile(file, capability));
            return all;
        }

        private static List<VectorRecord> LoadVectorsFromFile(string file, string expectedCapability)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            Assert.Equal(expectedCapability, root.GetProperty("capability").GetString());
            var list = new List<VectorRecord>();
            foreach (var item in root.GetProperty("vectors").EnumerateArray())
            {
                if (item.TryGetProperty("retired", out var ret) && ret.GetBoolean())
                    continue;
                list.Add(new VectorRecord
                {
                    Id = item.GetProperty("id").GetString(),
                    Level = item.GetProperty("level").GetString(),
                    Input = item.GetProperty("input").Clone(),
                    Expected = item.GetProperty("expected").Clone(),
                });
            }
            return list;
        }

        private static string LocateRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "spec"))
                    && File.Exists(Path.Combine(dir.FullName, "NuGet.config")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException($"Could not locate repository root from '{AppContext.BaseDirectory}'.");
        }
    }
}
