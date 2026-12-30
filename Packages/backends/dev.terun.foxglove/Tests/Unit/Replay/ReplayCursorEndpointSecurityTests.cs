// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay cursor HTTP endpoint loopback, CORS preflight, and bearer token authentication tests.

using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayCursorEndpointSecurityTests
    {
        /// <summary>UnityReplayCursorEndpoint accepts loopback POST/GET, allows CORS preflight without auth, and gates mutations with bearer auth.</summary>
                [Fact]
                public void CursorEndpointEnforcesLoopbackCorsPreflightAndBearerTokenAuth()
                {
                    ReplayCursorRequest received = default;
                    using (var openEndpoint = StartLoopbackEndpoint(string.Empty, req =>
                    {
                        received = req;
                        return new UnityReplayCursorEndpointQueueResult(true, "accepted");
                    }, out var port))
                    {
                        var status = SendCursorPost($"http://127.0.0.1:{port}/v1/replay-cursor",
                            "{\"source\":\"test\",\"sequence\":3,\"mode\":\"seek\",\"time\":{\"sec\":22,\"nsec\":33}}", string.Empty, out var body);
                        Assert.Equal(HttpStatusCode.Accepted, status);
                        Assert.Contains("\"accepted\":true", body, StringComparison.Ordinal);
                        Assert.Equal(22_000_000_033UL, received.TimeNs);

                        Assert.Equal(HttpStatusCode.NoContent, SendCursorPreflight($"http://127.0.0.1:{port}/v1/replay-cursor", out var origin));
                        Assert.Equal("https://app.foxglove.dev", origin);

                        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                        var state = client.GetStringAsync($"http://127.0.0.1:{port}/v1/replay-cursor").GetAwaiter().GetResult();
                        Assert.Contains("\"available\":", state, StringComparison.Ordinal);
                        Assert.Contains("\"sec\":", state, StringComparison.Ordinal);
                        Assert.Contains("\"nsec\":", state, StringComparison.Ordinal);
                    }

                    var acceptedCount = 0;
                    using (var authEndpoint = StartLoopbackEndpoint("cursor-secret", req =>
                    {
                        acceptedCount++;
                        received = req;
                        return new UnityReplayCursorEndpointQueueResult(true, "accepted");
                    }, out var port))
                    {
                        const string payload = "{\"source\":\"test\",\"sequence\":4,\"mode\":\"seek\",\"time\":{\"sec\":23,\"nsec\":44}}";
                        Assert.Equal(HttpStatusCode.Unauthorized, SendCursorPost($"http://127.0.0.1:{port}/v1/replay-cursor", payload, string.Empty, out _));
                        Assert.Equal(HttpStatusCode.Unauthorized, SendCursorPost($"http://127.0.0.1:{port}/v1/replay-cursor", payload, "wrong", out _));
                        Assert.Equal(0, acceptedCount);
                        Assert.Equal(HttpStatusCode.NoContent, SendCursorPreflight($"http://127.0.0.1:{port}/v1/replay-cursor", out var origin));
                        Assert.Equal("https://app.foxglove.dev", origin);
                        Assert.Equal(0, acceptedCount);

                        Assert.Equal(HttpStatusCode.Accepted, SendCursorPost($"http://127.0.0.1:{port}/v1/replay-cursor", payload, "cursor-secret", out var okBody));
                        Assert.Contains("\"accepted\":true", okBody, StringComparison.Ordinal);
                        Assert.Equal(1, acceptedCount);
                        Assert.Equal(23_000_000_044UL, received.TimeNs);
                    }
                }

        private static UnityReplayCursorEndpoint StartLoopbackEndpoint(
                    string token,
                    Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult> queue,
                    out int port)
                {
                    for (var attempt = 0; attempt < 5; attempt++)
                    {
                        var listener = new TcpListener(IPAddress.Loopback, 0);
                        listener.Start();
                        port = ((IPEndPoint)listener.LocalEndpoint).Port;
                        listener.Stop();
                        var endpoint = new UnityReplayCursorEndpoint();
                        try
                        {
                            endpoint.Start(new UnityReplayCursorEndpointOptions(true, "127.0.0.1", port, "/v1/replay-cursor", token, UnityReplayCursorEndpointOptions.Default.MaxBodyBytes), queue);
                            return endpoint;
                        }
                        catch (Exception ex) when (ex is SocketException s && s.SocketErrorCode == SocketError.AddressAlreadyInUse
                            || ex is HttpListenerException h && (h.ErrorCode == 183 || h.ErrorCode == 10_048))
                        {
                            endpoint.Dispose();
                        }
                    }
                    throw new InvalidOperationException("Could not bind cursor endpoint loopback port.");
                }

        private static HttpStatusCode SendCursorPost(string url, string json, string token, out string body)
                {
                    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                    using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                    if (!string.IsNullOrEmpty(token))
                        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                    using var resp = client.SendAsync(req).GetAwaiter().GetResult();
                    body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    return resp.StatusCode;
                }

        private static HttpStatusCode SendCursorPreflight(string url, out string allowOrigin)
                {
                    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                    using var req = new HttpRequestMessage(HttpMethod.Options, url);
                    req.Headers.TryAddWithoutValidation("Origin", "https://app.foxglove.dev");
                    req.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
                    req.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "Authorization, Content-Type");
                    using var resp = client.SendAsync(req).GetAwaiter().GetResult();
                    allowOrigin = resp.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) ? string.Join(",", values) : string.Empty;
                    return resp.StatusCode;
                }
    }
}
