// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: UnityReplayCursorEndpoint CORS normalization, body-limit enforcement, and status code tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayCursorCorsTests
    {
        private static readonly HttpClient SharedLoopbackClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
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
    }
}
