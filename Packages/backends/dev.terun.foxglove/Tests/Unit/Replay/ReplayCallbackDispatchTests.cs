// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay callback reentrancy, lock isolation, overflow atomicity, and drain exception isolation tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayCallbackDispatchTests
    {
        [Fact]
                public void ReplayCallbacksMayReenterSeekEngineAndDisableWithoutDeadlock()
                {
                    var path = WriteSingleTopicReplayFile(new ulong[] { 1_000_000UL, 2_000_000UL });
                    try
                    {
                        var logger = new RecordingReplayLogger();
                        using var controller = new ReplayController(logger, null, null);
                        var messageCalls = 0;
                        var contextCalls = 0;
                        var batchCalls = 0;
                        var observedNonNullEngine = false;
                        var observedMessageTopics = new List<string>();
                        var observedContextTopics = new List<string>();

                        controller.OnReplayMessage += (topic, payload) =>
                        {
                            messageCalls++;
                            observedMessageTopics.Add(topic);
                            observedNonNullEngine |= controller.Engine != null;
                            controller.Seek(1_000_000UL);
                        };
                        controller.OnReplayMessageContext += context =>
                        {
                            contextCalls++;
                            observedContextTopics.Add(context.Topic);
                            controller.Seek(2_000_000UL);
                        };
                        controller.OnReplayBatchCompleted += batch =>
                        {
                            batchCalls++;
                            controller.Disable();
                        };

                        controller.Enable(path, SchemaIdentityMode.Off);
                        Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                        controller.ApplyTickToScene(2_000_000UL);

                        Assert.Empty(logger.Warnings);
                        Assert.Empty(logger.Errors);
                        Assert.True(observedNonNullEngine);
                        Assert.Equal(2, messageCalls);
                        Assert.Equal(2, contextCalls);
                        Assert.Equal(1, batchCalls);
                        Assert.Equal(new[] { "/replay/contract/sample", "/replay/contract/sample" }, observedMessageTopics);
                        Assert.Equal(new[] { "/replay/contract/sample", "/replay/contract/sample" }, observedContextTopics);
                        Assert.False(controller.IsEnabled);
                    }
                    finally
                    {
                        DeleteReplayTempFile(path);
                    }
                }

        [Fact]
                public void ReplayCallbacksExecuteOutsideReplayEngineLockForConcurrentThreads()
                {
                    var path = WriteSingleTopicReplayFile(new ulong[] { 1_000_000UL, 2_000_000UL });
                    try
                    {
                        var logger = new RecordingReplayLogger();
                        using var controller = new ReplayController(logger, null, null);
                        using var enteredContextCallback = new ManualResetEventSlim(false);
                        using var contextBackgroundDone = new ManualResetEventSlim(false);
                        using var enteredBatchCallback = new ManualResetEventSlim(false);
                        using var batchBackgroundDone = new ManualResetEventSlim(false);

                        var contextCallbackCount = 0;
                        var contextCallbackWaitedOk = false;
                        var batchCallbackCount = 0;
                        var batchCallbackWaitedOk = false;
                        var backgroundObservedEngineInContext = false;
                        var backgroundChannelCountInContext = -1;
                        var backgroundObservedEngineInBatch = false;
                        Exception backgroundError = null;

                        var worker = new Thread(() =>
                        {
                            try
                            {
                                if (!enteredContextCallback.Wait(TimeSpan.FromSeconds(5)))
                                    throw new TimeoutException("Timed out waiting to enter OnReplayMessageContext.");

                                backgroundObservedEngineInContext = controller.Engine != null;
                                backgroundChannelCountInContext = controller.GetChannels()?.Count ?? -1;
                                controller.Seek(1_000_000UL);
                                contextBackgroundDone.Set();

                                if (!enteredBatchCallback.Wait(TimeSpan.FromSeconds(5)))
                                    throw new TimeoutException("Timed out waiting to enter OnReplayBatchCompleted.");

                                backgroundObservedEngineInBatch = controller.Engine != null;
                                controller.Disable();
                                batchBackgroundDone.Set();
                            }
                            catch (Exception ex)
                            {
                                backgroundError = ex;
                            }
                            finally
                            {
                                contextBackgroundDone.Set();
                                batchBackgroundDone.Set();
                            }
                        }) { IsBackground = true };

                        controller.OnReplayMessageContext += _ =>
                        {
                            contextCallbackCount++;
                            if (contextCallbackCount == 1)
                            {
                                enteredContextCallback.Set();
                                contextCallbackWaitedOk = contextBackgroundDone.Wait(TimeSpan.FromSeconds(5));
                            }
                        };
                        controller.OnReplayBatchCompleted += _ =>
                        {
                            batchCallbackCount++;
                            enteredBatchCallback.Set();
                            batchCallbackWaitedOk = batchBackgroundDone.Wait(TimeSpan.FromSeconds(5));
                        };

                        controller.Enable(path, SchemaIdentityMode.Off);
                        Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                        worker.Start();
                        controller.ApplyTickToScene(2_000_000UL);

                        Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "Concurrent lock-probe thread did not finish.");
                        Assert.Null(backgroundError);
                        Assert.Empty(logger.Warnings);
                        Assert.Empty(logger.Errors);
                        Assert.Equal(2, contextCallbackCount);
                        Assert.True(contextCallbackWaitedOk, "OnReplayMessageContext deadlocked waiting for cross-thread _replayEngineLock access.");
                        Assert.True(backgroundObservedEngineInContext);
                        Assert.Equal(1, backgroundChannelCountInContext);
                        Assert.Equal(1, batchCallbackCount);
                        Assert.True(batchCallbackWaitedOk, "OnReplayBatchCompleted deadlocked waiting for cross-thread _replayEngineLock access.");
                        Assert.True(backgroundObservedEngineInBatch);
                        Assert.False(controller.IsEnabled);
                    }
                    finally
                    {
                        DeleteReplayTempFile(path);
                    }
                }

        [Fact]
                public void ReplayEngineGetterSynchronizesWithReplayEngineLock()
                {
                    var path = WriteSingleTopicReplayFile(new ulong[] { 1_000_000UL });
                    try
                    {
                        var logger = new RecordingReplayLogger();
                        using var controller = new ReplayController(logger, null, null);
                        controller.Enable(path, SchemaIdentityMode.Off);
                        Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                        var lockField = typeof(ReplayController).GetField(
                            "_replayEngineLock",
                            BindingFlags.Instance | BindingFlags.NonPublic);
                        Assert.NotNull(lockField);
                        var replayEngineLock = lockField.GetValue(controller);
                        Assert.NotNull(replayEngineLock);

                        using var readerStarted = new ManualResetEventSlim(false);
                        using var readerFinished = new ManualResetEventSlim(false);
                        McapReplayEngine observedEngine = null;
                        Exception readerError = null;

                        var readerThread = new Thread(() =>
                        {
                            try
                            {
                                readerStarted.Set();
                                observedEngine = controller.Engine;
                            }
                            catch (Exception ex)
                            {
                                readerError = ex;
                            }
                            finally
                            {
                                readerFinished.Set();
                            }
                        }) { IsBackground = true };

                        var lockHeld = false;
                        try
                        {
                            Monitor.Enter(replayEngineLock, ref lockHeld);
                            readerThread.Start();
                            Assert.True(readerStarted.Wait(TimeSpan.FromSeconds(5)), "Engine getter probe thread did not start.");
                            Assert.False(
                                readerFinished.Wait(TimeSpan.FromMilliseconds(150)),
                                "ReplayController.Engine getter returned while _replayEngineLock was held by another thread.");
                        }
                        finally
                        {
                            if (lockHeld)
                                Monitor.Exit(replayEngineLock);
                        }

                        Assert.True(readerFinished.Wait(TimeSpan.FromSeconds(5)), "ReplayController.Engine getter did not unblock after _replayEngineLock release.");
                        Assert.True(readerThread.Join(TimeSpan.FromSeconds(5)), "Engine getter probe thread did not exit.");
                        Assert.Null(readerError);
                        Assert.NotNull(observedEngine);

                        controller.Disable();
                        Assert.Null(controller.Engine);
                        Assert.Empty(logger.Warnings);
                        Assert.Empty(logger.Errors);
                    }
                    finally
                    {
                        DeleteReplayTempFile(path);
                    }
                }

        [Fact]
                public void ReplayCallbackQueueOverflowDropsAtomicBatchAndLogsWarning()
                {
                    var countLogger = new RecordingReplayLogger();
                    using (var countController = new ReplayController(countLogger, null, null))
                    {
                        var deliveredMessages = 0;
                        var deliveredBatches = 0;
                        countController.OnReplayMessageContext += _ => deliveredMessages++;
                        countController.OnReplayBatchCompleted += _ => deliveredBatches++;

                        var oversizedCount = new List<ReplayMessageContext>(8193);
                        for (var index = 0; index < 8193; index++)
                        {
                            oversizedCount.Add(new ReplayMessageContext(
                                1,
                                "/replay/contract/overflow-count",
                                "json",
                                string.Empty,
                                string.Empty,
                                (ulong)index,
                                0UL,
                                Array.Empty<byte>()));
                        }

                        InvokeQueueReplaySceneBatch(countController, oversizedCount, 8193UL, "OverflowCountContract");
                        countController.DrainReplayCallbacks();

                        Assert.Equal(0, deliveredMessages);
                        Assert.Equal(0, deliveredBatches);
                        Assert.Contains(countLogger.Warnings, warning =>
                            warning.IndexOf("limits=8192/", StringComparison.Ordinal) >= 0);

                        var validAfterCountOverflow = new List<ReplayMessageContext>
                        {
                            new ReplayMessageContext(
                                1,
                                "/replay/contract/after-count-overflow",
                                "json",
                                string.Empty,
                                string.Empty,
                                9000UL,
                                0UL,
                                new byte[] { 1, 2, 3 })
                        };
                        InvokeQueueReplaySceneBatch(countController, validAfterCountOverflow, 9000UL, "PostCountOverflowContract");
                        countController.DrainReplayCallbacks();

                        Assert.Equal(1, deliveredMessages);
                        Assert.Equal(1, deliveredBatches);
                    }

                    var byteLogger = new RecordingReplayLogger();
                    using (var byteController = new ReplayController(byteLogger, null, null))
                    {
                        var deliveredMessages = 0;
                        var deliveredBatches = 0;
                        byteController.OnReplayMessageContext += _ => deliveredMessages++;
                        byteController.OnReplayBatchCompleted += _ => deliveredBatches++;

                        var oneMiB = new byte[1024 * 1024];
                        var exactByteBudgetBatch = new List<ReplayMessageContext>(64);
                        for (var index = 0; index < 64; index++)
                        {
                            exactByteBudgetBatch.Add(new ReplayMessageContext(
                                1,
                                "/replay/contract/exact-bytes",
                                "json",
                                string.Empty,
                                string.Empty,
                                (ulong)(index + 1),
                                0UL,
                                oneMiB));
                        }

                        InvokeQueueReplaySceneBatch(byteController, exactByteBudgetBatch, 64UL, "ExactByteBudgetContract");
                        byteController.DrainReplayCallbacks();

                        Assert.Equal(64, deliveredMessages);
                        Assert.Equal(1, deliveredBatches);
                        Assert.Empty(byteLogger.Warnings);

                        var oversizedByteBatch = new List<ReplayMessageContext>(65);
                        for (var index = 0; index < 64; index++)
                        {
                            oversizedByteBatch.Add(new ReplayMessageContext(
                                1,
                                "/replay/contract/overflow-bytes",
                                "json",
                                string.Empty,
                                string.Empty,
                                (ulong)(100 + index),
                                0UL,
                                oneMiB));
                        }
                        oversizedByteBatch.Add(new ReplayMessageContext(
                            1,
                            "/replay/contract/overflow-bytes",
                            "json",
                            string.Empty,
                            string.Empty,
                            164UL,
                            0UL,
                            new byte[] { 0xFF }));

                        InvokeQueueReplaySceneBatch(byteController, oversizedByteBatch, 164UL, "OverflowByteBudgetContract");
                        byteController.DrainReplayCallbacks();

                        Assert.Equal(64, deliveredMessages);
                        Assert.Equal(1, deliveredBatches);
                        Assert.Contains(byteLogger.Warnings, warning =>
                            warning.IndexOf("rejectedPayloadBytes=67108865", StringComparison.Ordinal) >= 0
                            && warning.IndexOf("/67108864 bytes.", StringComparison.Ordinal) >= 0);

                        var validAfterByteOverflow = new List<ReplayMessageContext>
                        {
                            new ReplayMessageContext(
                                1,
                                "/replay/contract/after-byte-overflow",
                                "json",
                                string.Empty,
                                string.Empty,
                                200UL,
                                0UL,
                                new byte[16])
                        };
                        InvokeQueueReplaySceneBatch(byteController, validAfterByteOverflow, 200UL, "PostByteOverflowContract");
                        byteController.DrainReplayCallbacks();

                        Assert.Equal(65, deliveredMessages);
                        Assert.Equal(2, deliveredBatches);
                    }
                }

        [Fact]
                public void ReplayTestHooksUseQueuedDrainWithExceptionIsolationAndDisableSuppression()
                {
                    var logger = new RecordingReplayLogger();
                    using var controller = new ReplayController(logger, null, null);
                    var secondMessageCalls = 0;
                    var secondContextCalls = 0;
                    var secondBatchCalls = 0;

                    controller.OnReplayMessage += (_, _) => throw new InvalidOperationException("message fault");
                    controller.OnReplayMessage += (_, _) => secondMessageCalls++;
                    controller.OnReplayMessageContext += _ => throw new InvalidOperationException("context fault");
                    controller.OnReplayMessageContext += _ => secondContextCalls++;
                    controller.OnReplayBatchCompleted += _ => throw new InvalidOperationException("batch fault");
                    controller.OnReplayBatchCompleted += _ => secondBatchCalls++;

                    controller.FireForTests("/replay/hook", new byte[] { 1 });
                    controller.FireContextForTests(new ReplayMessageContext(
                        1, "/replay/hook", "json", "", "", 10UL, 0UL, new byte[] { 2 }));
                    controller.FireBatchCompletedForTests(new ReplayBatchContext(10UL, 0UL, 1, "mcap", 1UL));

                    Assert.Equal(2, secondMessageCalls);
                    Assert.Equal(2, secondContextCalls);
                    Assert.Equal(1, secondBatchCalls);
                    Assert.NotEmpty(logger.Warnings);

                    var suppressedAfterDisable = 0;
                    using var disablingController = new ReplayController(new RecordingReplayLogger(), null, null);
                    disablingController.OnReplayBatchCompleted += _ => disablingController.Disable();
                    disablingController.OnReplayBatchCompleted += _ => suppressedAfterDisable++;

                    disablingController.FireBatchCompletedForTests(new ReplayBatchContext(10UL, 0UL, 1, "mcap", 2UL));

                    Assert.Equal(0, suppressedAfterDisable);
                }

        private static string WriteSingleTopicReplayFile(ulong[] logTimes)
                {
                    var path = Path.Combine(
                        Path.GetTempPath(),
                        "u2f-replay-contract-" + Guid.NewGuid().ToString("N") + ".mcap");
                    using (var stream = File.Create(path))
                    using (var recorder = new McapRecorder(stream))
                    {
                        recorder.AddChannel(1, "/replay/contract/sample", "json", "", "", "");
                        for (var index = 0; index < logTimes.Length; index++)
                            recorder.WriteMessage(1, logTimes[index], new byte[] { (byte)(index + 1) });
                        recorder.Close();
                    }

                    return path;
                }

        private static void InvokeQueueReplaySceneBatch(
                    ReplayController controller,
                    IReadOnlyList<ReplayMessageContext> contexts,
                    ulong batchEndTimeNs,
                    string reason)
                {
                    var method = typeof(ReplayController).GetMethod(
                        "QueueReplaySceneBatch",
                        BindingFlags.Instance | BindingFlags.NonPublic,
                        binder: null,
                        types: new[] { typeof(IReadOnlyList<ReplayMessageContext>), typeof(ulong), typeof(string) },
                        modifiers: null);
                    Assert.NotNull(method);
                    method.Invoke(controller, new object[] { contexts, batchEndTimeNs, reason });
                }

        private static void DeleteReplayTempFile(string path)
                {
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                        File.Delete(path);
                }

        private sealed class RecordingReplayLogger : IFoxgloveLogger
                {
                    public List<string> Warnings { get; } = new List<string>();
                    public List<string> Errors { get; } = new List<string>();
                    public void LogInfo(string message) { }
                    public void LogWarning(string message) => Warnings.Add(message ?? string.Empty);
                    public void LogError(string message) => Errors.Add(message ?? string.Empty);
                }

        /// <summary>Replay listeners are exception-isolated in both FoxgloveRuntime and ReplayController.</summary>
                [Fact]
                public void ReplayEventsIsolateListenerExceptionsAndLogWarnings()
                {
                    var tmp = CreateTempMcap();
                    var logger = new CaptureLogger();
                    var clock = new FakeClock();
                    using var runtime = new FoxgloveRuntime(new NoopTransport(), clock, new DefaultSchemaRegistry(), logger);
                    var runtimeSecondHits = 0;
                    try
                    {
                        runtime.EnableReplay(tmp);
                        runtime.OnReplayMessage += (_, _) => throw new InvalidOperationException("listener boom");
                        runtime.OnReplayMessage += (_, _) => runtimeSecondHits++;
                        runtime.Start("replay-isolation", "127.0.0.1", 0);
                        runtime.ReplayPlay();
                        clock.AdvanceNs(5_000_000UL);
                        runtime.Tick();

                        Assert.Equal(1, runtimeSecondHits);
                        Assert.Contains(logger.Warnings, m =>
                            m.Contains("replay", StringComparison.OrdinalIgnoreCase)
                            && m.Contains("listener boom", StringComparison.Ordinal));
                    }
                    finally
                    {
                        TryDelete(tmp);
                    }

                    var controllerLogger = new CaptureLogger();
                    using var controller = new ReplayController(controllerLogger, null, null);
                    var contextSecondHits = 0;
                    controller.OnReplayMessageContext += _ => throw new InvalidOperationException("context boom");
                    controller.OnReplayMessageContext += _ => contextSecondHits++;
                    controller.FireContextForTests(new ReplayMessageContext(
                        channelId: 1,
                        topic: "/replay/isolation",
                        messageEncoding: "json",
                        schemaName: string.Empty,
                        schemaEncoding: string.Empty,
                        logTimeNs: 10,
                        replayStartTimeNs: 0,
                        payload: Encoding.UTF8.GetBytes("{}")));

                    Assert.Equal(1, contextSecondHits);
                    Assert.Contains(controllerLogger.Warnings, m => m.Contains("context boom", StringComparison.Ordinal));
                }

        private static string CreateTempMcap()
                {
                    var tmp = Path.Combine(Path.GetTempPath(), $"u2f-replay-iso-{Guid.NewGuid():N}.mcap");
                    using (var fs = File.Create(tmp))
                    {
                        var rec = new McapRecorder(fs);
                        rec.AddChannel(1, "/replay/isolation", "json", "", "", "");
                        rec.WriteMessage(1, 1_000_000UL, Encoding.UTF8.GetBytes("{}"));
                        rec.Close();
                    }
                    return tmp;
                }

        private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }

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

        private sealed class NoopTransport : IFoxgloveTransport, IReplayResettableFoxgloveTransport, IClientDataQueueResettableFoxgloveTransport, IFoxgloveTransportStatsProvider
                {
                    public bool IsRunning { get; private set; }
                    public event Action<uint> OnClientConnected { add { } remove { } }
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived { add { } remove { } }
                    public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
                    public void Start(string host, int port) => IsRunning = true;
                    public void Stop() => IsRunning = false;
                    public void Dispose() => Stop();
                    public void BroadcastText(string json) { }
                    public void BroadcastBinary(byte[] data) { }
                    public void SendText(uint clientId, string json) { }
                    public void SendBinary(uint clientId, byte[] data) { }
                    public void ClearDataQueues() { }
                    public void ClearDataQueue(uint clientId) { }
                    public TransportStatsSnapshot GetStatsSnapshot() => new() { Supported = true, IsRunning = IsRunning, ActiveClientCount = 0, Clients = Array.Empty<TransportClientStats>() };
                }
}
}
