// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Remote MCAP origin policy key and live refresh behavior tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class RemoteMcapOriginPolicyTests
    {
        [Fact]
                public void RemoteMcapHttpOptions_BuildAllowedOriginsPolicyKey_DetectsOriginPolicyChanges()
                {
                    var hostedOnly = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, null);
                    var none = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(false, null);
                    var withCustom = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, new[] { "https://a.example", "https://b.example" });
                    var reordered = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, new[] { " https://B.example ", "https://a.example" });
                    var removed = RemoteMcapHttpOptions.BuildAllowedOriginsPolicyKey(true, new[] { "https://a.example" });

                    Assert.NotEqual(hostedOnly, none);
                    Assert.NotEqual(hostedOnly, withCustom);
                    Assert.Equal(withCustom, reordered, StringComparer.OrdinalIgnoreCase);
                    Assert.NotEqual(withCustom, removed);
                }

#if MANAGER_PRODUCTION_BOUNDARY
        [Fact]
                public async Task RemoteMcapManager_RefreshAppliesOriginPolicyChangesToLiveHttpServer()
                {
                    var path = Path.Combine(Path.GetTempPath(), "u2f-sec-mgr-origin-" + Guid.NewGuid().ToString("N") + ".mcap");
                    var manager = new Unity.FoxgloveSDK.Components.FoxgloveManager();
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
                        manager.SetTimeForTest(10d);
                        manager.ConfigureRemoteForTest(path, port);
                        manager.ConfigureRemoteOriginsForTest(true, "https://custom.example");
                        manager.StartRemoteForTest();
                        Assert.True(manager.RemoteRunningForTest);

                        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
                        {
                            BaseAddress = new Uri(manager.RemoteOptionsForTest.BaseUrl),
                            Timeout = TimeSpan.FromSeconds(10)
                        };
                        var route = manager.RemoteOptionsForTest.DirectFileRoute;

                        using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                        {
                            req.Headers.Add("Origin", "https://app.foxglove.dev");
                            using var resp = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                            Assert.Equal("https://app.foxglove.dev", resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
                        }
                        using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                        {
                            req.Headers.Add("Origin", "https://custom.example");
                            using var resp = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                        }

                        manager.SetTimeForTest(12d);
                        manager.ConfigureRemoteOriginsForTest(false);
                        manager.RefreshRemoteForTest();
                        Assert.True(manager.RemoteRunningForTest);

                        using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                        {
                            req.Headers.Add("Origin", "https://app.foxglove.dev");
                            using var resp = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                            Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
                        }
                        using (var req = new HttpRequestMessage(HttpMethod.Get, route))
                        {
                            req.Headers.Add("Origin", "https://custom.example");
                            using var resp = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                        }
                        using (var localResp = await client.GetAsync(route))
                        {
                            Assert.Equal(HttpStatusCode.OK, localResp.StatusCode);
                        }
                    }
                    finally
                    {
                        manager.StopSidecarsForTest();
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }
#endif

        private static int GetFreeLoopbackPort()
                {
                    using var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    return ((IPEndPoint)listener.LocalEndpoint).Port;
                }
    }
}
