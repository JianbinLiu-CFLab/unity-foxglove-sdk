// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Runtime behavior tests for McapReplayPendingQueue FIFO head indexing, Seek boundaries, and ReplayOrchestrator forwarding.

using System;
using System.IO;
using System.Text;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed class ReplayPendingQueueBehaviorTests
    {
        [Fact]
        public void ReplayPendingQueueAdvancesHeadIndexFifoAndSeekWritesNoConsoleError()
        {
            var queue = new McapReplayPendingQueue();
            for (uint i = 1; i <= 40; i++)
                queue.Add(new McapMessage { Sequence = i, LogTime = i * 100UL, Data = Array.Empty<byte>() });

            Assert.Equal(40, queue.Count);
            for (uint i = 1; i <= 10; i++)
            {
                var popped = queue.Pop();
                Assert.Equal(i, popped.Sequence);
            }

            Assert.Equal(10, queue.DebugHeadIndex);
            Assert.Equal(30, queue.Count);

            for (uint i = 11; i <= 33; i++)
                Assert.Equal(i, queue.Pop().Sequence);

            Assert.Equal(0, queue.DebugHeadIndex);
            Assert.Equal(7, queue.Count);

            var tempFile = Path.Combine(Path.GetTempPath(), "terun-replay-seek-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(tempFile))
                using (var recorder = new McapRecorder(fs))
                {
                    recorder.AddChannel(1U, "/ping", "json", "demo.Ping", "jsonschema", "{}");
                    recorder.WriteMessage(1U, 1_000_000UL, Encoding.UTF8.GetBytes("{\"i\":1}"));
                    recorder.WriteMessage(1U, 2_000_000UL, Encoding.UTF8.GetBytes("{\"i\":2}"));
                    recorder.Close();
                }

                var originalErr = Console.Error;
                using var errWriter = new StringWriter();
                Console.SetError(errWriter);
                try
                {
                    using var engine = new McapReplayEngine();
                    engine.Load(tempFile);
                    engine.Play();
                    engine.Seek(0UL);
                    engine.Seek(5_000_000UL);
                    engine.Seek(1_000_000UL);
                }
                finally
                {
                    Console.SetError(originalErr);
                }

                Assert.Equal(string.Empty, errWriter.ToString());
            }
            finally
            {
                if (File.Exists(tempFile))
                    File.Delete(tempFile);
            }
        }

        [Fact]
        public void ReplayOrchestratorForwardsContextAndIsolatesListenerExceptions()
        {
            var tempFile = Path.Combine(Path.GetTempPath(), "terun-replay-orch-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = File.Create(tempFile))
                using (var recorder = new McapRecorder(fs))
                {
                    recorder.AddChannel(1U, "/pose", "json", "demo.Pose", "jsonschema", "{}");
                    recorder.WriteMessage(1U, 1_000_000UL, Encoding.UTF8.GetBytes("{\"x\":1}"));
                    recorder.Close();
                }

                var logger = new CapturingLogger();
                var clock = new PlaybackClock(new SystemClock());
                using var session = new FoxgloveSession("replay-orch-test", new NoopTransport(), clock, logger: logger);
                using var recording = new RecordingController(logger, clock, new DefaultSchemaRegistry());
                using var replay = new ReplayController(logger, recording, clock, new DefaultSchemaRegistry());
                var orchestrator = new ReplayOrchestrator(logger);

                ReplayMessageContext? received = null;
                orchestrator.OnReplayMessageContext += _ => throw new InvalidOperationException("listener-boom");
                orchestrator.OnReplayMessageContext += ctx => received = ctx;

                replay.Enable(tempFile, SchemaIdentityMode.Off);
                orchestrator.Attach(replay, session);
                try
                {
                    replay.Play();
                    replay.Tick(session, nowNs: 5_000_000UL);
                }
                finally
                {
                    orchestrator.Detach(replay);
                }

                Assert.True(received.HasValue);
                Assert.Equal("/pose", received.Value.Topic);
                Assert.Equal("demo.Pose", received.Value.SchemaName);
                Assert.True(logger.WarningCount > 0);
            }
            finally
            {
                if (File.Exists(tempFile))
                    File.Delete(tempFile);
            }
        }

        private sealed class CapturingLogger : IFoxgloveLogger
        {
            public int WarningCount { get; private set; }
            public void LogWarning(string message) => WarningCount++;
            public void LogError(string message) { }
        }

        private sealed class NoopTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
#pragma warning disable CS0067
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
#pragma warning restore CS0067
            public void Start(string host, int port) { }
            public void Stop() { }
            public void SendText(uint clientId, string text) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string text) { }
            public void BroadcastBinary(byte[] data) { }
            public void DisconnectClient(uint clientId) { }
            public void Dispose() { }
        }
    }
}
