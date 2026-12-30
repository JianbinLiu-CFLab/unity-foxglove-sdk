// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay channel summary keying, tick/snapshot contexts, scrub cap, and schema identity mode tests.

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

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplaySessionContractTests
    {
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
                    Assert.True(TerunSchemaMcapMetadata.TryCreateJson(mismatchInfo, out var mismatchJson));

                    var path = Path.Combine(
                        Path.GetTempPath(),
                        "u2f-replay-schema-modes-" + Guid.NewGuid().ToString("N") + ".mcap");
                    TerunSchemaInfoRegistry.ClearForTests();
                    try
                    {
                        using (var stream = File.Create(path))
                        using (var recorder = new McapRecorder(stream))
                        {
                            recorder.AddChannel(1, "/replay/schema-mode", "json", "", "", "");
                            recorder.WriteMessage(1, 10UL, Encoding.UTF8.GetBytes("{}"));
                            recorder.WriteMetadata(TerunSchemaMcapMetadata.MetadataName, mismatchJson);
                            recorder.Close();
                        }

                        TerunSchemaInfoRegistry.RegisterGenerated(expectedInfo);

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
                        TerunSchemaInfoRegistry.ClearForTests();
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

        private static TerunSchemaManifestInfo BuildSchemaManifestFixture(string globalHash)
                {
                    var manifest = TerunManifestBuilder.Build(new[]
                    {
                        new TerunManifestMember(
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

                    return new TerunSchemaManifestInfo(
                        manifest.ManifestVersion,
                        manifest.Package,
                        manifest.Generator.Name,
                        manifest.Generator.MajorVersion,
                        globalHash,
                        manifest.Sections.Terun.ManifestHash,
                        manifest.Sections.Terun.Types.Select(type =>
                            new TerunSchemaTypeInfo(
                                type.DeclaringType,
                                type.Contracts.Select(contract =>
                                    new TerunSchemaContractInfo(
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
                                            new TerunSchemaFieldInfo(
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
