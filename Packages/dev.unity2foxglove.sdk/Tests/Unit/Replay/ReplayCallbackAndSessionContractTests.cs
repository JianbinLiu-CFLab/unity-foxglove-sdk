// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Behavioral contract tests for replay callbacks, channel identity, sessions, history cap, and schema modes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Replay
{
    /// <summary>
    /// Verifies ReplayController callback drain safety, channel-id behavior indexing,
    /// session identity, panel history caps, and schema identity policy modes.
    /// </summary>
    [Trait("Domain", "Replay")]
    public sealed class ReplayCallbackAndSessionContractTests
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

        [Fact]
        public void ReplayChannelBehaviorSummaryIsKeyedByChannelIdRatherThanTopic()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "u2f-replay-channel-id-behavior-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var writer = new McapWriter(stream))
                {
                    writer.WriteMagic();
                    writer.WriteHeader("", "plan228-channel-id");
                    writer.WriteSchema(1, "foxglove.FrameTransforms", "protobuf", Array.Empty<byte>());
                    writer.WriteSchema(2, "foxglove.SceneUpdate", "protobuf", Array.Empty<byte>());
                    writer.WriteChannel(1, 1, "/replay/shared", "protobuf", new Dictionary<string, string>());
                    writer.WriteChannel(2, 2, "/replay/shared", "protobuf", new Dictionary<string, string>());
                    writer.WriteMessage(1, 1, 100UL, 100UL, new byte[] { 1 });
                    writer.WriteMessage(2, 1, 200UL, 200UL, new byte[] { 2 });
                    writer.WriteFooter(0, 0, 0);
                    writer.WriteMagic();
                }

                using var controller = new ReplayController(new RecordingReplayLogger(), null, null);
                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                Assert.Equal(ReplayChannelBehavior.FrameTransformPose, controller.GetChannelBehavior(1));
                Assert.Equal(ReplayChannelBehavior.ScenePrimitivePose, controller.GetChannelBehavior(2));
                Assert.Equal(ReplayChannelBehavior.NotLoaded, controller.GetChannelBehavior(99));
            }
            finally
            {
                DeleteReplayTempFile(path);
            }
        }

        [Fact]
        public void ReplayTickAndSnapshotContextsShareLogTimeStartTimeAndUniqueSessionId()
        {
            var path = WriteSingleTopicReplayFile(new ulong[] { 10_000UL, 25_000UL });
            try
            {
                using var controller = new ReplayController(new RecordingReplayLogger(), null, null);
                var tickContexts = new List<ReplayMessageContext>();
                var batchSessions = new List<ulong>();
                controller.OnReplayMessageContext += context => tickContexts.Add(context);
                controller.OnReplayBatchCompleted += batch => batchSessions.Add(batch.ReplaySessionId);

                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                controller.ApplyTickToScene(25_000UL);
                Assert.Equal(2, tickContexts.Count);
                Assert.Equal(10_000UL, tickContexts[0].LogTimeNs);
                Assert.Equal(25_000UL, tickContexts[1].LogTimeNs);
                Assert.Equal(10_000UL, tickContexts[0].ReplayStartTimeNs);
                Assert.Equal(10_000UL, tickContexts[1].ReplayStartTimeNs);
                var firstSessionId = tickContexts[0].ReplaySessionId;
                Assert.NotEqual(0UL, firstSessionId);
                Assert.Equal(firstSessionId, tickContexts[1].ReplaySessionId);
                Assert.Equal(firstSessionId, batchSessions[0]);

                tickContexts.Clear();
                controller.ApplySnapshotToScene(25_000UL, deferCallbacks: true);
                controller.DrainReplayCallbacks();
                Assert.Single(tickContexts);
                Assert.Equal(25_000UL, tickContexts[0].LogTimeNs);
                Assert.Equal(10_000UL, tickContexts[0].ReplayStartTimeNs);
                Assert.Equal(firstSessionId, tickContexts[0].ReplaySessionId);

                controller.Disable();
                tickContexts.Clear();
                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                controller.ApplySnapshotToScene(25_000UL, deferCallbacks: true);
                controller.DrainReplayCallbacks();
                Assert.Single(tickContexts);
                Assert.NotEqual(0UL, tickContexts[0].ReplaySessionId);
                Assert.NotEqual(firstSessionId, tickContexts[0].ReplaySessionId);
            }
            finally
            {
                DeleteReplayTempFile(path);
            }
        }

        [Fact]
        public void ReplayPanelHistorySnapshotCapsDeliveredMessagesAtScrubLimit()
        {
            const int excessMessages = 150;
            var totalMessages = ReplayController.ScrubHistoryMaxMessagesPerRequest + excessMessages;
            var path = Path.Combine(
                Path.GetTempPath(),
                "u2f-replay-history-cap-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, "/replay/history-cap", "json", "", "", "");
                    for (var index = 1; index <= totalMessages; index++)
                        recorder.WriteMessage(1, (ulong)index * 1_000UL, Encoding.UTF8.GetBytes("{\"seq\":" + index + "}"));
                    recorder.Close();
                }

                using var transport = new CountingReplayTransport();
                using var session = new FoxgloveSession("replay-history-cap", transport);
                using var controller = new ReplayController(new RecordingReplayLogger(), null, null);
                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                controller.RegisterChannels(session);

                // Direct engine query check: bounded History(...) retains only the latest requested window.
                var directWindow = new List<McapMessage>();
                controller.Engine.History(
                    1_000UL,
                    (ulong)totalMessages * 1_000UL,
                    directWindow,
                    maxMessages: 200,
                    channelFilter: new HashSet<ushort> { 1 });
                Assert.Equal(200, directWindow.Count);
                Assert.Equal((ulong)(totalMessages - 200 + 1) * 1_000UL, directWindow[0].LogTime);
                Assert.Equal((ulong)totalMessages * 1_000UL, directWindow[directWindow.Count - 1].LogTime);

                var replayChannelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
                transport.DeliverClientText(
                    1,
                    "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":1,\"channelId\":" + replayChannelId + "}]}");

                controller.PublishSnapshot(session, (ulong)totalMessages * 1_000UL);

                // Verify the cap was pushed down into the Engine History query itself (buffered count == 5000, not 5150)
                // and retained the latest window [151_000..5_150_000] before drain completion.
                var panelHistoryField = typeof(ReplayController).GetField(
                    "_panelHistory",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(panelHistoryField);
                var panelHistory = panelHistoryField.GetValue(controller);
                Assert.NotNull(panelHistory);
                var debugGetClientBuffer = panelHistory.GetType().GetMethod(
                    "DebugGetClientBuffer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(debugGetClientBuffer);
                var queriedBuffer = (List<McapMessage>)debugGetClientBuffer.Invoke(panelHistory, new object[] { 1U });
                Assert.NotNull(queriedBuffer);
                Assert.Equal(ReplayController.ScrubHistoryMaxMessagesPerRequest, queriedBuffer.Count);
                var expectedFirstLogTimeNs = (ulong)(excessMessages + 1) * 1_000UL;
                var expectedLastLogTimeNs = (ulong)totalMessages * 1_000UL;
                Assert.Equal(expectedFirstLogTimeNs, queriedBuffer[0].LogTime);
                Assert.Equal(expectedLastLogTimeNs, queriedBuffer[queriedBuffer.Count - 1].LogTime);

                for (var pump = 0; pump < 200; pump++)
                    controller.DrainPanelHistory(session);

                Assert.Equal(ReplayController.ScrubHistoryMaxMessagesPerRequest, transport.BinaryMessageCount);
                Assert.Equal(ReplayController.ScrubHistoryMaxMessagesPerRequest, transport.BinaryMessageTimestamps.Count);
                Assert.Equal(expectedFirstLogTimeNs, transport.BinaryMessageTimestamps[0]);
                Assert.Equal(expectedLastLogTimeNs, transport.BinaryMessageTimestamps[transport.BinaryMessageTimestamps.Count - 1]);
                for (var i = 1; i < transport.BinaryMessageTimestamps.Count; i++)
                    Assert.Equal(transport.BinaryMessageTimestamps[i - 1] + 1_000UL, transport.BinaryMessageTimestamps[i]);
            }
            finally
            {
                DeleteReplayTempFile(path);
            }
        }

        [Fact]
        public void ReplayEnableEnforcesStrictWarnAndOffSchemaIdentityModes()
        {
            var expectedInfo = BuildSchemaManifestFixture("b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116");
            var mismatchInfo = BuildSchemaManifestFixture("0000000000000000000000000000000000000000000000000000000000000000");
            Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(mismatchInfo, out var mismatchJson));

            var path = Path.Combine(
                Path.GetTempPath(),
                "u2f-replay-schema-modes-" + Guid.NewGuid().ToString("N") + ".mcap");
            FoxRunSchemaInfoRegistry.ClearForTests();
            try
            {
                using (var stream = File.Create(path))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, "/replay/schema-mode", "json", "", "", "");
                    recorder.WriteMessage(1, 10UL, Encoding.UTF8.GetBytes("{}"));
                    recorder.WriteMetadata(FoxRunSchemaMcapMetadata.MetadataName, mismatchJson);
                    recorder.Close();
                }

                FoxRunSchemaInfoRegistry.RegisterGenerated(expectedInfo);

                using (var strictController = new ReplayController(new RecordingReplayLogger(), null, null))
                {
                    strictController.Enable(path, SchemaIdentityMode.Strict);
                    Assert.False(strictController.IsEnabled);
                    Assert.True(strictController.LastEnableHadSchemaMismatch);
                    Assert.True(strictController.LastEnableBlockedBySchemaMismatch);
                    Assert.False(string.IsNullOrWhiteSpace(strictController.LastEnableFailureMessage));
                }

                using (var warnController = new ReplayController(new RecordingReplayLogger(), null, null))
                {
                    warnController.Enable(path, SchemaIdentityMode.Warn);
                    Assert.True(warnController.IsEnabled, warnController.LastEnableFailureMessage);
                    Assert.True(warnController.LastEnableHadSchemaMismatch);
                    Assert.False(warnController.LastEnableBlockedBySchemaMismatch);
                }

                using (var offController = new ReplayController(new RecordingReplayLogger(), null, null))
                {
                    offController.Enable(path, SchemaIdentityMode.Off);
                    Assert.True(offController.IsEnabled, offController.LastEnableFailureMessage);
                    Assert.False(offController.LastEnableHadSchemaMismatch);
                    Assert.False(offController.LastEnableBlockedBySchemaMismatch);
                }
            }
            finally
            {
                FoxRunSchemaInfoRegistry.ClearForTests();
                DeleteReplayTempFile(path);
            }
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

        private static FoxRunSchemaManifestInfo BuildSchemaManifestFixture(string globalHash)
        {
            var manifest = FoxRunManifestBuilder.Build(new[]
            {
                new FoxRunManifestMember(
                    "Demo",
                    "ReplayModeProbe",
                    "_batteryLevel",
                    "field",
                    "System.Single",
                    true,
                    false,
                    "",
                    "/replay/schema-mode",
                    10f,
                    "",
                    1,
                    0.001f)
            });

            return new FoxRunSchemaManifestInfo(
                manifest.ManifestVersion,
                manifest.Package,
                manifest.Generator.Name,
                manifest.Generator.MajorVersion,
                globalHash,
                manifest.Sections.FoxRun.ManifestHash,
                manifest.Sections.FoxRun.Types.Select(type =>
                    new FoxRunSchemaTypeInfo(
                        type.DeclaringType,
                        type.Contracts.Select(contract =>
                            new FoxRunSchemaContractInfo(
                                contract.DeclaringType,
                                contract.Topic,
                                contract.SchemaName,
                                contract.Encoding,
                                contract.ContractHash,
                                contract.BindingHash,
                                contract.PolicyHash,
                                contract.Policy.Mode,
                                contract.Policy.Hz,
                                contract.Policy.Tolerance,
                                contract.Fields.Select(field =>
                                    new FoxRunSchemaFieldInfo(
                                        field.JsonName,
                                        field.MemberName,
                                        field.MemberKind,
                                        field.Type,
                                        field.Nullable,
                                        field.Array)).ToList())).ToList())).ToList());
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

        private sealed class CountingReplayTransport : IFoxgloveTransport
        {
            public int BinaryMessageCount { get; private set; }
            public List<ulong> BinaryMessageTimestamps { get; } = new List<ulong>();
            public bool IsRunning => true;
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void DeliverClientText(uint clientId, string text) => OnTextReceived?.Invoke(clientId, text);
            public void Start(string host, int port) { }
            public void Stop() { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data)
            {
                if (data != null && data.Length >= BinaryEncoding.ServerMessageDataHeaderLength && data[0] == ServerOpcode.MessageData)
                {
                    BinaryMessageCount++;
                    BinaryMessageTimestamps.Add(BitConverter.ToUInt64(data, 5));
                }
            }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void Dispose()
            {
                OnClientConnected = null;
                OnClientDisconnected = null;
                OnTextReceived = null;
                OnBinaryReceived = null;
            }
        }
    }
}
