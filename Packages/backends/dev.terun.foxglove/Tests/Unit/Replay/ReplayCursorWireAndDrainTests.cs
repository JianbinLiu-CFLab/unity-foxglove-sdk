// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed class ReplayCursorWireAndDrainTests
    {
        [Theory]
        [InlineData("{\"sec\":1.9,\"nsec\":7}")]
        [InlineData("{\"sec\":true,\"nsec\":7}")]
        [InlineData("{\"sec\":\"123\",\"nsec\":7}")]
        [InlineData("{\"sec\":1e3,\"nsec\":7}")]
        [InlineData("{\"sec\":-0.4,\"nsec\":7}")]
        [InlineData("{\"sec\":1,\"nsec\":7.0}")]
        [InlineData("{\"sec\":1,\"nsec\":false}")]
        [InlineData("{\"sec\":1,\"nsec\":\"7\"}")]
        [InlineData("{\"nsec\":7}")]
        [InlineData("{\"sec\":0}")]
        [InlineData("{\"sec\":-1,\"nsec\":0}")]
        [InlineData("{\"sec\":0,\"nsec\":1000000000}")]
        [InlineData("{\"sec\":18446744073,\"nsec\":709551616}")]
        public void SplitCursorTimeRequiresInRangeIntegerTokens(string time)
        {
            Assert.False(ReplayCursorRequest.TryParseJson(
                "{\"time\":" + time + "}", out _, out var error));
            Assert.NotEmpty(error);
        }

        [Theory]
        [InlineData(0L, 0, 0UL)]
        [InlineData(18446744073L, 709551615, ulong.MaxValue)]
        public void SplitCursorTimePreservesExactNanoseconds(long sec, int nsec, ulong expected)
        {
            var json = FormattableString.Invariant(
                $"{{\"time\":{{\"sec\":{sec},\"nsec\":{nsec}}},\"sequence\":\"42\",\"didSeek\":false}}");
            Assert.True(ReplayCursorRequest.TryParseJson(json, out var request, out var error), error);
            Assert.Equal(expected, request.TimeNs);
            Assert.Equal(42, request.Sequence);
            Assert.False(request.DidSeek);
        }

        [Fact]
        public void CursorParserDoesNotClassifyInternalNullReferenceAsInvalidInput()
        {
            var failure = new NullReferenceException("Document reader failed.");
            Assert.Same(failure, Assert.Throws<NullReferenceException>(() =>
                ReplayCursorRequest.TryParseJson("{}", _ => throw failure, out _, out _)));
            Assert.False(ReplayCursorRequest.TryParseJson("{\"time\":[]}", out _, out _));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SnapshotDrainSelectsTheCurrentPendingRequestAfterWaitingForLease(bool revoke)
        {
            var controller = new ExternalReplayCursorController { Enabled = true };
            var lease = new ReplayCursorGenerationLease();
            var original = ReplayCursorRequest.CreateForTests(10UL, "old", 1, false).WithGenerationLease(lease);
            var replacement = ReplayCursorRequest.CreateForTests(20UL, "new", 2, false)
                .WithGenerationLease(revoke ? new ReplayCursorGenerationLease() : lease);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(original, true, 0UL, 100UL, out _));

            ReplayCursorRequest drained = default;
            var succeeded = false;
            var drain = new Thread(() => succeeded = controller.TryDrainLatest(out drained)) { IsBackground = true };
            Assert.True(lease.TryExecuteIfActive(() =>
            {
                drain.Start();
                Assert.True(SpinWait.SpinUntil(() =>
                    (drain.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)));
                controller.Enabled = false;
                if (revoke)
                    lease.Revoke();
                controller.Enabled = true;
                Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                    controller.TryEnqueue(replacement, true, 0UL, 100UL, out _));
            }));

            Assert.True(drain.Join(TimeSpan.FromSeconds(5)));
            Assert.True(succeeded);
            Assert.Equal(replacement.TimeNs, drained.TimeNs);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Duplicate,
                controller.TryEnqueue(replacement, true, 0UL, 100UL, out _));
            Assert.False(controller.TryDrainLatest(out _));
        }

        [Fact]
        public async Task IdleSnapshotDrainReturnsWhileAnAppliedCallbackOwnsTheGate()
        {
            var controller = new ExternalReplayCursorController { Enabled = true };
            var request = ReplayCursorRequest.CreateForTests(100UL, "cursor", 1);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));

            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            var applying = Task.Factory.StartNew(() => controller.TryDrainLatest(_ =>
            {
                entered.SetResult(true);
                release.Wait(TimeSpan.FromSeconds(10));
            }), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var timeout = TimeSpan.FromSeconds(5);
            try
            {
                await entered.Task.WaitAsync(timeout);
                var idle = Task.Run(() => controller.TryDrainLatest(out _));
                Assert.False(await idle.WaitAsync(timeout));
            }
            finally
            {
                release.Set();
                await applying.WaitAsync(timeout);
            }
        }

        [Fact]
        public void SnapshotDrainKeepsLeaseLessDuplicateDetectionUntilDisabled()
        {
            var controller = new ExternalReplayCursorController { Enabled = true };
            var request = ReplayCursorRequest.CreateForTests(123UL, "local", 1, false);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));
            Assert.True(controller.TryDrainLatest(out var drained));
            Assert.Equal(request.TimeNs, drained.TimeNs);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Duplicate,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));
            controller.Enabled = false;
            Assert.False(controller.TryDrainLatest(out _));
            controller.Enabled = true;
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(request, true, 0UL, 200UL, out _));
        }

        /// <summary>Replay cursor request parsing, controller gating/clamping/coalescing, and endpoint defaults enforce contract invariants.</summary>
        [Fact]
        public void CursorRequestControllerAndEndpointDefaultContractsHold()
        {
            Assert.True(ReplayCursorRequest.TryParseJson(
                "{\"source\":\"foxglove-unity-cursor-bridge\",\"sequence\":7,\"mode\":\"seek\",\"didSeek\":true,\"time\":{\"sec\":12,\"nsec\":345}}",
                out var seekReq, out _));
            Assert.Equal(12_000_000_345UL, seekReq.TimeNs);
            Assert.Equal(7, seekReq.Sequence);
            Assert.True(seekReq.DidSeek);

            Assert.True(ReplayCursorRequest.TryParseJson(
                "{\"source\":\"foxglove-unity-cursor-bridge\",\"sequence\":8,\"mode\":\"advance\",\"didSeek\":false,\"time\":{\"sec\":13,\"nsec\":0}}",
                out var advReq, out _));
            Assert.False(advReq.DidSeek);
            Assert.Equal("advance", advReq.Mode);

            Assert.False(ReplayCursorRequest.TryParseJson("{\"timeNs\":123}", out _, out _));

            var controller = new ExternalReplayCursorController();
            var request = ReplayCursorRequest.CreateForTests(20_000_000_000UL, "test", 1, didSeek: false);
            Assert.Equal(ExternalReplayCursorEnqueueResult.Disabled,
                controller.TryEnqueue(request, replayEnabled: false, startNs: 0, endNs: 30_000_000_000UL, out _));
            controller.Enabled = true;
            Assert.Equal(ExternalReplayCursorEnqueueResult.ReplayUnavailable,
                controller.TryEnqueue(request, replayEnabled: false, startNs: 0, endNs: 30_000_000_000UL, out _));
            Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                controller.TryEnqueue(ReplayCursorRequest.CreateForTests(40_000_000_000UL, "test", 2), true, 10_000_000_000UL, 30_000_000_000UL, out _));
            Assert.True(controller.TryDrainLatest(out var clamped));
            Assert.Equal(30_000_000_000UL, clamped.TimeNs);
            controller.TryEnqueue(ReplayCursorRequest.CreateForTests(21_000_000_000UL, "test", 3), true, 10_000_000_000UL, 30_000_000_000UL, out _);
            controller.TryEnqueue(ReplayCursorRequest.CreateForTests(22_000_000_000UL, "test", 4), true, 10_000_000_000UL, 30_000_000_000UL, out _);
            Assert.True(controller.TryDrainLatest(out var latest));
            Assert.Equal(22_000_000_000UL, latest.TimeNs);
            Assert.False(controller.TryDrainLatest(out _));

            Assert.False(UnityReplayCursorEndpointOptions.Default.Enabled);
            Assert.Equal("127.0.0.1", UnityReplayCursorEndpointOptions.Default.Host);
            Assert.Equal(8892, UnityReplayCursorEndpointOptions.Default.Port);
            Assert.True(UnityReplayCursorEndpointOptions.Default.MaxBodyBytes <= 2048);
            Assert.False(UnityReplayCursorEndpointOptions.Default.IsLoopbackAllowedHost("0.0.0.0"));
        }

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
