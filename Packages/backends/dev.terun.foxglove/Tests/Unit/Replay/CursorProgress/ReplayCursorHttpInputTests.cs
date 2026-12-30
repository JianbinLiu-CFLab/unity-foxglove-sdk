// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Tests.Replay;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed partial class ReplayCursorProgressEndpointTests
    {
        [Theory]
        [InlineData("{\"sec\":100.0,\"nsec\":7}")]
        [InlineData("{\"sec\":true,\"nsec\":7}")]
        [InlineData("{\"sec\":\"100\",\"nsec\":7}")]
        [InlineData("{\"sec\":100,\"nsec\":7.0}")]
        [InlineData("{\"nsec\":7}")]
        [InlineData("{\"sec\":100,\"nsec\":1000000000}")]
        [InlineData("{\"sec\":18446744073,\"nsec\":709551616}")]
        public async Task MalformedSplitTimeReturnsBadRequestWithoutAdmission(string time)
        {
            var path = WriteReplayProgressEndpointRecording();
            try
            {
                using var runtime = new FoxgloveRuntime();
                StartReplayProgressEndpointRuntime(runtime, path);
                using var endpoint = new UnityReplayCursorEndpoint();
                using var client = new HttpClient { Timeout = ProbeTimeout };
                var uri = StartReplayProgressEndpoint(endpoint, runtime);
                var body = JObject.Parse("{\"time\":" + time + "}");
                var response = await SendReplayProgressRequestAsync(client, uri, HttpMethod.Post, body);
                Assert.Equal(HttpStatusCode.BadRequest, response.Status);
                AssertReplayProgressEmpty(await ReadReplayProgressSceneAsync(client, uri));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
