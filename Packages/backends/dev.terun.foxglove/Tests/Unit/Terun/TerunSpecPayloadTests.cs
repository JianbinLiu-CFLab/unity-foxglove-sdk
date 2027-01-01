// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Unity.FoxgloveSDK.UnitTests.Harness;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Verifies MessagePack, JSON, and Protobuf payload implementations against spec vectors.</summary>
    public sealed class TerunSpecPayloadTests
    {
        [Fact]
        public void AllDeclaredMessagePackVectorsPass()
        {
            var vectors = TerunSpecVectorLoader.LoadActiveVectors("payload.msgpack");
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

                    var actualHex = Convert.ToHexString(writer.ToArray()).ToLowerInvariant();
                    var expectedHex = vector.Expected.GetProperty("hex").GetString();
                    Assert.True(string.Equals(expectedHex, actualHex, StringComparison.Ordinal), $"{vector.Id}: expected={expectedHex}, actual={actualHex}");
                }
                else if (string.Equals(vector.Level, "decoded", StringComparison.Ordinal) && string.Equals(kind, "nan-map", StringComparison.Ordinal))
                {
                    using var writer = new FoxgloveMsgPackWriter();
                    var entries = vector.Input.GetProperty("entries").EnumerateArray().ToArray();
                    writer.WriteMapHeader(entries.Length);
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

                    var reader = new FoxgloveMsgPackReader(writer.ToArray(), FoxgloveMsgPackReadLimits.ForPayloadBytes(1024));
                    Assert.True(reader.TryReadMapHeader(out var count), reader.Error);
                    Assert.Equal(entries.Length, count);
                    foreach (var exp in vector.Expected.GetProperty("entries").EnumerateArray())
                    {
                        Assert.True(reader.TryReadString(out var key), reader.Error);
                        Assert.Equal(exp.GetProperty("key").GetString(), key);
                        var typeName = exp.GetProperty("type").GetString();
                        if (string.Equals(typeName, "float32", StringComparison.Ordinal))
                        {
                            Assert.True(reader.TryReadSingle(out var floatValue), reader.Error);
                            Assert.True(float.IsNaN(floatValue), $"{vector.Id}.{key}: expected float32 NaN, got {floatValue}");
                        }
                        else if (string.Equals(typeName, "float64", StringComparison.Ordinal))
                        {
                            Assert.True(reader.TryReadDouble(out var doubleValue), reader.Error);
                            Assert.True(double.IsNaN(doubleValue), $"{vector.Id}.{key}: expected float64 NaN, got {doubleValue}");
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
                    throw new InvalidOperationException($"Unsupported payload.msgpack level/kind '{vector.Level}/{kind}' on '{vector.Id}'.");
                }

                executed++;
            }

            Assert.Equal(vectors.Count, executed);
            Assert.True(executed > 0);
        }

        [Fact]
        public void AllDeclaredJsonVectorsPass()
        {
            var vectors = TerunSpecVectorLoader.LoadActiveVectors("payload.json");
            Assert.NotEmpty(vectors);

            var executed = 0;
            foreach (var vector in vectors)
            {
                var kind = vector.Input.GetProperty("kind").GetString();
                if (string.Equals(vector.Level, "decoded", StringComparison.Ordinal))
                {
                    AssertJsonDecodedVector(vector.Id, kind, vector.Input, vector.Expected);
                }
                else if (string.Equals(vector.Level, "reject", StringComparison.Ordinal))
                {
                    var field = vector.Input.GetProperty("field").GetString();
                    var raw = TerunSpecVectorLoader.ParseHex(vector.Input.GetProperty("hex").GetString());
                    bool accepted;
                    if (string.Equals(kind, "raw-float32", StringComparison.Ordinal))
                        accepted = TerunInboundJson.TryRead(raw, field, out float _, out _);
                    else if (string.Equals(kind, "raw-float64", StringComparison.Ordinal))
                        accepted = TerunInboundJson.TryRead(raw, field, out double _, out _);
                    else if (string.Equals(kind, "raw-string", StringComparison.Ordinal))
                        accepted = TerunInboundJson.TryRead(raw, field, out string _, out _);
                    else
                        throw new InvalidOperationException($"Unrecognized JSON reject kind '{kind}' on '{vector.Id}'.");

                    Assert.False(accepted, $"{vector.Id}: expected rejection.");
                }
                else
                {
                    throw new InvalidOperationException($"Unsupported payload.json level '{vector.Level}' on '{vector.Id}'.");
                }

                executed++;
            }

            Assert.Equal(vectors.Count, executed);
            Assert.True(executed > 0);
        }

        [Fact]
        public void AllDeclaredProtobufVectorsPass()
        {
            var vectors = TerunSpecVectorLoader.LoadActiveVectors("payload.protobuf");
            Assert.NotEmpty(vectors);

            var executed = 0;
            foreach (var vector in vectors)
            {
                var kind = vector.Input.GetProperty("kind").GetString();
                if (string.Equals(vector.Level, "decoded", StringComparison.Ordinal))
                {
                    AssertProtobufDecodedVector(vector.Id, kind, vector.Input, vector.Expected);
                }
                else if (string.Equals(vector.Level, "reject", StringComparison.Ordinal))
                {
                    var raw = TerunSpecVectorLoader.ParseHex(vector.Input.GetProperty("hex").GetString());
                    bool accepted;
                    if (string.Equals(kind, "raw-reject", StringComparison.Ordinal))
                        accepted = TerunInboundProtobuf.TryReadFields(raw, new List<TerunProtobufField>(), out _);
                    else if (string.Equals(kind, "raw-reject-string", StringComparison.Ordinal))
                        accepted = TerunInboundProtobuf.TryRead(raw, vector.Input.GetProperty("number").GetInt32(), out string _, out _);
                    else
                        throw new InvalidOperationException($"Unrecognized Protobuf reject kind '{kind}' on '{vector.Id}'.");

                    Assert.False(accepted, $"{vector.Id}: expected rejection.");
                }
                else
                {
                    throw new InvalidOperationException($"Unsupported payload.protobuf level '{vector.Level}' on '{vector.Id}'.");
                }

                executed++;
            }

            Assert.Equal(vectors.Count, executed);
            Assert.True(executed > 0);
        }

        private static void WriteMsgPackMapEntries(FoxgloveMsgPackWriter writer, JsonElement entriesEl, bool sortKeys)
        {
            var entries = entriesEl.EnumerateArray().ToArray();
            if (sortKeys)
            {
                Array.Sort(entries, (a, b) => string.CompareOrdinal(
                    a.GetProperty("key").GetString(),
                    b.GetProperty("key").GetString()));
            }

            writer.WriteMapHeader(entries.Length);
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
                    writer.WriteInt64(long.Parse(node.GetProperty("value").GetString(), CultureInfo.InvariantCulture));
                    break;
                case "u64":
                    writer.WriteUInt64(ulong.Parse(node.GetProperty("value").GetString(), CultureInfo.InvariantCulture));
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
                    writer.WriteBinary(TerunSpecVectorLoader.ParseHex(node.GetProperty("hex").GetString()));
                    break;
                case "array":
                    var items = node.GetProperty("items").EnumerateArray().ToArray();
                    writer.WriteArrayHeader(items.Length);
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
                    throw new InvalidOperationException($"Unsupported msgpack node type '{typeName}'.");
            }
        }

        private static void WriteFloatField(FoxgloveMsgPackWriter writer, string name, float value)
        {
            writer.WriteString(name);
            writer.WriteFloat(value);
        }

        private static void AssertJsonDecodedVector(string id, string kind, JsonElement input, JsonElement expected)
        {
            switch (kind)
            {
                case "scalar":
                {
                    var field = input.GetProperty("field").GetString();
                    var typeName = input.GetProperty("type").GetString();
                    if (string.Equals(typeName, "float32", StringComparison.Ordinal))
                    {
                        var exp = expected.GetProperty("value").GetSingle();
                        var encoded = $"{{\"{field}\":{((float)input.GetProperty("value").GetDouble()).ToString("R", CultureInfo.InvariantCulture)}}}";
                        Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(encoded), field, out float actual, out var err), $"{id}: {err}");
                        Assert.Equal(exp, actual);
                        foreach (var cand in input.GetProperty("wireCandidates").EnumerateArray())
                        {
                            Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(cand.GetString()), field, out float parsed, out err), $"{id}: {err}");
                            Assert.Equal(exp, parsed);
                        }
                    }
                    else if (string.Equals(typeName, "float64", StringComparison.Ordinal))
                    {
                        var exp = expected.GetProperty("value").GetDouble();
                        var encoded = $"{{\"{field}\":{input.GetProperty("value").GetDouble().ToString("R", CultureInfo.InvariantCulture)}}}";
                        Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(encoded), field, out double actual, out var err), $"{id}: {err}");
                        Assert.Equal(exp, actual);
                        foreach (var cand in input.GetProperty("wireCandidates").EnumerateArray())
                        {
                            Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(cand.GetString()), field, out double parsed, out err), $"{id}: {err}");
                            Assert.Equal(exp, parsed);
                        }
                    }
                    else if (string.Equals(typeName, "string", StringComparison.Ordinal))
                    {
                        var sb = new StringBuilder();
                        sb.Append("{\"").Append(field).Append("\":");
                        TerunInboundJson.AppendObject(sb, input.GetProperty("value").GetString());
                        sb.Append('}');
                        Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(sb.ToString()), field, out string actual, out var err), $"{id}: {err}");
                        Assert.Equal(expected.GetProperty("value").GetString(), actual);
                    }
                    else
                    {
                        throw new InvalidOperationException($"Unsupported JSON scalar type '{typeName}' on '{id}'.");
                    }
                    break;
                }
                case "negative-zero":
                {
                    var field = input.GetProperty("field").GetString();
                    var exp = expected.GetProperty("value").GetDouble();
                    foreach (var cand in input.GetProperty("wireCandidates").EnumerateArray())
                    {
                        Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(cand.GetString()), field, out double parsed, out var err), $"{id}: {err}");
                        Assert.Equal(exp, parsed);
                    }
                    var negEncoded = $"{{\"{field}\":{(-0.0f).ToString("R", CultureInfo.InvariantCulture)}}}";
                    Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(negEncoded), field, out float negActual, out var negErr), $"{id}: {negErr}");
                    Assert.Equal(0f, negActual);
                    break;
                }
                case "non-finite-map":
                {
                    var sb = new StringBuilder();
                    var probe = new NonFiniteJsonProbe
                    {
                        f32Nan = float.NaN,
                        f32PosInf = float.PositiveInfinity,
                        f32NegInf = float.NegativeInfinity,
                        f64Nan = double.NaN,
                        f64PosInf = double.PositiveInfinity,
                        f64NegInf = double.NegativeInfinity
                    };
                    TerunInboundJson.AppendObject(sb, probe);
                    using var doc = JsonDocument.Parse(sb.ToString());
                    foreach (var prop in expected.GetProperty("json").EnumerateObject())
                        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty(prop.Name).ValueKind);
                    break;
                }
                case "int64-map":
                {
                    var inEntries = input.GetProperty("entries").EnumerateArray().ToArray();
                    var expEntries = expected.GetProperty("entries").EnumerateArray().ToArray();
                    Assert.NotEmpty(inEntries);
                    Assert.Equal(inEntries.Length, expEntries.Length);
                    for (var i = 0; i < inEntries.Length; i++)
                    {
                        var inEntry = inEntries[i];
                        var expEntry = expEntries[i];
                        var key = inEntry.GetProperty("key").GetString();
                        var typeName = inEntry.GetProperty("type").GetString();
                        var inputText = inEntry.GetProperty("value").GetString();
                        var expectedText = expEntry.GetProperty("value").GetString();
                        Assert.Equal(key, expEntry.GetProperty("key").GetString());
                        Assert.Equal(typeName, expEntry.GetProperty("type").GetString());
                        var wire = Encoding.UTF8.GetBytes($"{{\"{key}\":{inputText}}}");
                        if (string.Equals(typeName, "i64", StringComparison.Ordinal))
                        {
                            Assert.True(TerunInboundJson.TryRead(wire, key, out long actual, out var err), $"{id}.{key}: {err}");
                            Assert.Equal(long.Parse(expectedText, CultureInfo.InvariantCulture), actual);
                        }
                        else if (string.Equals(typeName, "u64", StringComparison.Ordinal))
                        {
                            Assert.True(TerunInboundJson.TryRead(wire, key, out ulong actual, out var err), $"{id}.{key}: {err}");
                            Assert.Equal(ulong.Parse(expectedText, CultureInfo.InvariantCulture), actual);
                        }
                        else
                        {
                            throw new InvalidOperationException($"Unsupported int64-map type '{typeName}' on '{id}'.");
                        }
                    }
                    break;
                }
                case "geometry-map":
                {
                    Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"vector2\":{input.GetProperty("vector2").GetRawText()}}}"), "vector2", out Vector2 v2, out var err), err);
                    var ev2 = expected.GetProperty("vector2");
                    Assert.Equal(ev2.GetProperty("x").GetSingle(), v2.x);
                    Assert.Equal(ev2.GetProperty("y").GetSingle(), v2.y);

                    Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"vector3\":{input.GetProperty("vector3").GetRawText()}}}"), "vector3", out Vector3 v3, out err), err);
                    var ev3 = expected.GetProperty("vector3");
                    Assert.Equal(ev3.GetProperty("x").GetSingle(), v3.x);
                    Assert.Equal(ev3.GetProperty("y").GetSingle(), v3.y);
                    Assert.Equal(ev3.GetProperty("z").GetSingle(), v3.z);

                    Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"quaternion\":{input.GetProperty("quaternion").GetRawText()}}}"), "quaternion", out Quaternion q, out err), err);
                    var eq = expected.GetProperty("quaternion");
                    Assert.Equal(eq.GetProperty("x").GetSingle(), q.x);
                    Assert.Equal(eq.GetProperty("y").GetSingle(), q.y);
                    Assert.Equal(eq.GetProperty("z").GetSingle(), q.z);
                    Assert.Equal(eq.GetProperty("w").GetSingle(), q.w);

                    Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"color\":{input.GetProperty("color").GetRawText()}}}"), "color", out Color c, out err), err);
                    var ec = expected.GetProperty("color");
                    Assert.Equal(ec.GetProperty("r").GetSingle(), c.r);
                    Assert.Equal(ec.GetProperty("g").GetSingle(), c.g);
                    Assert.Equal(ec.GetProperty("b").GetSingle(), c.b);
                    Assert.Equal(ec.GetProperty("a").GetSingle(), c.a);
                    break;
                }
                default:
                    throw new InvalidOperationException($"Unrecognized JSON decoded kind '{kind}' on '{id}'.");
            }
        }

        private static void AssertProtobufDecodedVector(string id, string kind, JsonElement input, JsonElement expected)
        {
            switch (kind)
            {
                case "field-numbers":
                {
                    var cases = input.GetProperty("cases").EnumerateArray().ToArray();
                    var expectedNumbers = expected.GetProperty("numbers").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                    Assert.Equal(cases.Length, expectedNumbers.Length);
                    for (var i = 0; i < cases.Length; i++)
                    {
                        var actual = TerunProtobufFieldNumber.Resolve(
                            cases[i].GetProperty("canonicalIdentity").GetString(),
                            cases[i].GetProperty("explicit").GetInt32());
                        Assert.Equal(expectedNumbers[i], actual);
                    }
                    break;
                }
                case "fields":
                {
                    var buffer = new List<byte>();
                    foreach (var field in input.GetProperty("fields").EnumerateArray())
                        WriteProtobufField(buffer, field);

                    var wire = buffer.ToArray();
                    if (expected.TryGetProperty("expectEmptyWire", out var emptyEl) && emptyEl.GetBoolean())
                        Assert.Empty(wire);

                    foreach (var field in expected.GetProperty("fields").EnumerateArray())
                        AssertProtobufFieldDecoded(id, wire, field);
                    break;
                }
                case "raw-decode":
                {
                    var wire = TerunSpecVectorLoader.ParseHex(input.GetProperty("hex").GetString());
                    foreach (var field in expected.GetProperty("fields").EnumerateArray())
                        AssertProtobufFieldDecoded(id, wire, field);
                    break;
                }
                default:
                    throw new InvalidOperationException($"Unrecognized Protobuf decoded kind '{kind}' on '{id}'.");
            }
        }

        private static void WriteProtobufField(List<byte> buffer, JsonElement field)
        {
            var number = field.GetProperty("number").GetInt32();
            var typeName = field.GetProperty("type").GetString();
            var value = field.GetProperty("value");
            switch (typeName)
            {
                case "bool":
                    TerunProtobufWire.WriteBool(buffer, number, value.GetBoolean());
                    break;
                case "int32":
                    TerunProtobufWire.WriteInt32(buffer, number, value.GetInt32());
                    break;
                case "uint32":
                    TerunProtobufWire.WriteUInt32(buffer, number, value.GetUInt32());
                    break;
                case "i64":
                    TerunProtobufWire.WriteInt64(buffer, number, long.Parse(value.GetString(), CultureInfo.InvariantCulture));
                    break;
                case "u64":
                    TerunProtobufWire.WriteUInt64(buffer, number, ulong.Parse(value.GetString(), CultureInfo.InvariantCulture));
                    break;
                case "float32":
                    TerunProtobufWire.WriteFloat(buffer, number, (float)ParseSpecialDouble(value));
                    break;
                case "float64":
                    TerunProtobufWire.WriteDouble(buffer, number, ParseSpecialDouble(value));
                    break;
                case "string":
                    TerunProtobufWire.WriteString(buffer, number, value.GetString());
                    break;
                case "vector2":
                    TerunProtobufWire.WriteVector2(buffer, number, new Vector2 { x = value.GetProperty("x").GetSingle(), y = value.GetProperty("y").GetSingle() });
                    break;
                case "vector3":
                    TerunProtobufWire.WriteVector3(buffer, number, new Vector3 { x = value.GetProperty("x").GetSingle(), y = value.GetProperty("y").GetSingle(), z = value.GetProperty("z").GetSingle() });
                    break;
                case "quaternion":
                    TerunProtobufWire.WriteQuaternion(buffer, number, new Quaternion { x = value.GetProperty("x").GetSingle(), y = value.GetProperty("y").GetSingle(), z = value.GetProperty("z").GetSingle(), w = value.GetProperty("w").GetSingle() });
                    break;
                case "color":
                    TerunProtobufWire.WriteColor(buffer, number, new Color { r = value.GetProperty("r").GetSingle(), g = value.GetProperty("g").GetSingle(), b = value.GetProperty("b").GetSingle(), a = value.GetProperty("a").GetSingle() });
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported Protobuf field type '{typeName}'.");
            }
        }

        private static void AssertProtobufFieldDecoded(string id, byte[] wire, JsonElement expected)
        {
            var number = expected.GetProperty("number").GetInt32();
            var typeName = expected.GetProperty("type").GetString();
            var value = expected.GetProperty("value");
            string err;
            switch (typeName)
            {
                case "bool":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out bool actualBool, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetBoolean(), actualBool);
                    break;
                case "int32":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out int actualInt, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetInt32(), actualInt);
                    break;
                case "uint32":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out uint actualUInt, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetUInt32(), actualUInt);
                    break;
                case "i64":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out long actualLong, out err), $"{id}#{number}: {err}");
                    Assert.Equal(long.Parse(value.GetString(), CultureInfo.InvariantCulture), actualLong);
                    break;
                case "u64":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out ulong actualULong, out err), $"{id}#{number}: {err}");
                    Assert.Equal(ulong.Parse(value.GetString(), CultureInfo.InvariantCulture), actualULong);
                    break;
                case "float32":
                    var expF = (float)ParseSpecialDouble(value);
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out float actualF, out err), $"{id}#{number}: {err}");
                    Assert.True(float.IsNaN(expF) ? float.IsNaN(actualF) : actualF == expF, $"{id}#{number}: expected={expF}, actual={actualF}");
                    break;
                case "float64":
                    var expD = ParseSpecialDouble(value);
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out double actualD, out err), $"{id}#{number}: {err}");
                    Assert.True(double.IsNaN(expD) ? double.IsNaN(actualD) : actualD == expD, $"{id}#{number}: expected={expD}, actual={actualD}");
                    break;
                case "string":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out string actualStr, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetString(), actualStr);
                    break;
                case "vector2":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out Vector2 v2, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetProperty("x").GetSingle(), v2.x);
                    Assert.Equal(value.GetProperty("y").GetSingle(), v2.y);
                    break;
                case "vector3":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out Vector3 v3, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetProperty("x").GetSingle(), v3.x);
                    Assert.Equal(value.GetProperty("y").GetSingle(), v3.y);
                    Assert.Equal(value.GetProperty("z").GetSingle(), v3.z);
                    break;
                case "quaternion":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out Quaternion q, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetProperty("x").GetSingle(), q.x);
                    Assert.Equal(value.GetProperty("y").GetSingle(), q.y);
                    Assert.Equal(value.GetProperty("z").GetSingle(), q.z);
                    Assert.Equal(value.GetProperty("w").GetSingle(), q.w);
                    break;
                case "color":
                    Assert.True(TerunInboundProtobuf.TryRead(wire, number, out Color c, out err), $"{id}#{number}: {err}");
                    Assert.Equal(value.GetProperty("r").GetSingle(), c.r);
                    Assert.Equal(value.GetProperty("g").GetSingle(), c.g);
                    Assert.Equal(value.GetProperty("b").GetSingle(), c.b);
                    Assert.Equal(value.GetProperty("a").GetSingle(), c.a);
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported Protobuf field type '{typeName}'.");
            }
        }

        private static double ParseSpecialDouble(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Number)
                return element.GetDouble();
            var text = element.GetString()?.ToLowerInvariant();
            return text switch
            {
                "-0.0" => -0.0d,
                "nan" or "+nan" or "-nan" => double.NaN,
                "+inf" or "inf" or "+infinity" or "infinity" => double.PositiveInfinity,
                "-inf" or "-infinity" => double.NegativeInfinity,
                _ => throw new InvalidOperationException($"Unsupported float marker '{text}'.")
            };
        }

        private sealed class NonFiniteJsonProbe
        {
            public float f32Nan { get; set; }
            public float f32PosInf { get; set; }
            public float f32NegInf { get; set; }
            public double f64Nan { get; set; }
            public double f64PosInf { get; set; }
            public double f64NegInf { get; set; }
        }
    }
}
