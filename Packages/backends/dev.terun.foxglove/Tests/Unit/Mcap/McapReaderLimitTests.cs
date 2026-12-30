// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP decoder inventory, streaming/indexed limits, and remote HTTP CORS/token precedence tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System;
using Foxglove;
using Google.Protobuf;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapReaderLimitTests
    {
        [Fact]
                public void McapRecordDecoder_IndexedAddSchemaAndChannel_HandlesLargeInventoryAndDetectsConflicts()
                {
                    var schemas = new List<McapSchema>();
                    var schemasById = new Dictionary<ushort, McapSchema>();
                    var channels = new List<McapChannel>();
                    var channelsById = new Dictionary<ushort, McapChannel>();

                    for (ushort id = 1; id <= 10000; id++)
                    {
                        McapRecordDecoder.AddSchema(schemas, schemasById, new McapSchema
                        {
                            Id = id,
                            Name = "s" + id,
                            Encoding = "jsonschema",
                            Data = Array.Empty<byte>()
                        });
                        McapRecordDecoder.AddChannel(channels, channelsById, new McapChannel
                        {
                            Id = id,
                            SchemaId = id,
                            Topic = "/topic/" + id,
                            MessageEncoding = "json"
                        });
                    }

                    Assert.Equal(10000, schemas.Count);
                    Assert.Equal(10000, channels.Count);

                    Assert.Throws<InvalidDataException>(() => McapRecordDecoder.AddSchema(schemas, schemasById, new McapSchema
                    {
                        Id = 1,
                        Name = "conflicting",
                        Encoding = "jsonschema",
                        Data = Array.Empty<byte>()
                    }));
                    Assert.Throws<InvalidDataException>(() => McapRecordDecoder.AddChannel(channels, channelsById, new McapChannel
                    {
                        Id = 1,
                        SchemaId = 1,
                        Topic = "/conflicting",
                        MessageEncoding = "json"
                    }));
                }

        [Fact]
                public void McapStreamingReader_EnforcesSummaryIndexRecordLimit()
                {
                    using var ms = new MemoryStream();
                    using (var recorder = new McapRecorder(ms, new ConsoleLogger(), chunkSizeBytes: 64, leaveOpen: true))
                    {
                        recorder.AddChannel(1, "/s", "json", "s.Msg", "jsonschema", "{}");
                        var payload = new byte[48];
                        for (uint i = 1; i <= 5; i++)
                            recorder.WriteMessage(1, i * 1000UL, payload);
                        recorder.Close();
                    }

                    ms.Position = 0;
                    var limits = new McapSequentialReadLimits
                    {
                        MaxSummaryIndexRecords = 1
                    };
                    using var reader = new McapStreamingReader(ms, leaveOpen: true, sequentialReadLimits: limits);
                    Assert.Throws<InvalidOperationException>(() => reader.Read());
                }

        [Fact]
                public void McapIndexedReader_ReadMessages_EnforcesMaxPayloadBytes()
                {
                    using var ms = new MemoryStream();
                    using (var recorder = new McapRecorder(ms, new ConsoleLogger(), chunkSizeBytes: 512, leaveOpen: true))
                    {
                        recorder.AddChannel(1, "/p", "json", "p.Msg", "jsonschema", "{}");
                        var payload = new byte[1024];
                        for (uint i = 1; i <= 4; i++)
                            recorder.WriteMessage(1, i * 1000UL, payload);
                        recorder.Close();
                    }

                    ms.Position = 0;
                    using var reader = new McapIndexedReader(ms, leaveOpen: true);
                    var options = new McapReadOptions { MaxPayloadBytes = 2048 };
                    Assert.Throws<InvalidOperationException>(() => reader.ReadMessages(options));
                }

        [Fact]
                public async Task RemoteMcapHttpServer_TokenlessDirectFile_RejectsUntrustedBrowserOrigin()
                {
                    var path = Path.Combine(Path.GetTempPath(), "u2f-sec-http-" + Guid.NewGuid().ToString("N") + ".mcap");
                    try
                    {
                        using (var fs = File.Create(path))
                        using (var recorder = new McapRecorder(fs, new ConsoleLogger()))
                        {
                            recorder.AddChannel(1, "/x", "json", "x.Msg", "jsonschema", "{}");
                            recorder.WriteMessage(1, 1000UL, Encoding.UTF8.GetBytes("{}"));
                            recorder.Close();
                        }

                        var port = GetFreeLoopbackPort();
                        using var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                        {
                            Host = "127.0.0.1",
                            Port = port,
                            McapPath = path,
                            SourceId = "sec-test",
                            RequiredBearerToken = string.Empty,
                            RequireTrustedOriginWhenTokenless = true
                        });

                        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
                        {
                            BaseAddress = new Uri(server.BaseUrl),
                            Timeout = TimeSpan.FromSeconds(10)
                        };

                        using var evilReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-test.mcap");
                        evilReq.Headers.Add("Origin", "https://evil.example");
                        using var evilResp = await client.SendAsync(evilReq);
                        Assert.Equal(HttpStatusCode.Forbidden, evilResp.StatusCode);
                        Assert.False(evilResp.Headers.Contains("Access-Control-Allow-Origin"));

                        using var localResp = await client.GetAsync("/v1/files/sec-test.mcap");
                        Assert.Equal(HttpStatusCode.OK, localResp.StatusCode);
                    }
                    finally
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }

        [Fact]
                public void McapIndexedReader_BoundedRead_EnforcesRetainedPayloadBytesAcrossSortModes()
                {
                    using var ms = new MemoryStream();
                    using (var recorder = new McapRecorder(ms, new ConsoleLogger(), chunkSizeBytes: 512, leaveOpen: true))
                    {
                        recorder.AddChannel(1, "/p", "json", "p.Msg", "jsonschema", "{}");
                        var payload = new byte[1024];
                        for (uint i = 1; i <= 6; i++)
                            recorder.WriteMessage(1, i * 1000UL, payload);
                        recorder.Close();
                    }

                    ms.Position = 0;
                    using var reader = new McapIndexedReader(ms, leaveOpen: true);

                    // Total file payload is 6144 B, but retaining 2 messages (2048 B) must succeed under a 2500 B budget.
                    var desc = reader.ReadMessages(new McapReadOptions
                    {
                        Order = McapReadOrder.LogTimeDescending,
                        MaxMessages = 2,
                        MaxPayloadBytes = 2500
                    });
                    Assert.Equal(new[] { 6000UL, 5000UL }, desc.Select(m => m.LogTime).ToArray());

                    var asc = reader.ReadMessages(new McapReadOptions
                    {
                        Order = McapReadOrder.LogTimeAscending,
                        MaxMessages = 2,
                        MaxPayloadBytes = 2500
                    });
                    Assert.Equal(new[] { 5000UL, 6000UL }, asc.Select(m => m.LogTime).ToArray());

                    var fileOrder = reader.ReadMessages(new McapReadOptions
                    {
                        Order = McapReadOrder.FileOrder,
                        MaxMessages = 2,
                        MaxPayloadBytes = 2500
                    });
                    Assert.Equal(new[] { 1000UL, 2000UL }, fileOrder.Select(m => m.LogTime).ToArray());

                    // Retaining 2 messages (2048 B) must fail under a 1500 B budget in all three sort orders.
                    foreach (var order in new[] { McapReadOrder.FileOrder, McapReadOrder.LogTimeAscending, McapReadOrder.LogTimeDescending })
                    {
                        Assert.Throws<InvalidOperationException>(() => reader.ReadMessages(new McapReadOptions
                        {
                            Order = order,
                            MaxMessages = 2,
                            MaxPayloadBytes = 1500
                        }));
                    }
                }

        [Fact]
                public async Task RemoteMcapHttpServer_CorsAndTokenPrecedenceMatrix()
                {
                    var path = Path.Combine(Path.GetTempPath(), "u2f-sec-cors-" + Guid.NewGuid().ToString("N") + ".mcap");
                    try
                    {
                        using (var fs = File.Create(path))
                        using (var recorder = new McapRecorder(fs, new ConsoleLogger()))
                        {
                            recorder.AddChannel(1, "/x", "json", "x.Msg", "jsonschema", "{}");
                            recorder.WriteMessage(1, 1000UL, Encoding.UTF8.GetBytes("{}"));
                            recorder.Close();
                        }

                        // 1. Tokenless + allowlist + RequireTrustedOriginWhenTokenless=true.
                        var port1 = GetFreeLoopbackPort();
                        using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                        {
                            Host = "127.0.0.1",
                            Port = port1,
                            McapPath = path,
                            SourceId = "sec-cors",
                            RequiredBearerToken = string.Empty,
                            AllowedBrowserOrigins = new[] { "https://app.foxglove.dev" },
                            RequireTrustedOriginWhenTokenless = true
                        }))
                        using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                        {
                            using var allowedReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                            allowedReq.Headers.Add("Origin", "https://app.foxglove.dev");
                            using var allowedResp = await client.SendAsync(allowedReq);
                            Assert.Equal(HttpStatusCode.OK, allowedResp.StatusCode);
                            Assert.Equal("https://app.foxglove.dev", allowedResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

                            using var preflightReq = new HttpRequestMessage(HttpMethod.Options, "/v1/files/sec-cors.mcap");
                            preflightReq.Headers.Add("Origin", "https://app.foxglove.dev");
                            using var preflightResp = await client.SendAsync(preflightReq);
                            Assert.Equal(HttpStatusCode.NoContent, preflightResp.StatusCode);
                            Assert.Equal("https://app.foxglove.dev", preflightResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

                            using var deniedReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                            deniedReq.Headers.Add("Origin", "https://evil.example");
                            using var deniedResp = await client.SendAsync(deniedReq);
                            Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);
                            Assert.False(deniedResp.Headers.Contains("Access-Control-Allow-Origin"));
                        }

                        // 2. Bearer token takes precedence for auth; CORS headers still honor AllowedBrowserOrigins.
                        var port2 = GetFreeLoopbackPort();
                        using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                        {
                            Host = "127.0.0.1",
                            Port = port2,
                            McapPath = path,
                            SourceId = "sec-cors",
                            RequiredBearerToken = "secret-token",
                            AllowedBrowserOrigins = new[] { "https://app.foxglove.dev" },
                            RequireTrustedOriginWhenTokenless = true
                        }))
                        using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                        {
                            using var noTokenResp = await client.GetAsync("/v1/files/sec-cors.mcap");
                            Assert.Equal(HttpStatusCode.Unauthorized, noTokenResp.StatusCode);

                            using var okReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                            okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
                            okReq.Headers.Add("Origin", "https://app.foxglove.dev");
                            using var okResp = await client.SendAsync(okReq);
                            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
                            Assert.Equal("https://app.foxglove.dev", okResp.Headers.GetValues("Access-Control-Allow-Origin").Single());

                            using var otherOriginReq = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                            otherOriginReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
                            otherOriginReq.Headers.Add("Origin", "https://other.example");
                            using var otherOriginResp = await client.SendAsync(otherOriginReq);
                            Assert.Equal(HttpStatusCode.Forbidden, otherOriginResp.StatusCode);
                            Assert.False(otherOriginResp.Headers.Contains("Access-Control-Allow-Origin"));
                        }

                        // 3. Explicit empty AllowedBrowserOrigins denies all browser origins even when RequireTrustedOriginWhenTokenless=false.
                        var port3 = GetFreeLoopbackPort();
                        using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                        {
                            Host = "127.0.0.1",
                            Port = port3,
                            McapPath = path,
                            SourceId = "sec-cors",
                            RequiredBearerToken = string.Empty,
                            AllowedBrowserOrigins = Array.Empty<string>(),
                            RequireTrustedOriginWhenTokenless = false
                        }))
                        using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                            req.Headers.Add("Origin", "https://app.foxglove.dev");
                            using var resp = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                            Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));

                            using var localResp = await client.GetAsync("/v1/files/sec-cors.mcap");
                            Assert.Equal(HttpStatusCode.OK, localResp.StatusCode);
                        }

                        // 4. Null AllowedBrowserOrigins with RequireTrustedOriginWhenTokenless=false preserves legacy loopback wildcard CORS.
                        var port4 = GetFreeLoopbackPort();
                        using (var server = RemoteMcapHttpServer.Start(new RemoteMcapHttpOptions
                        {
                            Host = "127.0.0.1",
                            Port = port4,
                            McapPath = path,
                            SourceId = "sec-cors",
                            RequiredBearerToken = string.Empty,
                            AllowedBrowserOrigins = null,
                            RequireTrustedOriginWhenTokenless = false
                        }))
                        using (var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseUrl) })
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/files/sec-cors.mcap");
                            req.Headers.Add("Origin", "https://any.example");
                            using var resp = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                            Assert.Equal("*", resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
                        }
                    }
                    finally
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }

        private static int GetFreeLoopbackPort()
                {
                    using var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    return ((IPEndPoint)listener.LocalEndpoint).Port;
                }
    }
}
