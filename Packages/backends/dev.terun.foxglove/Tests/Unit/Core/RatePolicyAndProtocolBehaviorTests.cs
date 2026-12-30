// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Runtime behavior tests covering publisher rate policy passthrough modes, StatusMessage id serialization, replay cursor CORS and body-limit handling, and MCAP DataLoader null-query backfill.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class RatePolicyAndProtocolBehaviorTests
    {
        private static readonly HttpClient SharedLoopbackClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(5)
        };

        [Fact]
        public void PublisherRatePolicyCoversAllModesAndNonPositivePassthrough()
        {
            Assert.Equal(5f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 30f, 5f, hasManager: true));
            Assert.Equal(30f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 30f, 5f, hasManager: true));
            Assert.Equal(5f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 30f, 5f, hasManager: false));
            Assert.Equal(0f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 30f, 0f, hasManager: true));
            Assert.Equal(0f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 0f, 5f, hasManager: true));

            var terunAttr = new TerunAttribute("/sensor");
            Assert.Equal(-1f, terunAttr.Hz);
        }

        [Fact]
        public void StatusMessageShouldSerializeIdOnlyWhenNonEmpty()
        {
            var nullId = new StatusMessage { Level = FoxgloveStatusLevel.Info, Message = "ready", Id = null };
            Assert.False(nullId.ShouldSerializeId());
            Assert.Null(JObject.Parse(JsonConvert.SerializeObject(nullId))["id"]);

            var emptyId = new StatusMessage { Level = FoxgloveStatusLevel.Warning, Message = "warn", Id = string.Empty };
            Assert.False(emptyId.ShouldSerializeId());
            Assert.Null(JObject.Parse(JsonConvert.SerializeObject(emptyId))["id"]);

            var namedId = new StatusMessage { Level = FoxgloveStatusLevel.Error, Message = "boom", Id = "status-1" };
            Assert.True(namedId.ShouldSerializeId());
            Assert.Equal("status-1", JObject.Parse(JsonConvert.SerializeObject(namedId)).Value<string>("id"));
        }

        [Fact]
        public async Task ReplayCursorEndpointNormalizesCorsOriginsEnforcesLimitsAndReturnsCachedStatuses()
        {
            using var endpoint = new UnityReplayCursorEndpoint();
            var port = StartLoopbackCursorEndpoint(
                endpoint,
                "/cursor-contract",
                "cursor-token",
                maxBodyBytes: 256,
                new[] { "https://app.foxglove.dev" },
                req => req.Sequence == 2
                    ? new UnityReplayCursorEndpointQueueResult(true, "Duplicate cursor ignored.")
                    : new UnityReplayCursorEndpointQueueResult(true, "Cursor accepted."));

            var url = $"http://127.0.0.1:{port}/cursor-contract";
            const string acceptedPayload = "{\"source\":\"p3b\",\"sequence\":1,\"mode\":\"seek\",\"time\":{\"sec\":1,\"nsec\":0}}";
            const string duplicatePayload = "{\"source\":\"p3b\",\"sequence\":2,\"mode\":\"seek\",\"time\":{\"sec\":1,\"nsec\":0}}";

            using (var req = BuildCursorPost(url, "cursor-token", acceptedPayload, "  HTTPS://APP.FOXGLOVE.DEV///  "))
            using (var resp = await SharedLoopbackClient.SendAsync(req))
            {
                Assert.Equal(HttpStatusCode.Accepted, resp.StatusCode);
                Assert.Equal("{\"accepted\":true,\"message\":\"Cursor accepted.\"}", await resp.Content.ReadAsStringAsync());
                Assert.True(resp.Headers.TryGetValues("Access-Control-Allow-Origin", out var corsValues));
                Assert.Equal("https://app.foxglove.dev", corsValues.Single(), ignoreCase: true);
            }

            using (var req = BuildCursorPost(url, "cursor-token", duplicatePayload, "https://app.foxglove.dev"))
            using (var resp = await SharedLoopbackClient.SendAsync(req))
            {
                Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
                Assert.Equal("{\"accepted\":false,\"message\":\"Duplicate cursor ignored.\"}", await resp.Content.ReadAsStringAsync());
            }

            using (var req = BuildCursorPost(url, "cursor-token", acceptedPayload, "https://evil.example"))
            using (var resp = await SharedLoopbackClient.SendAsync(req))
            {
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
            }

            var oversized = "{\"source\":\"p3b\",\"sequence\":3,\"mode\":\"seek\",\"time\":{\"sec\":1,\"nsec\":0},\"pad\":\"" + new string('x', 300) + "\"}";
            using (var req = BuildCursorPost(url, "cursor-token", oversized, origin: null))
            using (var resp = await SharedLoopbackClient.SendAsync(req))
            {
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resp.StatusCode);
            }

            using (var req = BuildChunkedCursorPost(url, "cursor-token", oversized))
            using (var resp = await SharedLoopbackClient.SendAsync(req))
            {
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resp.StatusCode);
            }
        }

        [Fact]
        public void McapDataLoaderBackfillAcceptsNullQueryAndEmptyFiltersReturnLatest()
        {
            using var stream = BuildIndexedTwoChannelMcap();
            using var loader = new McapDataLoader(stream, leaveOpen: true);

            var init = loader.Initialize();
            Assert.Equal(2, init.Channels.Count);
            Assert.Equal(new[] { "/alpha", "/beta" }, init.Channels.Select(c => c.Topic).OrderBy(t => t, StringComparer.Ordinal).ToArray());

            var nullQueryBackfill = loader.GetBackfill(null);
            Assert.Equal(2, nullQueryBackfill.Count);
            Assert.Equal(new ulong[] { 15, 25 }, nullQueryBackfill.Select(m => m.LogTime).OrderBy(t => t).ToArray());

            var emptyFilterBackfill = loader.GetBackfill(new McapDataLoaderBackfillQuery
            {
                TimeNs = 100,
                ChannelIds = new List<ushort>(),
                Topics = new List<string>()
            });
            Assert.Equal(2, emptyFilterBackfill.Count);
            Assert.Equal(new ulong[] { 15, 25 }, emptyFilterBackfill.Select(m => m.LogTime).OrderBy(t => t).ToArray());
        }

        private static HttpRequestMessage BuildCursorPost(string url, string token, string json, string origin)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            req.Headers.Add("Authorization", "Bearer " + token);
            if (!string.IsNullOrEmpty(origin))
                req.Headers.TryAddWithoutValidation("Origin", origin);
            return req;
        }

        private static HttpRequestMessage BuildChunkedCursorPost(string url, string token, string json)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(json)))
            };
            req.Headers.TransferEncodingChunked = true;
            req.Headers.Add("Authorization", "Bearer " + token);
            req.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
            return req;
        }

        private static int StartLoopbackCursorEndpoint(
            UnityReplayCursorEndpoint endpoint,
            string path,
            string bearerToken,
            int maxBodyBytes,
            IReadOnlyList<string> allowedOrigins,
            Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult> queue)
        {
            Exception lastError = null;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var port = ProbeFreeLoopbackPort();
                try
                {
                    endpoint.Start(
                        new UnityReplayCursorEndpointOptions(true, "127.0.0.1", port, path, bearerToken, maxBodyBytes, allowedOrigins),
                        queue);
                    return port;
                }
                catch (Exception error) when (error is HttpListenerException || (error is SocketException se && se.SocketErrorCode == SocketError.AddressAlreadyInUse))
                {
                    lastError = error;
                }
            }

            throw new InvalidOperationException("Failed to bind loopback cursor endpoint.", lastError);
        }

        private static int ProbeFreeLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        private static MemoryStream BuildIndexedTwoChannelMcap()
        {
            var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader(string.Empty, "p3b");
                writer.WriteChannel(1, 0, "/alpha", "json", new Dictionary<string, string>());
                writer.WriteChannel(2, 0, "/beta", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("{\"v\":1}"));
                writer.WriteMessage(1, 2, 15, 15, Encoding.UTF8.GetBytes("{\"v\":2}"));
                writer.WriteMessage(2, 1, 20, 20, Encoding.UTF8.GetBytes("{\"v\":3}"));
                writer.WriteMessage(2, 2, 25, 25, Encoding.UTF8.GetBytes("{\"v\":4}"));
                writer.WriteDataEnd();
                var summary = new McapFileSummary
                {
                    Statistics = new McapStatistics
                    {
                        MessageCount = 4,
                        ChannelCount = 2,
                        MessageStartTime = 10,
                        MessageEndTime = 25,
                        ChannelMessageCounts = new Dictionary<ushort, ulong> { [1] = 2, [2] = 2 }
                    }
                };
                summary.Channels.Add(new McapChannel { Id = 1, Topic = "/alpha", MessageEncoding = "json" });
                summary.Channels.Add(new McapChannel { Id = 2, Topic = "/beta", MessageEncoding = "json" });
                McapSummarySerializer.WriteSummaryAndFooter(writer, summary, true, true);
                writer.WriteMagic();
                writer.Flush();
            }

            stream.Position = 0;
            return stream;
        }
    }
}
