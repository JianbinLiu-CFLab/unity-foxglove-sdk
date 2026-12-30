// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: RecordingController concurrent lifecycle ownership regressions.

using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Phase", "187")]
    [Trait("Domain", "Mcap")]
    public sealed class RecordingControllerLifecycleTests
    {
        private const string RecordingInputTopic = "/snapshot/input";

        [Fact]
        public async Task DisableRetiresAnAttachThatWasAlreadyInFlight()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-phase187-" + Guid.NewGuid().ToString("N") + ".mcap");
            var clock = new BlockingClock();
            var logger = new ConsoleLogger();
            using var controller = new RecordingController(logger, clock);
            using var session = new FoxgloveSession("phase187", new NoopTransport(), clock, logger: logger);
            var parameters = new FoxgloveParameterStore(logger);
            Task attachTask = null;
            Task disableTask = null;

            try
            {
                controller.Enable(path, coordinateMode: "phase187");
                attachTask = Task.Run(() => controller.AttachToSession(parameters, session));
                Assert.True(clock.AttachBlocked.Wait(TimeSpan.FromSeconds(5)), "Attach did not reach the blocked clock seam.");

                var disableInvoked = new ManualResetEventSlim();
                disableTask = Task.Run(() =>
                {
                    disableInvoked.Set();
                    controller.Disable();
                });
                Assert.True(disableInvoked.Wait(TimeSpan.FromSeconds(5)), "Disable task did not start.");

                // On the broken implementation Disable returns here and observes no
                // recorder; the older attach publishes one after the release below.
                await Task.WhenAny(disableTask, Task.Delay(TimeSpan.FromSeconds(1)));
                clock.ReleaseAttach.Set();

                var lifecycleTasks = Task.WhenAll(attachTask, disableTask);
                var completed = await Task.WhenAny(lifecycleTasks, Task.Delay(TimeSpan.FromSeconds(5)));
                Assert.Same(lifecycleTasks, completed);
                await lifecycleTasks;
                Assert.False(controller.IsEnabled);

                using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            finally
            {
                clock.ReleaseAttach.Set();
                await WaitBestEffortAsync(attachTask);
                await WaitBestEffortAsync(disableTask);
                controller.Dispose();
                session.Dispose();
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public async Task ClientInputUsesTheConfigurationCapturedByTheInFlightAttach()
        {
            var path = Path.Combine(Path.GetTempPath(), $"u2f-recording-attach-{Guid.NewGuid():N}.mcap");
            var nextPath = Path.ChangeExtension(path, ".next.mcap");
            var clock = new BlockingClock();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var backend = new ManagedWsBackend();
            using var session = new FoxgloveSession("snapshot-input", backend);
            using var controller = new RecordingController(null, clock);
            var parameters = new FoxgloveParameterStore();
            Task attachTask = null;
            Task enableTask = null;

            try
            {
                controller.Enable(path, new McapWriterOptions { Compression = "lz4" }, "RightHand", "LeftHand");
                attachTask = Task.Run(() => controller.AttachToSession(parameters, session));
                Assert.True(clock.AttachBlocked.Wait(TimeSpan.FromSeconds(5)));

                var enableStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                enableTask = Task.Run(() =>
                {
                    enableStarted.SetResult(true);
                    controller.Enable(nextPath, new McapWriterOptions { Compression = "zstd" }, "LeftHand", "RightHand");
                });
                await enableStarted.Task.WaitAsync(deadline.Token);
                clock.ReleaseAttach.Set();
                await Task.WhenAll(attachTask, enableTask).WaitAsync(deadline.Token);
                Assert.Equal("RightHand", controller.InputCoordinateMode);
                Assert.False(File.Exists(nextPath));

                using var client = new ClientWebSocket();
                var input = await RecordSnapshotInputAsync(session, backend, client, deadline.Token);
                controller.DetachFromSession();

                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                var channel = Assert.Single(reader.Summary.Channels);
                Assert.Equal(RecordingInputTopic, channel.Topic);
                Assert.Equal("input", channel.Metadata["unity2foxglove.direction"]);
                Assert.Equal("LeftHand", channel.Metadata[McapRecorder.CoordinateModeMetadataKey]);
                Assert.Equal("lz4", Assert.Single(reader.Summary.ChunkIndexes).Compression);
                var message = Assert.Single(reader.ReadMessages());
                Assert.Equal(channel.Id, message.ChannelId);
                Assert.Equal(input, message.Data);
            }
            finally
            {
                clock.ReleaseAttach.Set();
                await WaitBestEffortAsync(attachTask);
                await WaitBestEffortAsync(enableTask);
                controller.Dispose();
                File.Delete(path);
                File.Delete(nextPath);
            }
        }

        [Fact]
        public async Task FileOpenKeepsTheInitialRecordingSnapshotWhenConfigurationChanges()
        {
            var path = Path.Combine(Path.GetTempPath(), $"u2f-recording-open-{Guid.NewGuid():N}.mcap");
            var nextPath = Path.ChangeExtension(path, ".next.mcap");
            const string outputTopic = "/snapshot/output";
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var backend = new ManagedWsBackend();
            using var session = new FoxgloveSession("snapshot-open", backend);
            using var client = new ClientWebSocket();
            Action publishNextConfiguration = null;
            using var controller = new RecordingController(null, new SystemClock(), null, openedPath =>
            {
                publishNextConfiguration();
                return new FileStream(openedPath, FileMode.Create, FileAccess.Write);
            });
            publishNextConfiguration = () => controller.Enable(
                nextPath, new McapWriterOptions { Compression = "zstd" }, "LeftHand", "RightHand");

            try
            {
                controller.Enable(path, new McapWriterOptions { Compression = "lz4" }, "RightHand", "LeftHand");
                controller.AttachToSession(new FoxgloveParameterStore(), session);
                Assert.Equal("LeftHand", controller.OutputCoordinateMode);
                Assert.Equal("RightHand", controller.InputCoordinateMode);
                Assert.False(File.Exists(nextPath));

                session.RegisterRecordingOnlyChannel(new AdvertiseChannel
                {
                    Id = 2,
                    Topic = outputTopic,
                    Encoding = "json",
                    SchemaName = "",
                    SchemaEncoding = "",
                    Schema = ""
                });
                Assert.True(session.HasRecordingDemand(2));
                var output = Encoding.UTF8.GetBytes("{}");
                session.Publish(2, output, 10UL);
                var input = await RecordSnapshotInputAsync(session, backend, client, deadline.Token);
                controller.DetachFromSession();

                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                Assert.Equal("lz4", Assert.Single(reader.Summary.ChunkIndexes).Compression);
                var outputChannel = Assert.Single(reader.Summary.Channels, channel => channel.Topic == outputTopic);
                var inputChannel = Assert.Single(reader.Summary.Channels, channel => channel.Topic == RecordingInputTopic);
                Assert.Equal("RightHand", outputChannel.Metadata[McapRecorder.CoordinateModeMetadataKey]);
                Assert.Equal("LeftHand", inputChannel.Metadata[McapRecorder.CoordinateModeMetadataKey]);
                var messages = reader.ReadMessages();
                Assert.Equal(output, Assert.Single(messages, message => message.ChannelId == outputChannel.Id).Data);
                Assert.Equal(input, Assert.Single(messages, message => message.ChannelId == inputChannel.Id).Data);
            }
            finally
            {
                controller.Dispose();
                File.Delete(path);
                File.Delete(nextPath);
            }
        }

        private static async Task<byte[]> RecordSnapshotInputAsync(
            FoxgloveSession session, ManagedWsBackend backend, ClientWebSocket client, CancellationToken cancellationToken)
        {
            var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.OnClientMessageWithEncoding += (_, _, inputTopic, _, payload) =>
            {
                if (inputTopic == RecordingInputTopic)
                    received.TrySetResult(payload);
            };

            session.Start("127.0.0.1", 0);
            client.Options.AddSubProtocol(Subprotocol.SdkV1);
            var port = Assert.IsType<int>(backend.BoundPort);
            await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cancellationToken);

            var advertise = Encoding.UTF8.GetBytes(
                "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"" + RecordingInputTopic + "\",\"encoding\":\"json\"}]}");
            await client.SendAsync(new ArraySegment<byte>(advertise), WebSocketMessageType.Text, true, cancellationToken);
            var frame = new byte[] { ClientOpcode.MessageData, 1, 0, 0, 0, (byte)'{', (byte)'}' };
            await client.SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Binary, true, cancellationToken);
            return await received.Task.WaitAsync(cancellationToken);
        }

        private static async Task WaitBestEffortAsync(Task task)
        {
            if (task == null)
                return;

            try
            {
                var completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5)));
                if (ReferenceEquals(completed, task))
                    await task;
            }
            catch
            {
                // The test assertion reports the primary failure; cleanup must continue.
            }
        }

        private sealed class BlockingClock : IFoxgloveClock
        {
            internal readonly ManualResetEventSlim AttachBlocked = new ManualResetEventSlim();
            internal readonly ManualResetEventSlim ReleaseAttach = new ManualResetEventSlim();

            public ulong NowNs
            {
                get
                {
                    AttachBlocked.Set();
                    if (!ReleaseAttach.Wait(TimeSpan.FromSeconds(10)))
                        throw new TimeoutException("Timed out waiting to release the recording attach probe.");
                    return 187UL;
                }
            }
        }

        private sealed class NoopTransport : IFoxgloveTransport
        {
            public bool IsRunning => false;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Start(string host, int port) { }
            public void Stop() { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() { }
        }

        /// <summary>RecordingController logs finalization failures and clears enabled state on DetachFromSession.</summary>
                [Fact]
                public void RecordingDetachLogsCloseFailureAndClearsRecorderState()
                {
                    var logger = new CaptureLogger();
                    var stream = new ThrowingStream();
                    using var controller = new RecordingController(logger, new FakeClock(), null, _ => stream);
                    using var session = new FoxgloveSession("detach-failure", new NoopTransport());
                    var parameters = new FoxgloveParameterStore(logger);

                    controller.Enable("ignored-by-factory.mcap", new McapWriterOptions { UseChunking = false }, string.Empty);
                    controller.AttachToSession(parameters, session);
                    stream.ThrowOnWrite = true;
                    stream.ThrowOnFlush = true;

                    controller.DetachFromSession();

                    Assert.Single(logger.Warnings, m => m.Contains("MCAP recorder", StringComparison.OrdinalIgnoreCase));
                    // Calling DetachFromSession again must not retry closing the failed recorder.
                    controller.DetachFromSession();
                    Assert.Single(logger.Warnings, m => m.Contains("MCAP recorder", StringComparison.OrdinalIgnoreCase));
                    controller.Disable();
                    Assert.False(controller.IsEnabled);
                }

        private sealed class CaptureLogger : IFoxgloveLogger
                {
                    public readonly List<string> Warnings = new();
                    public readonly List<string> Errors = new();
                    public void LogWarning(string message) => Warnings.Add(message ?? string.Empty);
                    public void LogError(string message) => Errors.Add(message ?? string.Empty);
                }

        private sealed class FakeClock : IFoxgloveClock
                {
                    public ulong NowNs { get; private set; }
                    public void AdvanceNs(ulong deltaNs) => NowNs += deltaNs;
                }

        private sealed class ThrowingStream : Stream
                {
                    private readonly MemoryStream _inner = new();
                    public bool ThrowOnWrite { get; set; }
                    public bool ThrowOnFlush { get; set; }
                    public override bool CanRead => true;
                    public override bool CanSeek => true;
                    public override bool CanWrite => true;
                    public override long Length => _inner.Length;
                    public override long Position { get => _inner.Position; set => _inner.Position = value; }
                    public override void Flush() { if (ThrowOnFlush) throw new IOException("flush failure"); _inner.Flush(); }
                    public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
                    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
                    public override void SetLength(long value) => _inner.SetLength(value);
                    public override void Write(byte[] buffer, int offset, int count) { if (ThrowOnWrite) throw new IOException("write failure"); _inner.Write(buffer, offset, count); }
                    public override void Write(ReadOnlySpan<byte> buffer) { if (ThrowOnWrite) throw new IOException("write failure"); _inner.Write(buffer); }
                }
}
}
