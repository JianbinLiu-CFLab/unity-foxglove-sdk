// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed class ReplayControllerSessionDispatchTests
    {
        [Fact]
        public async Task ReplacingRecordingDuringTimeBroadcastDoesNotRelabelTheOldTick()
        {
            var originalPath = Path.Combine(Path.GetTempPath(), $"replay-original-{Guid.NewGuid():N}.mcap");
            var nextPath = Path.Combine(Path.GetTempPath(), $"replay-next-{Guid.NewGuid():N}.mcap");
            try
            {
                WriteTickRecording(originalPath, "/original", 10UL, 1);
                WriteTickRecording(nextPath, "/next", 20UL, 2);

                using var transport = new BlockingTransport();
                using var session = new FoxgloveSession("replay-session-switch", transport);
                using var controller = new ReplayController(new ConsoleLogger(), null, null);
                var observed = new List<ReplayMessageContext>();
                controller.OnReplayMessageContext += observed.Add;
                controller.Enable(originalPath, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                controller.RegisterChannels(session);
                transport.ReceiveText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":1,\"channelId\":32769}]}");
                controller.ApplySnapshotToScene(10UL);
                var original = Assert.Single(observed);
                observed.Clear();

                var tick = Task.Run(() => controller.Tick(session, 10UL));
                try
                {
                    Assert.True(transport.SendEntered.Wait(TimeSpan.FromSeconds(5)));
                    controller.Enable(nextPath, SchemaIdentityMode.Off);
                    Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                }
                finally
                {
                    transport.ReleaseSend.Set();
                    await tick.WaitAsync(TimeSpan.FromSeconds(5));
                }

                Assert.Empty(observed);
                Assert.Equal(0, transport.ReplayDataFrames);
                controller.ApplySnapshotToScene(20UL);
                var next = Assert.Single(observed);
                Assert.Equal(original.ChannelId, next.ChannelId);
                Assert.NotEqual(original.ReplaySessionId, next.ReplaySessionId);
                Assert.Equal("/next", next.Topic);
                Assert.Equal(20UL, next.ReplayStartTimeNs);
                Assert.Equal(new byte[] { 2 }, next.Payload);
            }
            finally
            {
                File.Delete(originalPath);
                File.Delete(nextPath);
            }
        }

        private static void WriteTickRecording(string path, string topic, ulong time, byte payload)
        {
            using var stream = File.Create(path);
            using var recorder = new McapRecorder(stream);
            recorder.AddChannel(1, topic, "json", "", "", "");
            recorder.WriteMessage(1, time, new[] { payload });
            recorder.Close();
        }

        private sealed class BlockingTransport : IFoxgloveTransport
        {
            internal readonly ManualResetEventSlim SendEntered = new();
            internal readonly ManualResetEventSlim ReleaseSend = new();
            internal int ReplayDataFrames { get; private set; }
            bool IFoxgloveTransport.IsRunning => true;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            void IFoxgloveTransport.Start(string host, int port) { }
            void IFoxgloveTransport.Stop() { }
            void IFoxgloveTransport.BroadcastText(string json) { }
            void IFoxgloveTransport.BroadcastBinary(byte[] data) => TrackReplayFrame(data);
            void IFoxgloveTransport.SendText(uint clientId, string json) { }
            void IFoxgloveTransport.SendBinary(uint clientId, byte[] data) => TrackReplayFrame(data);

            private void TrackReplayFrame(byte[] data)
            {
                if (data.Length > 0 && data[0] == ServerOpcode.MessageData)
                    ReplayDataFrames++;
                SendEntered.Set();
                ReleaseSend.Wait(TimeSpan.FromSeconds(5));
            }
            public void ReceiveText(uint clientId, string text) => OnTextReceived?.Invoke(clientId, text);
            void IDisposable.Dispose()
            {
                ReleaseSend.Set();
                SendEntered.Dispose();
                ReleaseSend.Dispose();
            }
        }
    }
}
