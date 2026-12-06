// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed partial class ReplayCursorProgressEndpointTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task LateDispatchCannotPublishIntoReloadedReplayOrRestartedEndpoint(bool restartListener)
        {
            var path = WriteReplayProgressEndpointRecording();
            try
            {
                using var runtime = new FoxgloveRuntime();
                StartReplayProgressEndpointRuntime(runtime, path);
                using var endpoint = new UnityReplayCursorEndpoint();
                using var client = new HttpClient { Timeout = ProbeTimeout };
                using var releaseHandler = new ManualResetEventSlim();
                var handlerEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var handlerReleased = false;
                runtime.OnReplayBatchCompleted += _ =>
                {
                    handlerEntered.TrySetResult(true);
                    handlerReleased = releaseHandler.Wait(ProbeTimeout);
                };

                var uri = StartReplayProgressEndpoint(endpoint, runtime);
                Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                    client, uri, SeekSequence, SeekNs)).Status);
                var retired = await ReadReplayProgressSceneAsync(client, uri);
                var retiredScope = Assert.IsType<string>(retired.Value<string>("scope"));
                Assert.IsType<JObject>(retired["latestAccepted"]);
                var oldTick = Task.Run(() =>
                {
                    runtime.Tick();
                    return runtime.GetExternalReplayCursorState().Available;
                });
                string newScope;
                try
                {
                    await handlerEntered.Task.WaitAsync(ProbeTimeout);
                    if (restartListener)
                        uri = StartReplayProgressEndpoint(endpoint, runtime);
                    else
                        LoadReplayProgressEndpointRecording(runtime, path);

                    var replacement = await ReadReplayProgressSceneAsync(client, uri);
                    newScope = Assert.IsType<string>(replacement.Value<string>("scope"));
                    Assert.NotEqual(retiredScope, newScope);
                    AssertReplayProgressEmpty(replacement);
                }
                finally
                {
                    releaseHandler.Set();
                    await oldTick.WaitAsync(ProbeTimeout);
                }

                Assert.True(handlerReleased);
                Assert.True(await oldTick);
                var afterOldDispatch = await ReadReplayProgressSceneAsync(client, uri);
                Assert.Equal(newScope, afterOldDispatch.Value<string>("scope"));
                AssertReplayProgressEmpty(afterOldDispatch);
                Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                    client, uri, SeekSequence, SeekNs, didSeek: false)).Status);
                runtime.Tick();

                var fresh = await ReadReplayProgressSceneAsync(client, uri);
                Assert.Equal(newScope, fresh.Value<string>("scope"));
                var receipt = Assert.IsType<JObject>(fresh["latestAccepted"]);
                var dispatched = Assert.IsType<JObject>(fresh["lastDispatched"]);
                Assert.NotNull(receipt.Value<string>("id"));
                Assert.Equal(receipt.Value<string>("id"), dispatched.Value<string>("id"));
                Assert.Equal("9007199254740993", dispatched.Value<string>("sequence"));
                AssertReplayProgressSplitTime(dispatched["targetTime"], SeekNs);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task GetReturnsNullProgressWhenReplayScopeChangesAcrossClockRead()
        {
            var path = WriteReplayProgressEndpointRecording();
            try
            {
                using var runtime = new FoxgloveRuntime();
                StartReplayProgressEndpointRuntime(runtime, path);
                using var endpoint = new UnityReplayCursorEndpoint();
                using var client = new HttpClient { Timeout = ProbeTimeout };
                using var releaseProvider = new ManualResetEventSlim();
                var oldClockCaptured = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var holdNextRead = 0;
                var providerReleased = false;
                var uri = StartReplayProgressEndpoint(endpoint, runtime, () =>
                {
                    var clock = runtime.GetExternalReplayCursorState();
                    if (Interlocked.Exchange(ref holdNextRead, 0) == 1)
                    {
                        oldClockCaptured.TrySetResult(true);
                        providerReleased = releaseProvider.Wait(ProbeTimeout);
                    }
                    return clock;
                });

                Assert.Equal(HttpStatusCode.Accepted, (await PostReplayProgressCursorAsync(
                    client, uri, SeekSequence, SeekNs)).Status);
                runtime.Tick();
                var before = await ReadReplayProgressSceneAsync(client, uri);
                Assert.IsType<JObject>(before["lastDispatched"]);
                Volatile.Write(ref holdNextRead, 1);
                var staleClockRead = ReadReplayProgressClockAsync(client, uri);
                try
                {
                    await oldClockCaptured.Task.WaitAsync(ProbeTimeout);
                    LoadReplayProgressEndpointRecording(runtime, path);
                }
                finally
                {
                    releaseProvider.Set();
                }

                var crossed = await staleClockRead;
                Assert.True(providerReleased);
                AssertReplayProgressSplitTime(crossed["time"], SeekNs);
                Assert.Equal(JTokenType.Null, crossed["sceneProgress"].Type);
                var current = await ReadReplayProgressClockAsync(client, uri);
                AssertReplayProgressSplitTime(current["time"], StartNs);
                var empty = Assert.IsType<JObject>(current["sceneProgress"]);
                Assert.NotEqual(before.Value<string>("scope"), empty.Value<string>("scope"));
                AssertReplayProgressEmpty(empty);

                runtime.DisableReplay();
                var unavailable = await ReadReplayProgressClockAsync(client, uri);
                Assert.False(unavailable.Value<bool>("available"));
                Assert.Equal(JTokenType.Null, unavailable["sceneProgress"].Type);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
