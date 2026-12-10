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
    [Trait("Phase", "214")]
    [Trait("Domain", "Replay")]
    public sealed partial class ReplayCursorProgressEndpointTests
    {
        private const string CursorPath = "/v1/replay-cursor";
        private const string CursorToken = "phase214-replay-token";
        private const string AllowedOrigin = "https://app.foxglove.dev";
        private const long SeekSequence = 9_007_199_254_740_993L;
        private const ulong StartNs = 100_000_000_010UL;
        private const ulong SeekNs = 100_400_000_030UL;
        private const ulong EndNs = 100_900_000_070UL;
        private const long MicrosPerSecond = 1_000_000L;
        private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

        [Fact]
        public async Task AuthenticatedGetDistinguishesAdmissionFromReturnedSceneDispatch()
        {
            var path = WriteReplayProgressEndpointRecording();
            try
            {
                using var runtime = new FoxgloveRuntime();
                StartReplayProgressEndpointRuntime(runtime, path);
                long nowMicros = 0;
                using var endpoint = new UnityReplayCursorEndpoint(null, () => Volatile.Read(ref nowMicros), MicrosPerSecond);
                using var client = new HttpClient { Timeout = ProbeTimeout };
                using var releaseHandler = new ManualResetEventSlim();
                var handlerEntered = new TaskCompletionSource<ReplayBatchContext>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var handlerReleased = false;
                runtime.OnReplayBatchCompleted += batch =>
                {
                    handlerEntered.TrySetResult(batch);
                    handlerReleased = releaseHandler.Wait(ProbeTimeout);
                };

                var uri = StartReplayProgressEndpoint(endpoint, runtime);
                var deniedToken = await SendReplayProgressRequestAsync(
                    client, uri, HttpMethod.Get, null, token: "wrong-token");
                var deniedOrigin = await SendReplayProgressRequestAsync(
                    client, uri, HttpMethod.Get, null, origin: "https://example.invalid");
                Assert.Equal(HttpStatusCode.Unauthorized, deniedToken.Status);
                Assert.Equal(HttpStatusCode.Forbidden, deniedOrigin.Status);
                Assert.Null(JObject.Parse(deniedToken.Body)["sceneProgress"]);
                Assert.Null(JObject.Parse(deniedOrigin.Body)["sceneProgress"]);

                var initial = await ReadReplayProgressClockAsync(client, uri);
                Assert.True(initial.Value<bool>("available"));
                Assert.True(initial.Value<bool>("replayEnabled"));
                Assert.True(initial.Value<bool>("playbackEnabled"));
                AssertReplayProgressSplitTime(initial["time"], StartNs);
                AssertReplayProgressSplitTime(initial["startTime"], StartNs);
                AssertReplayProgressSplitTime(initial["endTime"], EndNs);
                var empty = Assert.IsType<JObject>(initial["sceneProgress"]);
                AssertReplayProgressEmpty(empty);
                var scope = Assert.IsType<string>(empty.Value<string>("scope"));
                Assert.NotEmpty(scope);

                var posted = await PostReplayProgressCursorAsync(client, uri, SeekSequence, SeekNs);
                Assert.Equal(HttpStatusCode.Accepted, posted.Status);
                Assert.Equal("{\"accepted\":true,\"message\":\"Cursor accepted.\"}", posted.Body);
                var admitted = await ReadReplayProgressSceneAsync(client, uri);
                Assert.Equal(scope, admitted.Value<string>("scope"));
                var receipt = Assert.IsType<JObject>(admitted["latestAccepted"]);
                var id = receipt.Value<string>("id");
                Assert.NotNull(id);
                Assert.Equal(JTokenType.String, receipt["id"].Type);
                Assert.Equal(JTokenType.String, receipt["sequence"].Type);
                Assert.Equal("9007199254740993", receipt.Value<string>("sequence"));
                AssertReplayProgressSplitTime(receipt["targetTime"], SeekNs);
                Assert.Equal(JTokenType.Null, admitted["lastDispatched"].Type);
                Assert.Equal(0d, admitted.Value<double>("pendingAgeMs"));

                var duplicate = await PostReplayProgressCursorAsync(client, uri, SeekSequence + 1, SeekNs, didSeek: false);
                Assert.Equal(HttpStatusCode.Conflict, duplicate.Status);
                Assert.Equal("{\"accepted\":false,\"message\":\"Duplicate cursor ignored.\"}", duplicate.Body);

                var tick = Task.Run(() =>
                {
                    runtime.Tick();
                    return runtime.GetExternalReplayCursorState().TimeNs;
                });
                try
                {
                    var batch = await handlerEntered.Task.WaitAsync(ProbeTimeout);
                    Assert.Equal(1, batch.MessageCount);
                    foreach (var elapsedMs in new[] { 499, 650, 5_100 })
                    {
                        Volatile.Write(ref nowMicros, elapsedMs * 1_000L);
                        var held = await ReadReplayProgressSceneAsync(client, uri);
                        Assert.Equal(scope, held.Value<string>("scope"));
                        Assert.Equal(id, held["latestAccepted"].Value<string>("id"));
                        Assert.Equal(JTokenType.Null, held["lastDispatched"].Type);
                        Assert.Equal(JTokenType.Null, held["issue"].Type);
                        Assert.Equal((double)elapsedMs, held.Value<double>("pendingAgeMs"));
                    }
                }
                finally
                {
                    Volatile.Write(ref nowMicros, 5_250_250L);
                    releaseHandler.Set();
                    await tick.WaitAsync(ProbeTimeout);
                }

                Assert.True(handlerReleased);
                Assert.Equal(SeekNs, await tick);
                foreach (var elapsedMs in new[] { 8_000, 9_000 })
                {
                    Volatile.Write(ref nowMicros, elapsedMs * 1_000L);
                    var completed = await ReadReplayProgressClockAsync(client, uri);
                    AssertReplayProgressSplitTime(completed["time"], SeekNs);
                    var finished = Assert.IsType<JObject>(completed["sceneProgress"]);
                    Assert.Equal(scope, finished.Value<string>("scope"));
                    var dispatched = Assert.IsType<JObject>(finished["lastDispatched"]);
                    Assert.Equal(id, dispatched.Value<string>("id"));
                    Assert.Equal("9007199254740993", dispatched.Value<string>("sequence"));
                    AssertReplayProgressSplitTime(dispatched["targetTime"], SeekNs);
                    Assert.Equal("snapshot", dispatched.Value<string>("path"));
                    Assert.Equal(1, dispatched.Value<int>("messageCount"));
                    Assert.Equal(5_250.25d, dispatched.Value<double>("dispatchLatencyMs"));
                    Assert.Equal(JTokenType.Null, finished["issue"].Type);
                    Assert.Equal(JTokenType.Null, finished["pendingAgeMs"].Type);
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task DispatchLatencyAndPendingAgeTrackTheirOwnReceipts()
        {
            const ulong emptyAdvanceNs = SeekNs + 100_000_000UL;
            var path = WriteReplayProgressEndpointRecording();
            try
            {
                using var runtime = new FoxgloveRuntime();
                StartReplayProgressEndpointRuntime(runtime, path);
                long nowMicros = 0;
                using var endpoint = new UnityReplayCursorEndpoint(null, () => Volatile.Read(ref nowMicros), MicrosPerSecond);
                using var client = new HttpClient { Timeout = ProbeTimeout };
                using var releaseHandler = new ManualResetEventSlim();
                var handlerEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var handlerReleased = false;
                var dispatchedBatches = 0;
                runtime.OnReplayBatchCompleted += _ =>
                {
                    ++dispatchedBatches;
                    handlerEntered.TrySetResult(true);
                    handlerReleased = releaseHandler.Wait(ProbeTimeout);
                };

                var uri = StartReplayProgressEndpoint(endpoint, runtime);
                Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                    client, uri, SeekSequence, SeekNs)).Status);
                var first = await ReadReplayProgressSceneAsync(client, uri);
                var firstId = first["latestAccepted"].Value<string>("id");
                var tick = Task.Run(() =>
                {
                    runtime.Tick();
                    return dispatchedBatches;
                });
                string secondId;
                try
                {
                    await handlerEntered.Task.WaitAsync(ProbeTimeout);
                    Volatile.Write(ref nowMicros, 100_000L);
                    Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                        client, uri, SeekSequence + 1, emptyAdvanceNs, didSeek: false)).Status);
                    var second = await ReadReplayProgressSceneAsync(client, uri);
                    secondId = second["latestAccepted"].Value<string>("id");
                    Assert.NotEqual(firstId, secondId);
                }
                finally
                {
                    Volatile.Write(ref nowMicros, 150_000L);
                    releaseHandler.Set();
                    await tick.WaitAsync(ProbeTimeout);
                }

                Assert.True(handlerReleased);
                Assert.Equal(1, await tick);
                Volatile.Write(ref nowMicros, 175_000L);
                var between = await ReadReplayProgressSceneAsync(client, uri);
                Assert.Equal(firstId, between["lastDispatched"].Value<string>("id"));
                Assert.Equal(150d, between["lastDispatched"].Value<double>("dispatchLatencyMs"));
                Assert.Equal(secondId, between["latestAccepted"].Value<string>("id"));
                Assert.Equal(75d, between.Value<double>("pendingAgeMs"));

                Volatile.Write(ref nowMicros, 225_000L);
                runtime.Tick();
                var finished = await ReadReplayProgressSceneAsync(client, uri);
                var dispatched = Assert.IsType<JObject>(finished["lastDispatched"]);
                Assert.Equal(secondId, dispatched.Value<string>("id"));
                AssertReplayProgressSplitTime(dispatched["targetTime"], emptyAdvanceNs);
                Assert.Equal("range", dispatched.Value<string>("path"));
                Assert.Equal(0, dispatched.Value<int>("messageCount"));
                Assert.Equal(125d, dispatched.Value<double>("dispatchLatencyMs"));
                Assert.Equal(JTokenType.Null, finished["pendingAgeMs"].Type);
                Assert.Equal(1, dispatchedBatches);
            }
            finally
            {
                File.Delete(path);
            }
        }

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

        [Fact]
        public async Task GetReportsQueryFailureForTheAcceptedReceiptAndKeepsThePreviousDispatch()
        {
            const ulong validTarget = ExternalReplayCursorProgressTests.ReplayStartNs;
            const ulong faultyTarget = ExternalReplayCursorProgressTests.CursorTargetNs;
            var path = ExternalReplayCursorProgressTests.WriteFaultingReplayCursorRecording();
            try
            {
                using var runtime = new FoxgloveRuntime();
                StartReplayProgressEndpointRuntime(runtime, path);
                long nowMicros = 0;
                using var endpoint = new UnityReplayCursorEndpoint(null, () => Volatile.Read(ref nowMicros), MicrosPerSecond);
                using var client = new HttpClient { Timeout = ProbeTimeout };
                var observedBatches = 0;
                runtime.OnReplayBatchCompleted += _ => ++observedBatches;
                var uri = StartReplayProgressEndpoint(endpoint, runtime);

                Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                    client, uri, SeekSequence, validTarget - 1UL)).Status);
                Volatile.Write(ref nowMicros, 50_250L);
                runtime.Tick();
                var baseline = await ReadReplayProgressSceneAsync(client, uri);
                var previousDispatch = Assert.IsType<JObject>(baseline["lastDispatched"]);
                var previousId = previousDispatch.Value<string>("id");
                AssertReplayProgressSplitTime(previousDispatch["targetTime"], validTarget);
                Assert.Equal(50.25d, previousDispatch.Value<double>("dispatchLatencyMs"));

                Volatile.Write(ref nowMicros, 100_000L);
                Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                    client, uri, SeekSequence + 1, faultyTarget)).Status);
                var pending = await ReadReplayProgressSceneAsync(client, uri);
                var failedId = pending["latestAccepted"].Value<string>("id");
                Assert.NotEqual(previousId, failedId);
                Assert.Equal(0d, pending.Value<double>("pendingAgeMs"));
                Assert.Equal(JTokenType.Null, pending["issue"].Type);

                Volatile.Write(ref nowMicros, 160_000L);
                var rejectedRead = Record.Exception(() => runtime.Tick());
                if (rejectedRead != null)
                    Assert.IsType<InvalidDataException>(rejectedRead);
                Assert.True(runtime.ReplayEnabled);
                Assert.Equal(1, observedBatches);

                foreach (var elapsedMs in new[] { 250, 500 })
                {
                    Volatile.Write(ref nowMicros, elapsedMs * 1_000L);
                    var failed = await ReadReplayProgressSceneAsync(client, uri);
                    Assert.Equal(baseline.Value<string>("scope"), failed.Value<string>("scope"));
                    Assert.Equal(failedId, failed["latestAccepted"].Value<string>("id"));
                    var issue = Assert.IsType<JObject>(failed["issue"]);
                    Assert.Equal(failedId, issue.Value<string>("id"));
                    Assert.Equal("queryFailed", issue.Value<string>("code"));
                    Assert.Equal(JTokenType.Null, failed["pendingAgeMs"].Type);
                    Assert.True(JToken.DeepEquals(previousDispatch, failed["lastDispatched"]));
                }

                Volatile.Write(ref nowMicros, 600_000L);
                Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                    client, uri, SeekSequence + 2, validTarget)).Status);
                var recovery = await ReadReplayProgressSceneAsync(client, uri);
                Assert.Equal(JTokenType.Null, recovery["issue"].Type);
                Assert.Equal(0d, recovery.Value<double>("pendingAgeMs"));
                var recoveredId = recovery["latestAccepted"].Value<string>("id");
                Assert.NotEqual(failedId, recoveredId);

                Volatile.Write(ref nowMicros, 700_000L);
                runtime.Tick();
                var finished = await ReadReplayProgressSceneAsync(client, uri);
                Assert.Equal(recoveredId, finished["lastDispatched"].Value<string>("id"));
                Assert.Equal(100d, finished["lastDispatched"].Value<double>("dispatchLatencyMs"));
                Assert.Equal(JTokenType.Null, finished["pendingAgeMs"].Type);
                Assert.Equal(2, observedBatches);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static void StartReplayProgressEndpointRuntime(FoxgloveRuntime runtime, string path)
        {
            runtime.Start("phase214-endpoint", port: 0);
            LoadReplayProgressEndpointRecording(runtime, path);
            runtime.SetExternalReplayCursorEnabled(true);
        }

        private static void LoadReplayProgressEndpointRecording(FoxgloveRuntime runtime, string path)
        {
            runtime.EnableReplay(path, SchemaIdentityMode.Off);
            Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
        }

        private static string WriteReplayProgressEndpointRecording()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Scripts", "architecture")))
                root = root.Parent;

            Assert.NotNull(root);
            var directory = Directory.CreateDirectory(Path.Combine(root.FullName, "build", "phase214", "endpoint-tests"));
            var path = Path.Combine(directory.FullName, Guid.NewGuid().ToString("N") + ".mcap");
            using var stream = File.Create(path);
            using var recorder = new McapRecorder(stream);
            recorder.AddChannel(1, "/phase214/endpoint", "json", "", "", "");
            recorder.WriteMessage(1, StartNs, Encoding.UTF8.GetBytes("{\"sample\":1}"));
            recorder.WriteMessage(1, EndNs, Encoding.UTF8.GetBytes("{\"sample\":2}"));
            recorder.Close();
            return path;
        }

        private static Uri StartReplayProgressEndpoint(
            UnityReplayCursorEndpoint endpoint,
            FoxgloveRuntime runtime,
            Func<ReplayCursorState> provider = null)
        {
            var attempts = 5;
            while (true)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();

                try
                {
                    endpoint.Start(
                        new UnityReplayCursorEndpointOptions(true, "127.0.0.1", port, CursorPath, CursorToken, 2048),
                        request =>
                        {
                            var result = runtime.TryEnqueueExternalReplayCursor(request, out var message);
                            return new UnityReplayCursorEndpointQueueResult(
                                result == ExternalReplayCursorEnqueueResult.Accepted
                                || result == ExternalReplayCursorEnqueueResult.Duplicate,
                                message);
                        },
                        () => provider == null ? runtime.GetExternalReplayCursorState() : provider());
                    return new Uri($"http://127.0.0.1:{port}{CursorPath}");
                }
                catch (HttpListenerException) when (--attempts > 0)
                {
                }
            }
        }

        private static async Task<JObject> ReadReplayProgressClockAsync(HttpClient client, Uri uri)
        {
            var response = await SendReplayProgressRequestAsync(client, uri, HttpMethod.Get, null);
            Assert.Equal(HttpStatusCode.OK, response.Status);
            return JObject.Parse(response.Body);
        }

        private static Task<(HttpStatusCode Status, string Body)> PostReplayProgressCursorAsync(
            HttpClient client, Uri uri, long sequence, ulong timeNs, bool didSeek = true)
        {
            var body = new JObject
            {
                ["source"] = "phase214-endpoint",
                ["sequence"] = sequence,
                ["mode"] = didSeek ? "seek" : "advance",
                ["didSeek"] = didSeek,
                ["time"] = new JObject
                {
                    ["sec"] = timeNs / 1_000_000_000UL,
                    ["nsec"] = timeNs % 1_000_000_000UL
                }
            };
            return SendReplayProgressRequestAsync(client, uri, HttpMethod.Post, body);
        }

        private static async Task<(HttpStatusCode Status, string Body)> SendReplayProgressRequestAsync(
            HttpClient client,
            Uri uri,
            HttpMethod method,
            JObject body,
            string token = CursorToken,
            string origin = AllowedOrigin)
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TryAddWithoutValidation("Origin", origin);
            if (body != null)
                request.Content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        private static async Task<JObject> ReadReplayProgressSceneAsync(HttpClient client, Uri uri)
            => Assert.IsType<JObject>((await ReadReplayProgressClockAsync(client, uri))["sceneProgress"]);

        private static void AssertReplayProgressSplitTime(JToken token, ulong timeNs)
        {
            var split = Assert.IsType<JObject>(token);
            Assert.Equal(timeNs / 1_000_000_000UL, split.Value<ulong>("sec"));
            Assert.Equal(timeNs % 1_000_000_000UL, split.Value<ulong>("nsec"));
        }

        private static void AssertReplayProgressEmpty(JObject scene)
        {
            Assert.Equal(JTokenType.Null, scene["latestAccepted"].Type);
            Assert.Equal(JTokenType.Null, scene["lastDispatched"].Type);
            Assert.Equal(JTokenType.Null, scene["issue"].Type);
            Assert.Equal(JTokenType.Null, scene["pendingAgeMs"].Type);
        }
    }
}
