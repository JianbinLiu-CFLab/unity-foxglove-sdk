// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed partial class ExternalReplayCursorProgressTests
    {
        [Fact]
        public async Task ExternalSeekTakesSceneSnapshotAndAdvanceDispatchesRangeWithoutReplayFrames()
        {
            var path = WriteSceneDispatchRecording();
            try
            {
                var transport = new ManagedWsBackend();
                using var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
                runtime.EnableReplay(path, SchemaIdentityMode.Off);
                Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
                runtime.Start("external-cursor-scene-dispatch", port: 0);
                runtime.ReplayPause();
                runtime.SetExternalReplayCursorEnabled(true);

                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var client = new ClientWebSocket();
                await SubscribeSceneDispatchClient(transport, client, deadline.Token);
                runtime.ReplayPause();

                var lease = new ReplayCursorGenerationLease();
                var scenePayloads = new List<byte>();
                var legacy = new List<(string Topic, byte[] Data)>();
                void RecordLegacySceneMessage(string topic, byte[] data) => legacy.Add((topic, data));
                runtime.OnReplayMessage += RecordLegacySceneMessage;
                runtime.OnReplayMessageContext += context => scenePayloads.Add(context.Payload[0]);

                AdmitReplayCursor(runtime, lease, 1, CursorTargetNs, didSeek: true);
                runtime.Tick();
                Assert.Equal(new byte[] { 3 }, scenePayloads);

                AdmitReplayCursor(runtime, lease, 2, ReplayStartNs + 1, didSeek: true);
                runtime.Tick();
                Assert.Equal(new byte[] { 3, 1 }, scenePayloads);

                AdmitReplayCursor(runtime, lease, 3, CursorTargetNs, didSeek: false);
                runtime.Tick();
                AssertExternalCursorEnginePaused(runtime);
                Assert.Equal(new byte[] { 3, 1, 2, 3 }, scenePayloads);
                Assert.Equal(scenePayloads.Count, legacy.Count);
                for (var i = 0; i < legacy.Count; i++)
                {
                    Assert.Equal("/scene-dispatch", legacy[i].Topic);
                    Assert.Equal(new[] { scenePayloads[i] }, legacy[i].Data);
                }

                runtime.OnReplayMessage -= RecordLegacySceneMessage;

                runtime.SetExternalReplayCursorEnabled(false);
                runtime.ReplayPlay();
                runtime.ApplyPlaybackCommand(0, 1f, true, ReplayEndNs);
                runtime.Tick();
                var message = await ReadFirstSceneDispatchWebSocketData(client, deadline.Token);
                Assert.Equal(100U, message.SubscriptionId);
                Assert.Equal(new byte[] { 4 }, message.Payload);
                Assert.Equal(4, scenePayloads[^1]);
                Assert.Equal(4, legacy.Count);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static void AssertExternalCursorEnginePaused(FoxgloveRuntime runtime)
        {
            var controller = (ReplayController)typeof(FoxgloveRuntime)
                .GetField("_replay", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runtime);
            Assert.Equal(McapReplayEngine.Status.Paused, controller.Engine.CurrentStatus);
        }

        private static string WriteSceneDispatchRecording()
        {
            var path = Path.Combine(Path.GetTempPath(), $"replay-scene-dispatch-{Guid.NewGuid():N}.mcap");
            using var stream = File.Create(path);
            using var recorder = new McapRecorder(stream);
            recorder.AddChannel(1, "/scene-dispatch", "json", "", "", "");
            recorder.WriteMessage(1, ReplayStartNs, new byte[] { 1 });
            recorder.WriteMessage(1, ReplayStartNs + 100_000_000UL, new byte[] { 2 });
            recorder.WriteMessage(1, CursorTargetNs, new byte[] { 3 });
            recorder.WriteMessage(1, ReplayEndNs, new byte[] { 4 });
            recorder.Close();
            return path;
        }

        private static async Task SubscribeSceneDispatchClient(
            ManagedWsBackend transport, ClientWebSocket client, CancellationToken cancellationToken)
        {
            var listener = (TcpListener)typeof(ManagedWsBackend)
                .GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(transport);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var subscriptionHandled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            transport.OnTextReceived += (_, _) => subscriptionHandled.TrySetResult(true);
            client.Options.AddSubProtocol("foxglove.websocket.v1");
            await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cancellationToken);
            var channelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
            var request = Encoding.UTF8.GetBytes(
                "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":" + channelId + "}]}");
            await client.SendAsync(new ArraySegment<byte>(request), WebSocketMessageType.Text, true, cancellationToken);
            await subscriptionHandled.Task.WaitAsync(cancellationToken);
        }

        private static async Task<(uint SubscriptionId, byte[] Payload)> ReadFirstSceneDispatchWebSocketData(
            ClientWebSocket client, CancellationToken cancellationToken)
        {
            var buffer = new byte[1024];
            using var message = new MemoryStream();
            while (true)
            {
                var frame = await client.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                Assert.NotEqual(WebSocketMessageType.Close, frame.MessageType);
                if (frame.MessageType == WebSocketMessageType.Binary)
                    message.Write(buffer, 0, frame.Count);
                if (!frame.EndOfMessage)
                    continue;
                if (BinaryEncoding.TryDecodeServerMessageData(message.ToArray(), out var subscriptionId, out _, out var payload))
                    return (subscriptionId, payload);
                message.SetLength(0);
            }
        }
    }
}
