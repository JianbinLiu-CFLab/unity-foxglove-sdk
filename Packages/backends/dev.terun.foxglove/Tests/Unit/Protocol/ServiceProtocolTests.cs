// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Server capabilities, DTO field names, service advertise, and binary service codec tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Protocol")]
    public sealed partial class ServiceProtocolTests
    {
        [Fact]
                public void ServerInfoCapabilities()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    fake.SimulateConnect(1);
                    var json = fake.SentTexts(1)[0];
                    var info = JObject.Parse(json);
                    var caps = info["capabilities"] as JArray;
                    Assert.True(caps != null, "capabilities present");
                    Assert.True(caps.ToString().Contains("parameters"), "capabilities includes parameters");
                    Assert.True(caps.ToString().Contains("services"), "capabilities includes services");
                    Assert.True(caps.ToString().Contains("parametersSubscribe"), "capabilities includes parametersSubscribe (Phase 7)");
                    Assert.True(!caps.ToString().Contains("assets"), "capabilities excludes assets");
                    Assert.True(!caps.ToString().Contains("playbackControl"), "capabilities excludes playbackControl");
                    Assert.True(info["supportedEncodings"]?[0]?.ToString() == "json", "supportedEncodings includes json");
                }

        [Fact]
                public void DtoFieldNames()
                {
                    var setParams = new SetParameters
                    {
                        Parameters = new List<Parameter> { new Parameter { Name = "p1", Value = 42 } },
                        Id = "req1"
                    };
                    var json = JsonConvert.SerializeObject(setParams);
                    var obj = JObject.Parse(json);
                    Assert.True(obj["op"]?.ToString() == "setParameters", "SetParameters op");
                    Assert.True(obj["parameters"]?[0]?["name"]?.ToString() == "p1", "param name");
                    Assert.True((int)obj["parameters"][0]["value"] == 42, "param value");

                    var unsub = new UnsubscribeParameterUpdates
                    { ParameterNames = new List<string> { "p1", "p2" } };
                    var ujson = JsonConvert.SerializeObject(unsub);
                    Assert.True(JObject.Parse(ujson)["op"]?.ToString() == "unsubscribeParameterUpdates", "UnsubParamUpdates op");

                    var advSvc = new AdvertiseServices
                    {
                        Services = new List<ServiceDescriptor>
                        {
                            new ServiceDescriptor
                            {
                                Name = "/svc", Type = "/svc",
                                Request = new ServiceSchemaDescriptor { SchemaName = "/req", Encoding = "jsonschema" },
                                Response = new ServiceSchemaDescriptor { SchemaName = "/resp", Encoding = "jsonschema" }
                            }
                        }
                    };
                    var ajson = JsonConvert.SerializeObject(advSvc);
                    var aobj = JObject.Parse(ajson);
                    Assert.True(aobj["op"]?.ToString() == "advertiseServices", "AdvertiseServices op");
                    Assert.True(aobj["services"]?[0]?["request"]?["encoding"]?.ToString() == "jsonschema", "request encoding");
                    Assert.True(aobj["services"]?[0]?["response"]?["encoding"]?.ToString() == "jsonschema", "response encoding");

                    var fail = new ServiceCallFailure { ServiceId = 1, CallId = 2, Message = "err" };
                    var fjson = JsonConvert.SerializeObject(fail);
                    var fobj = JObject.Parse(fjson);
                    Assert.True(fobj["serviceId"]?.Value<int>() == 1, "serviceCallFailure serviceId");
                }

        [Fact]
                public void ServiceAdvertiseIncludesSchemaEncodingForJsonSchemas()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    session.RegisterService(new ServiceDescriptor
                    {
                        Name = "/svc", Type = "/svc",
                        Request = new ServiceSchemaDescriptor
                        {
                            Encoding = "json",
                            SchemaEncoding = "custom-schema",
                            SchemaName = "/req",
                            Schema = "{}"
                        },
                        Response = new ServiceSchemaDescriptor
                        {
                            Encoding = "json",
                            SchemaName = "/resp",
                            Schema = "{}"
                        }
                    });

                    fake.SimulateConnect(1);
                    var advertise = JObject.Parse(
                        fake.SentTexts(1).Single(text => JObject.Parse(text)["op"]?.ToString() == "advertiseServices"));

                    Assert.Equal("custom-schema", advertise["services"]?[0]?["request"]?["schemaEncoding"]?.ToString());
                    Assert.Equal("jsonschema", advertise["services"]?[0]?["response"]?["schemaEncoding"]?.ToString());
                    foreach (var side in new[] { "request", "response" })
                    {
                        Assert.Equal(
                            new[] { "encoding", "schema", "schemaEncoding", "schemaName" },
                            ((JObject)advertise["services"]?[0]?[side]).Properties()
                                .Select(property => property.Name)
                                .OrderBy(name => name, StringComparer.Ordinal));
                    }
                }

        [Theory]
                [InlineData("json", "jsonschema")]
                [InlineData("JSON", "jsonschema")]
                [InlineData("protobuf", null)]
                [InlineData(null, null)]
                public void ServiceSchemaDescriptorDefaultsSchemaEncodingByPayloadEncoding(
                    string encoding,
                    string expectedSchemaEncoding)
                {
                    var descriptor = new ServiceSchemaDescriptor
                    {
                        Encoding = encoding,
                        SchemaName = "/schema",
                        Schema = "{}"
                    };

                    Assert.Equal(expectedSchemaEncoding, descriptor.SchemaEncoding);

                    var json = JObject.Parse(JsonConvert.SerializeObject(descriptor));
                    if (expectedSchemaEncoding == null)
                        Assert.Null(json.Property("schemaEncoding"));
                    else
                        Assert.Equal(expectedSchemaEncoding, (string)json["schemaEncoding"]);
                }

        [Theory]
                [InlineData("protobuf")]
                [InlineData("custom-schema")]
                public void ServiceSchemaDescriptorPreservesExplicitNonJsonSchemaEncoding(string schemaEncoding)
                {
                    var descriptor = new ServiceSchemaDescriptor
                    {
                        Encoding = "protobuf",
                        SchemaEncoding = schemaEncoding,
                        SchemaName = "/schema",
                        Schema = "{}"
                    };

                    Assert.Equal(schemaEncoding, descriptor.SchemaEncoding);
                    var json = JObject.Parse(JsonConvert.SerializeObject(descriptor));
                    Assert.Equal(schemaEncoding, (string)json["schemaEncoding"]);
                }

        [Fact]
                public void ServiceSchemaDescriptorEmptyExplicitSchemaEncodingUsesJsonDefault()
                {
                    var descriptor = new ServiceSchemaDescriptor
                    {
                        Encoding = "json",
                        SchemaEncoding = string.Empty
                    };

                    Assert.Equal("jsonschema", descriptor.SchemaEncoding);

                    var json = JObject.Parse(JsonConvert.SerializeObject(descriptor));
                    Assert.Equal("jsonschema", (string)json["schemaEncoding"]);
                }

        [Fact]
                public void BinaryServiceCodec()
                {
                    var payload = Encoding.UTF8.GetBytes("{\"x\":1}");
                    var resp = BinaryEncoding.EncodeServerServiceCallResponse(5, 10, "json", payload);
                    Assert.True(resp[0] == ServerOpcode.ServiceCallResponse, "Response opcode correct");

                    var req = EncodeClientServiceCallRequest(5, 10, "json", payload);

                    var decoded = BinaryEncoding.TryDecodeClientServiceCallRequest(req,
                        out var sid, out var cid, out var decEnc, out var pl);
                    Assert.True(decoded, "Client decode succeeds");
                    AssertEqual(5u, sid, "serviceId roundtrip");
                    AssertEqual(10u, cid, "callId roundtrip");
                    Assert.True(decEnc == "json", "encoding roundtrip");
                    Assert.True(Encoding.UTF8.GetString(pl) == "{\"x\":1}", "payload roundtrip");
                }

        private static void AssertEqual<T>(T expected, T actual, string label) where T : IEquatable<T>
                {
                    Assert.True(expected.Equals(actual), $"{label} (expected={expected}, actual={actual})");
                }
    }
}
