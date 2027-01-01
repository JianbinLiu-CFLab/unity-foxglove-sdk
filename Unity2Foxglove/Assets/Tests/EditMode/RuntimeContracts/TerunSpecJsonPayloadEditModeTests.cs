// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/RuntimeContracts
// Purpose: Verify payload.json conformance vectors under Unity Mono formatting and decoding.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.EditMode.RuntimeContracts
{
    public sealed class TerunSpecJsonPayloadEditModeTests
    {
        [Test]
        public void AllDeclaredJsonPayloadVectorsPassUnderUnityMono()
        {
            var repoRoot = Directory.GetParent(Application.dataPath)?.Parent?.FullName;
            Assert.IsFalse(string.IsNullOrEmpty(repoRoot), "Repository root could not be determined.");
            var vectorDir = Path.Combine(repoRoot, "spec", "vectors", "payload.json");
            if (!Directory.Exists(vectorDir))
                Assert.Ignore("spec/vectors/payload.json directory is unavailable in this test environment.");

            var files = Directory.GetFiles(vectorDir, "*.json", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            Assert.IsNotEmpty(files, "Expected at least one payload.json vector file.");

            var executed = 0;
            foreach (var file in files)
            {
                var doc = JObject.Parse(File.ReadAllText(file));
                Assert.AreEqual("payload.json", doc.Value<string>("capability"));
                foreach (var item in (JArray)doc["vectors"])
                {
                    if (item.Value<bool?>("retired") == true)
                        continue;

                    var id = item.Value<string>("id");
                    var level = item.Value<string>("level");
                    var input = (JObject)item["input"];
                    var expected = (JObject)item["expected"];
                    var kind = input.Value<string>("kind");

                    if (string.Equals(level, "decoded", StringComparison.Ordinal))
                    {
                        VerifyDecodedVector(id, kind, input, expected);
                    }
                    else if (string.Equals(level, "reject", StringComparison.Ordinal))
                    {
                        VerifyRejectVector(id, kind, input);
                    }
                    else
                    {
                        Assert.Fail($"Unsupported payload.json level '{level}' on '{id}'.");
                    }

                    executed++;
                }
            }

            Assert.Greater(executed, 0, "Expected at least one active payload.json vector to run.");
        }

        private static void VerifyDecodedVector(string id, string kind, JObject input, JObject expected)
        {
            switch (kind)
            {
                case "scalar":
                {
                    var field = input.Value<string>("field");
                    var typeName = input.Value<string>("type");
                    if (string.Equals(typeName, "float32", StringComparison.Ordinal))
                    {
                        var exp = expected.Value<float>("value");
                        var monoText = input.Value<float>("value").ToString("R", CultureInfo.InvariantCulture);
                        Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"{field}\":{monoText}}}"), field, out float actual, out var err), $"{id}: {err}");
                        Assert.AreEqual(exp, actual);
                        foreach (var cand in (JArray)input["wireCandidates"])
                        {
                            Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(cand.Value<string>()), field, out float parsed, out err), $"{id}: {err}");
                            Assert.AreEqual(exp, parsed);
                        }
                    }
                    else if (string.Equals(typeName, "float64", StringComparison.Ordinal))
                    {
                        var exp = expected.Value<double>("value");
                        var monoText = input.Value<double>("value").ToString("R", CultureInfo.InvariantCulture);
                        Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"{field}\":{monoText}}}"), field, out double actual, out var err), $"{id}: {err}");
                        Assert.AreEqual(exp, actual);
                        foreach (var cand in (JArray)input["wireCandidates"])
                        {
                            Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(cand.Value<string>()), field, out double parsed, out err), $"{id}: {err}");
                            Assert.AreEqual(exp, parsed);
                        }
                    }
                    else if (string.Equals(typeName, "string", StringComparison.Ordinal))
                    {
                        var sb = new StringBuilder();
                        sb.Append("{\"").Append(field).Append("\":");
                        TerunInboundJson.AppendObject(sb, input.Value<string>("value"));
                        sb.Append('}');
                        Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(sb.ToString()), field, out string actual, out var err), $"{id}: {err}");
                        Assert.AreEqual(expected.Value<string>("value"), actual);
                    }
                    else
                    {
                        Assert.Fail($"Unsupported JSON scalar type '{typeName}' on '{id}'.");
                    }
                    break;
                }
                case "negative-zero":
                {
                    var field = input.Value<string>("field");
                    var exp = expected.Value<double>("value");
                    foreach (var cand in (JArray)input["wireCandidates"])
                    {
                        Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes(cand.Value<string>()), field, out double parsed, out var err), $"{id}: {err}");
                        Assert.AreEqual(exp, parsed);
                    }
                    var negFloatText = (-0.0f).ToString("R", CultureInfo.InvariantCulture);
                    Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"{field}\":{negFloatText}}}"), field, out float negFloat, out var fErr), $"{id}: {fErr}");
                    Assert.AreEqual(0f, negFloat);
                    var negDoubleText = (-0.0d).ToString("R", CultureInfo.InvariantCulture);
                    Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"{field}\":{negDoubleText}}}"), field, out double negDouble, out var dErr), $"{id}: {dErr}");
                    Assert.AreEqual(0d, negDouble);
                    break;
                }
                case "non-finite-map":
                {
                    var sb = new StringBuilder();
                    TerunInboundJson.AppendObject(sb, new NonFiniteJsonProbe
                    {
                        f32Nan = float.NaN,
                        f32PosInf = float.PositiveInfinity,
                        f32NegInf = float.NegativeInfinity,
                        f64Nan = double.NaN,
                        f64PosInf = double.PositiveInfinity,
                        f64NegInf = double.NegativeInfinity
                    });
                    var parsed = JObject.Parse(sb.ToString());
                    foreach (var prop in ((JObject)expected["json"]).Properties())
                        Assert.AreEqual(JTokenType.Null, parsed[prop.Name].Type, $"{id}.{prop.Name} must serialize as null.");
                    break;
                }
                case "int64-map":
                {
                    var inEntries = (JArray)input["entries"];
                    var expEntries = (JArray)expected["entries"];
                    Assert.IsNotEmpty(inEntries);
                    Assert.AreEqual(inEntries.Count, expEntries.Count, $"{id}: input/expected entry count mismatch.");
                    for (var i = 0; i < inEntries.Count; i++)
                    {
                        var inEntry = (JObject)inEntries[i];
                        var expEntry = (JObject)expEntries[i];
                        var key = inEntry.Value<string>("key");
                        var typeName = inEntry.Value<string>("type");
                        var inputText = inEntry.Value<string>("value");
                        var expectedText = expEntry.Value<string>("value");
                        Assert.AreEqual(key, expEntry.Value<string>("key"));
                        Assert.AreEqual(typeName, expEntry.Value<string>("type"));
                        var wire = Encoding.UTF8.GetBytes($"{{\"{key}\":{inputText}}}");
                        if (string.Equals(typeName, "i64", StringComparison.Ordinal))
                        {
                            Assert.IsTrue(TerunInboundJson.TryRead(wire, key, out long actual, out var err), $"{id}.{key}: {err}");
                            Assert.AreEqual(long.Parse(expectedText, CultureInfo.InvariantCulture), actual);
                        }
                        else if (string.Equals(typeName, "u64", StringComparison.Ordinal))
                        {
                            Assert.IsTrue(TerunInboundJson.TryRead(wire, key, out ulong actual, out var err), $"{id}.{key}: {err}");
                            Assert.AreEqual(ulong.Parse(expectedText, CultureInfo.InvariantCulture), actual);
                        }
                        else
                        {
                            Assert.Fail($"Unsupported int64-map type '{typeName}' on '{id}'.");
                        }
                    }
                    break;
                }
                case "geometry-map":
                {
                    Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"vector2\":{input["vector2"]}}}"), "vector2", out Vector2 v2, out var err), err);
                    Assert.AreEqual(expected["vector2"].Value<float>("x"), v2.x);
                    Assert.AreEqual(expected["vector2"].Value<float>("y"), v2.y);

                    Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"vector3\":{input["vector3"]}}}"), "vector3", out Vector3 v3, out err), err);
                    Assert.AreEqual(expected["vector3"].Value<float>("x"), v3.x);
                    Assert.AreEqual(expected["vector3"].Value<float>("y"), v3.y);
                    Assert.AreEqual(expected["vector3"].Value<float>("z"), v3.z);

                    Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"quaternion\":{input["quaternion"]}}}"), "quaternion", out Quaternion q, out err), err);
                    Assert.AreEqual(expected["quaternion"].Value<float>("x"), q.x);
                    Assert.AreEqual(expected["quaternion"].Value<float>("y"), q.y);
                    Assert.AreEqual(expected["quaternion"].Value<float>("z"), q.z);
                    Assert.AreEqual(expected["quaternion"].Value<float>("w"), q.w);

                    Assert.IsTrue(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes($"{{\"color\":{input["color"]}}}"), "color", out Color c, out err), err);
                    Assert.AreEqual(expected["color"].Value<float>("r"), c.r);
                    Assert.AreEqual(expected["color"].Value<float>("g"), c.g);
                    Assert.AreEqual(expected["color"].Value<float>("b"), c.b);
                    Assert.AreEqual(expected["color"].Value<float>("a"), c.a);
                    break;
                }
                default:
                    Assert.Fail($"Unrecognized JSON decoded kind '{kind}' on '{id}'.");
                    break;
            }
        }

        private static void VerifyRejectVector(string id, string kind, JObject input)
        {
            var field = input.Value<string>("field");
            var raw = ParseHex(input.Value<string>("hex"));
            bool accepted = false;
            switch (kind)
            {
                case "raw-float32":
                    accepted = TerunInboundJson.TryRead(raw, field, out float _, out _);
                    break;
                case "raw-float64":
                    accepted = TerunInboundJson.TryRead(raw, field, out double _, out _);
                    break;
                case "raw-string":
                    accepted = TerunInboundJson.TryRead(raw, field, out string _, out _);
                    break;
                default:
                    Assert.Fail($"Unrecognized JSON reject kind '{kind}' on '{id}'.");
                    break;
            }

            Assert.IsFalse(accepted, $"{id}: expected rejection.");
        }

        private static byte[] ParseHex(string hex)
        {
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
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
