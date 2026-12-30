// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Exercises the local remote MCAP prototype against indexed and summary-less files.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class RemoteMcapPrototypeContractTests
    {
        private const string Token = "remote-reader-test-token";
        private const string SourceId = "remote-reader-source";
        private const string ManifestName = "Remote reader fixture";

        [Fact]
        public void RemoteMcapTypesResolveByTheirOriginalNames()
        {
            var assembly = typeof(RemoteMcapDataSourcePrototype).Assembly;
            foreach (var name in new[]
            {
                "RemoteMcapManifest",
                "RemoteMcapSource",
                "RemoteMcapTopic",
                "RemoteMcapSchema",
                "RemoteMcapProblem",
                "RemoteMcapRequest",
                "RemoteMcapAuthorizationResult",
                "RemoteMcapManifestResponse",
                "RemoteMcapDataResponse",
                "RemoteMcapManifestMapper",
                "RemoteMcapDataSourcePrototype"
            })
            {
                Assert.NotNull(assembly.GetType("Unity.FoxgloveSDK.IO." + name));
            }
        }

        [Fact]
        public void InvalidBearerDeniesManifestWithoutDataRoutes()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);
                var response = prototype.GetManifest(new RemoteMcapRequest { BearerToken = "wrong" });

                Assert.Equal(RemoteMcapResponseStatus.Unauthorized, response.Status);
                Assert.False(response.Authorization.Allowed);
                Assert.Contains("Bearer token rejected", response.Authorization.Reason);
                Assert.Empty(response.Manifest.Sources);
            });
        }

        [Fact]
        public void AuthorizedMultiSourceManifestReportsUnsupportedCapability()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);
                var request = RequestRemoteRead();
                request.RequestMultipleSources = true;

                var response = prototype.GetManifest(request);

                Assert.Equal(RemoteMcapResponseStatus.Unsupported, response.Status);
                Assert.Contains(response.Problems, problem => problem.Code == "UnsupportedMultiSource");
            });
        }

        [Fact]
        public void InMemoryResponseEnforcesExactByteCap()
        {
            var bytes = BuildRemoteIndexedReadFixture();
            WithRemotePrototypeFixture(bytes, path =>
            {
                var atLimit = new RemoteMcapDataSourcePrototype(
                    path, SourceId, ManifestName, Token, maxInMemoryDataBytes: bytes.LongLength);
                var belowLimit = new RemoteMcapDataSourcePrototype(
                    path, SourceId, ManifestName, Token, maxInMemoryDataBytes: bytes.LongLength - 1);
                var source = Assert.Single(atLimit.GetManifest(RequestRemoteRead()).Manifest.Sources);

                var allowed = atLimit.GetData(RequestRemoteRead(source.Id));
                var denied = belowLimit.GetData(RequestRemoteRead(source.Id));

                Assert.Equal(RemoteMcapResponseStatus.Ok, allowed.Status);
                Assert.Equal(bytes, allowed.Data);
                Assert.Equal(RemoteMcapResponseStatus.Unsupported, denied.Status);
                Assert.Contains(denied.Problems, problem => problem.Code == "DataTooLargeForInMemoryResponse");
                Assert.Empty(denied.Data);
            });
        }

        [Fact]
        public void IndexedManifestPreservesSourceMetadataAndProblems()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);

                var response = prototype.GetManifest(RequestRemoteRead());

                Assert.Equal(RemoteMcapResponseStatus.Ok, response.Status);
                Assert.True(response.Authorization.Allowed);
                Assert.Equal(ManifestName, response.Manifest.Name);
                var source = Assert.Single(response.Manifest.Sources);
                Assert.StartsWith(SourceId + "@", source.Id);
                Assert.Contains(Uri.EscapeDataString(source.Id), source.DataUrl);
                Assert.True(source.HasTimeRange);
                Assert.Equal(10UL, source.StartTimeNs);
                Assert.Equal(40UL, source.EndTimeNs);
                Assert.Equal(new[] { "/remote/a", "/remote/b" }, source.Topics.Select(topic => topic.Name));
                Assert.Equal(new ushort[] { 1, 2 }, source.Schemas.Select(schema => schema.Id));
                Assert.Contains(source.Problems, problem => problem.Code == "TerunSchemaMetadataMissing");
            });
        }

        [Fact]
        public void SummarylessManifestPreservesTopicsSchemaAndTimeRange()
        {
            WithRemotePrototypeFixture(BuildRemoteDirectReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);

                var response = prototype.GetManifest(RequestRemoteRead());

                Assert.Equal(RemoteMcapResponseStatus.Ok, response.Status);
                var source = Assert.Single(response.Manifest.Sources);
                Assert.Equal(new[] { "/remote/direct/a", "/remote/direct/b" }, source.Topics.Select(topic => topic.Name));
                Assert.Equal("remote.Direct", Assert.Single(source.Schemas).Name);
                Assert.True(source.HasTimeRange);
                Assert.Equal(10UL, source.StartTimeNs);
                Assert.Equal(40UL, source.EndTimeNs);
            });
        }

        [Fact]
        public void UnknownSourceReturnsNotFoundProblem()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);

                var response = prototype.GetData(RequestRemoteRead("missing"));

                Assert.Equal(RemoteMcapResponseStatus.NotFound, response.Status);
                Assert.Contains(response.Problems, problem => problem.Code == "SourceNotFound");
            });
        }

        [Fact]
        public void AuthorizedDataBytesRoundTripThroughLocalReaders()
        {
            var bytes = BuildRemoteIndexedReadFixture();
            WithRemotePrototypeFixture(bytes, path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);
                var source = Assert.Single(prototype.GetManifest(RequestRemoteRead()).Manifest.Sources);

                var response = prototype.GetData(RequestRemoteRead(source.Id));

                Assert.Equal(RemoteMcapResponseStatus.Ok, response.Status);
                Assert.Equal(bytes, response.Data);
                using (var stream = new MemoryStream(response.Data))
                    Assert.Equal(2, new McapReader(stream).ReadSummary().Channels.Count);

                using (var reader = new McapIndexedReader(new MemoryStream(response.Data), leaveOpen: false))
                    Assert.Equal(4, reader.ReadMessages().Count);

                using var loader = new McapDataLoader(new MemoryStream(response.Data), leaveOpen: false);
                Assert.Equal(2, loader.Initialize().Channels.Count);
                Assert.Equal(4, loader.CreateIterator(new McapDataLoaderQuery()).Count());
            });
        }

        /// <summary>Official manifest serializer emits streamed source metadata, ISO timestamps, topics, and base64 schemas.</summary>
        [Fact]
        public void OfficialManifestSerializerEmitsStreamedSourceSchema()
        {
            var manifest = new RemoteMcapManifest { Name = "Streamed Fixture" };
            var source = new RemoteMcapSource
            {
                Id = "unity2foxglove-v1-fixture",
                DataUrl = "/v1/data?recordingId=fixture&startTime=2026-06-05T12%3A00%3A00Z&endTime=2026-06-05T12%3A00%3A01Z",
                HasTimeRange = true,
                StartTimeNs = 1780660800000000000UL,
                EndTimeNs = 1780660801000000000UL
            };
            source.Topics.Add(new RemoteMcapTopic { ChannelId = 7, Name = "/tf", MessageEncoding = "protobuf", SchemaId = 1 });
            source.Schemas.Add(new RemoteMcapSchema { Id = 1, Name = "foxglove.FrameTransform", Encoding = "protobuf", DataBase64 = "AQIDBA==", DataLength = 4 });
            manifest.Sources.Add(source);

            var json = RemoteMcapOfficialManifestSerializer.Serialize(manifest);
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            var parsed = JObject.Load(reader);
            Assert.Equal("Streamed Fixture", (string)parsed["name"]);
            var src = (JObject)Assert.Single((JArray)parsed["sources"]);
            Assert.Equal(source.DataUrl, (string)src["url"]);
            Assert.Equal("unity2foxglove-v1-fixture", (string)src["id"]);
            Assert.Equal("2026-06-05T12:00:00Z", (string)src["startTime"]);
            Assert.Equal("2026-06-05T12:00:01Z", (string)src["endTime"]);
            Assert.Null(src["supportsRangeRequests"]);

            var topic = (JObject)Assert.Single((JArray)src["topics"]);
            Assert.Equal("/tf", (string)topic["name"]);
            Assert.Equal("protobuf", (string)topic["messageEncoding"]);
            Assert.Equal(1, (int)topic["schemaId"]);

            var schema = (JObject)Assert.Single((JArray)src["schemas"]);
            Assert.Equal(1, (int)schema["id"]);
            Assert.Equal("foxglove.FrameTransform", (string)schema["name"]);
            Assert.Equal("protobuf", (string)schema["encoding"]);
            Assert.Equal("AQIDBA==", (string)schema["data"]);
        }

        /// <summary>RemoteMcapHttpServer serves stamped manifests, direct range/CORS routes, bearer auth, and nanosecond slices, then stops listening on Dispose.</summary>
        [Fact]
        public void HttpServerServesManifestDirectFileRangeCorsBearerAuthAndNanosecondBounds()
        {
            var mcapPath = CreateTimestampedMcapFixture(1780660800000000000UL, 1780660801000000000UL, 1780660802000000000UL);
            var nsPath = CreateTimestampedMcapFixture(10UL, 20UL, 40UL);
            try
            {
                string baseUrl;
                using (var server = StartHttpServerWithRetry(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    McapPath = mcapPath,
                    SourceId = "remote-http",
                    ManifestName = "Remote HTTP Fixture"
                }))
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                {
                    baseUrl = server.BaseUrl;
                    var manifestResp = client.GetAsync(baseUrl + "/v1/manifest").GetAwaiter().GetResult();
                    Assert.Equal(HttpStatusCode.OK, manifestResp.StatusCode);
                    Assert.Equal("application/json", manifestResp.Content.Headers.ContentType?.MediaType);
                    var manifestJson = ParseNoDateJson(manifestResp.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    var recordingId = ExtractRecordingId(manifestJson);
                    Assert.StartsWith("remote-http@", recordingId, StringComparison.Ordinal);

                    Assert.Equal(HttpStatusCode.NotFound,
                        client.GetAsync(baseUrl + "/v1/data?recordingId=remote-http&startTime=2026-06-05T12:00:01Z&endTime=2026-06-05T12:00:01Z").GetAwaiter().GetResult().StatusCode);

                    Assert.Equal(HttpStatusCode.OK,
                        client.SendAsync(new HttpRequestMessage(HttpMethod.Head, baseUrl + "/v1/files/remote-http.mcap")).GetAwaiter().GetResult().StatusCode);

                    var rangeReq = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/v1/files/remote-http.mcap");
                    rangeReq.Headers.Range = new RangeHeaderValue(0, 7);
                    var rangeResp = client.SendAsync(rangeReq).GetAwaiter().GetResult();
                    Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
                    Assert.Equal(new byte[] { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', (byte)'0', 0x0D, 0x0A },
                        rangeResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult());

                    var preflight = new HttpRequestMessage(HttpMethod.Options, baseUrl + "/v1/files/remote-http.mcap");
                    preflight.Headers.TryAddWithoutValidation("Origin", "https://app.foxglove.dev");
                    preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "GET");
                    preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "range, content-type, accept");
                    preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Private-Network", "true");
                    var preflightResp = client.SendAsync(preflight).GetAwaiter().GetResult();
                    Assert.Equal(HttpStatusCode.NoContent, preflightResp.StatusCode);
                    var allowHeaders = string.Join(",", preflightResp.Headers.GetValues("Access-Control-Allow-Headers"));
                    Assert.Contains("Range", allowHeaders, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("Content-Type", allowHeaders, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("Accept", allowHeaders, StringComparison.OrdinalIgnoreCase);
                    Assert.Equal("true", string.Join(",", preflightResp.Headers.GetValues("Access-Control-Allow-Private-Network")), ignoreCase: true);

                    var dataResp = client.GetAsync(baseUrl + "/v1/data?recordingId=" + Uri.EscapeDataString(recordingId) + "&startTime=2026-06-05T12:00:01Z&endTime=2026-06-05T12:00:01Z").GetAwaiter().GetResult();
                    Assert.Equal(HttpStatusCode.OK, dataResp.StatusCode);
                    Assert.Equal("application/octet-stream", dataResp.Content.Headers.ContentType?.MediaType);
                    AssertSingleRangeMessage(dataResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult(), 1780660801000000000UL);

                    Assert.Equal(HttpStatusCode.BadRequest,
                        client.GetAsync(baseUrl + "/v1/data?recordingId=" + Uri.EscapeDataString(recordingId) + "&startTime=2026-06-05T12:00:02Z&endTime=2026-06-05T12:00:01Z").GetAwaiter().GetResult().StatusCode);
                    Assert.Equal(HttpStatusCode.NotFound, client.GetAsync(baseUrl + "/not-found").GetAwaiter().GetResult().StatusCode);
                    Assert.Equal(HttpStatusCode.MethodNotAllowed, client.PostAsync(baseUrl + "/v1/manifest", new StringContent(string.Empty)).GetAwaiter().GetResult().StatusCode);
                    Assert.True(server.IsRunning);
                }

                Assert.False(RemoteMcapHttpServer.IsListening(baseUrl));

                using (var authServer = StartHttpServerWithRetry(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    McapPath = mcapPath,
                    SourceId = "remote-auth",
                    ManifestName = "Remote Auth Fixture",
                    RequiredBearerToken = "remote-secret"
                }))
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                {
                    Assert.Equal(HttpStatusCode.Unauthorized, client.GetAsync(authServer.BaseUrl + "/v1/manifest").GetAwaiter().GetResult().StatusCode);
                    var badData = new HttpRequestMessage(HttpMethod.Get, authServer.BaseUrl + "/v1/data?recordingId=remote-auth");
                    badData.Headers.TryAddWithoutValidation("Authorization", "Bearer wrong");
                    Assert.Equal(HttpStatusCode.Unauthorized, client.SendAsync(badData).GetAwaiter().GetResult().StatusCode);
                    Assert.Equal(HttpStatusCode.Unauthorized, client.SendAsync(new HttpRequestMessage(HttpMethod.Head, authServer.BaseUrl + "/v1/files/remote-auth.mcap")).GetAwaiter().GetResult().StatusCode);
                    var badFile = new HttpRequestMessage(HttpMethod.Get, authServer.BaseUrl + "/v1/files/remote-auth.mcap");
                    badFile.Headers.TryAddWithoutValidation("Authorization", "Bearer wrong");
                    Assert.Equal(HttpStatusCode.Unauthorized, client.SendAsync(badFile).GetAwaiter().GetResult().StatusCode);

                    var goodManifest = new HttpRequestMessage(HttpMethod.Get, authServer.BaseUrl + "/v1/manifest");
                    goodManifest.Headers.TryAddWithoutValidation("Authorization", "Bearer remote-secret");
                    var goodManifestResp = client.SendAsync(goodManifest).GetAwaiter().GetResult();
                    Assert.Equal(HttpStatusCode.OK, goodManifestResp.StatusCode);
                    var authRecId = ExtractRecordingId(ParseNoDateJson(goodManifestResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()));

                    var goodData = new HttpRequestMessage(HttpMethod.Get, authServer.BaseUrl + "/v1/data?recordingId=" + Uri.EscapeDataString(authRecId) + "&startTime=2026-06-05T12:00:01Z&endTime=2026-06-05T12:00:01Z");
                    goodData.Headers.TryAddWithoutValidation("Authorization", "Bearer remote-secret");
                    var goodDataResp = client.SendAsync(goodData).GetAwaiter().GetResult();
                    Assert.Equal(HttpStatusCode.OK, goodDataResp.StatusCode);
                    Assert.Equal("application/octet-stream", goodDataResp.Content.Headers.ContentType?.MediaType);

                    var goodFile = new HttpRequestMessage(HttpMethod.Head, authServer.BaseUrl + "/v1/files/remote-auth.mcap");
                    goodFile.Headers.TryAddWithoutValidation("Authorization", "Bearer remote-secret");
                    Assert.Equal(HttpStatusCode.OK, client.SendAsync(goodFile).GetAwaiter().GetResult().StatusCode);
                }

                using (var nsServer = StartHttpServerWithRetry(new RemoteMcapHttpOptions
                {
                    Host = "127.0.0.1",
                    McapPath = nsPath,
                    SourceId = "remote-ns",
                    ManifestName = "Remote Ns Fixture"
                }))
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                {
                    var nsRecId = ExtractRecordingId(ParseNoDateJson(client.GetStringAsync(nsServer.BaseUrl + "/v1/manifest").GetAwaiter().GetResult()));
                    var nsResp = client.GetAsync(nsServer.BaseUrl + "/v1/data?recordingId=" + Uri.EscapeDataString(nsRecId) + "&startTime=1970-01-01T00:00:00.00000002Z&endTime=1970-01-01T00:00:00.00000002Z").GetAwaiter().GetResult();
                    Assert.Equal(HttpStatusCode.OK, nsResp.StatusCode);
                    AssertSingleRangeMessage(nsResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult(), 20UL);
                }
            }
            finally
            {
                if (File.Exists(mcapPath)) File.Delete(mcapPath);
                if (File.Exists(nsPath)) File.Delete(nsPath);
            }
        }

        private static string CreateTimestampedMcapFixture(ulong t0, ulong t1, ulong t2)
        {
            var path = Path.Combine(Path.GetTempPath(), "remote-http-" + Guid.NewGuid().ToString("N") + ".mcap");
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var recorder = new McapRecorder(fs);
            recorder.AddChannel(1, "/remote/http", "json", "remote.Http", "jsonschema", "{\"type\":\"object\"}");
            recorder.WriteMessage(1, t0, Encoding.UTF8.GetBytes("{\"index\":0}"));
            recorder.WriteMessage(1, t1, Encoding.UTF8.GetBytes("{\"index\":1}"));
            recorder.WriteMessage(1, t2, Encoding.UTF8.GetBytes("{\"index\":2}"));
            recorder.Close();
            return path;
        }

        private static RemoteMcapHttpServer StartHttpServerWithRetry(RemoteMcapHttpOptions options)
        {
            Exception lastError = null;
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                options.Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                try { return RemoteMcapHttpServer.Start(options); }
                catch (Exception ex) when (ex is SocketException s && s.SocketErrorCode == SocketError.AddressAlreadyInUse
                    || ex is HttpListenerException h && (h.ErrorCode == 183 || h.ErrorCode == 10_048))
                { lastError = ex; }
            }
            throw new InvalidOperationException("Could not bind loopback HTTP server.", lastError);
        }

        private static JObject ParseNoDateJson(string json)
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            return JObject.Load(reader);
        }

        private static string ExtractRecordingId(JObject manifest)
        {
            var url = (string)manifest["sources"][0]["url"];
            foreach (var part in url.Substring(url.IndexOf('?') + 1).Split('&'))
            {
                if (part.StartsWith("recordingId=", StringComparison.Ordinal))
                    return Uri.UnescapeDataString(part.Substring("recordingId=".Length));
            }
            throw new InvalidOperationException("Manifest URL missing recordingId: " + url);
        }

        private static void AssertSingleRangeMessage(byte[] dataBytes, ulong expectedLogTime)
        {
            using var stream = new MemoryStream(dataBytes);
            using var loader = new McapDataLoader(stream, leaveOpen: true);
            var init = loader.Initialize();
            Assert.Single(init.Schemas);
            Assert.Single(init.Channels);
            var msg = Assert.Single(loader.CreateIterator(new McapDataLoaderQuery { MaxMessages = 0 }));
            Assert.Equal(expectedLogTime, msg.LogTime);
        }

        private static RemoteMcapRequest RequestRemoteRead(string sourceId = SourceId)
            => new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = sourceId };

        private static void WithRemotePrototypeFixture(byte[] bytes, Action<string> verify)
        {
            var path = Path.Combine(Path.GetTempPath(), "phase219-remote-read-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                File.WriteAllBytes(path, bytes);
                verify(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static byte[] BuildRemoteIndexedReadFixture()
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, leaveOpen: true))
            {
                recorder.AddChannel(2, "/remote/b", "json", "remote.B", "jsonschema", "{\"type\":\"object\"}");
                recorder.AddChannel(1, "/remote/a", "json", "remote.A", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                recorder.WriteMessage(2, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
                recorder.WriteMessage(1, 30, Encoding.UTF8.GetBytes("{\"a\":30}"));
                recorder.WriteMessage(2, 40, Encoding.UTF8.GetBytes("{\"b\":40}"));
            }

            return stream.ToArray();
        }

        private static byte[] BuildRemoteDirectReadFixture()
        {
            using var stream = new MemoryStream();
            using var writer = new McapWriter(stream, leaveOpen: true);
            writer.WriteMagic();
            writer.WriteHeader("", "phase219-remote-direct");
            writer.WriteSchema(1, "remote.Direct", "jsonschema", Encoding.UTF8.GetBytes("{}"));
            writer.WriteChannel(2, 1, "/remote/direct/b", "json", null);
            writer.WriteChannel(1, 1, "/remote/direct/a", "json", null);
            writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
            writer.WriteMessage(2, 1, 20, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
            writer.WriteMessage(1, 2, 30, 30, Encoding.UTF8.GetBytes("{\"a\":30}"));
            writer.WriteMessage(2, 2, 40, 40, Encoding.UTF8.GetBytes("{\"b\":40}"));
            writer.WriteFooter(0, 0, 0);
            writer.WriteMagic();
            return stream.ToArray();
        }
    }
}
