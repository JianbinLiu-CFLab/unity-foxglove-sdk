// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Paused replay seek, scene snapshot, scrub debounce, and late backfill tests.

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayPausedSeekTests
    {
        [Fact]
                public void PausedReplaySeekTargetsStateAppliesSceneSnapshotAndDefersToTick()
                {
                    var tmp = CreateTempTimedMcap(1_000_000UL, 2_000_000UL, 3_000_000UL);
                    var transport = new RecordingReplayTransport();
                    var sceneCount = 0;
                    string sceneTopic = null;
                    using var rt = new FoxgloveRuntime(transport, new ManualClock(), new DefaultSchemaRegistry());
                    try
                    {
                        rt.EnableReplay(tmp);
                        rt.OnReplayMessage += (topic, _) =>
                        {
                            sceneCount++;
                            sceneTopic = topic;
                        };
                        rt.Start("paused-seek", "127.0.0.1", 0);

                        var replayChannelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
                        transport.Connect(7);
                        transport.Connect(8);
                        transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":" + replayChannelId + "}]}");
                        transport.ClearBinaries(7);
                        transport.ClearBinaries(8);
                        var sentTextsBeforeSeek = transport.SentTexts.Count;
                        Assert.Contains(transport.SentTexts, text => text.Contains("\"op\":\"serverInfo\"", StringComparison.Ordinal));
                        Assert.Contains(transport.SentTexts, text => text.Contains("\"op\":\"advertise\"", StringComparison.Ordinal));

                        transport.Binary(7, BuildPlaybackControlRequest(1, true, 2_500_000UL));
                        Assert.Equal(0, transport.ClearDataQueuesCount);
                        Assert.Empty(transport.BinariesFor(7));

                        rt.Tick();
                        Assert.Equal(1, transport.ClearDataQueuesCount);
                        Assert.Equal(sentTextsBeforeSeek, transport.SentTexts.Count);
                        Assert.Equal(1, CountOpcode(transport.BinariesFor(7), ServerOpcode.PlaybackState));
                        Assert.Equal(0, CountOpcode(transport.BinariesFor(8), ServerOpcode.PlaybackState));
                        Assert.Equal(0, CountOpcode(transport.BinariesFor(7), ServerOpcode.Time));
                        Assert.Equal(0, CountMessageFrames(transport.BinariesFor(7)));
                        Assert.Equal(1, sceneCount);
                        Assert.Equal("/test", sceneTopic);
                        Assert.Equal(1, transport.BinariesFor(7)[0][14]);
                    }
                    finally
                    {
                        File.Delete(tmp);
                    }
                }

        [Fact]
                public void PausedScrubDebouncePlayInvalidationAndLateBackfillWorkTogether()
                {
                    const ulong second = 1_000_000_000UL;
                    var tmp = CreateTempTimedMcap(1 * second, 10 * second, 20 * second, 40 * second);
                    var transport = new RecordingReplayTransport();
                    var clock = new ManualClock();
                    var sceneCount = 0;
                    using var rt = new FoxgloveRuntime(transport, clock, new DefaultSchemaRegistry());
                    try
                    {
                        rt.EnableReplay(tmp);
                        rt.OnReplayMessage += (_, _) => sceneCount++;
                        rt.Start("scrub-debounce", "127.0.0.1", 0);

                        var replayChannelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
                        transport.Connect(7);
                        transport.Text(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":" + replayChannelId + "}]}");
                        transport.ClearBinaries(7);

                        transport.Binary(7, BuildPlaybackControlRequest(1, true, 40 * second));
                        rt.Tick();
                        clock.AdvanceNs(100_000_000UL);
                        rt.Tick();
                        Assert.Equal(0, CountMessageFrames(transport.BinariesFor(7)));

                        transport.Binary(7, BuildPlaybackControlRequest(1, true, 20 * second));
                        rt.Tick();
                        clock.AdvanceNs(100_000_000UL);
                        rt.Tick();
                        Assert.Equal(0, CountMessageFrames(transport.BinariesFor(7)));

                        clock.AdvanceNs(ReplayController.ScrubHistoryDebounceNs - 100_000_000UL);
                        rt.Tick();
                        Assert.Equal(new[] { 1 * second, 10 * second, 20 * second }, MessageLogTimes(transport.BinariesFor(7)));
                        Assert.True(sceneCount >= 2);

                        transport.Binary(7, BuildPlaybackControlRequest(0, false, 0));
                        rt.Tick();
                        transport.ClearBinaries(7);

                        transport.Binary(7, BuildPlaybackControlRequest(1, true, 40 * second));
                        rt.Tick();
                        clock.AdvanceNs(ReplayController.ScrubHistoryDebounceNs);
                        rt.Tick();
                        Assert.Equal(new[] { 10 * second, 20 * second, 40 * second }, MessageLogTimes(transport.BinariesFor(7)));

                        transport.Connect(8);
                        transport.ClearBinaries(8);
                        transport.Text(8, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":101,\"channelId\":" + replayChannelId + "}]}");
                        Assert.Equal(0, CountMessageFrames(transport.BinariesFor(8)));
                        clock.AdvanceNs(ReplayController.ScrubHistoryDebounceNs);
                        rt.Tick();
                        Assert.Equal(new[] { 10 * second, 20 * second, 40 * second }, MessageLogTimes(transport.BinariesFor(8)));
                    }
                    finally
                    {
                        File.Delete(tmp);
                    }
                }

        private static readonly byte[] RequestIdBytes = Encoding.UTF8.GetBytes("paused-seek");

        private static string CreateTempTimedMcap(params ulong[] logTimesNs)
                {
                    var tmp = Path.GetTempFileName();
                    using (var fs = new FileStream(tmp, FileMode.Truncate, FileAccess.Write))
                    using (var rec = new McapRecorder(fs))
                    {
                        rec.AddChannel(1, "/test", "json", "", "", "");
                        foreach (var logTimeNs in logTimesNs)
                            rec.WriteMessage(1, logTimeNs, Encoding.UTF8.GetBytes("{\"v\":" + logTimeNs + "}"));
                        rec.Close();
                    }
                    return tmp;
                }

        private static byte[] BuildPlaybackControlRequest(byte command, bool hasSeek, ulong seekNs)
                {
                    var frame = new byte[19 + RequestIdBytes.Length];
                    frame[0] = ClientOpcode.PlaybackControlRequest;
                    frame[1] = command;
                    BinaryEncoding.WriteF32LE(frame, 2, 1f);
                    frame[6] = hasSeek ? (byte)1 : (byte)0;
                    BinaryEncoding.WriteU64LE(frame, 7, seekNs);
                    BinaryEncoding.WriteU32LE(frame, 15, (uint)RequestIdBytes.Length);
                    Buffer.BlockCopy(RequestIdBytes, 0, frame, 19, RequestIdBytes.Length);
                    return frame;
                }

        private static int CountOpcode(IReadOnlyList<byte[]> frames, byte opcode)
                {
                    var count = 0;
                    foreach (var frame in frames)
                        if (frame.Length > 0 && frame[0] == opcode)
                            count++;
                    return count;
                }

        private static int CountMessageFrames(IReadOnlyList<byte[]> frames)
                {
                    var count = 0;
                    foreach (var frame in frames)
                        if (BinaryEncoding.TryDecodeServerMessageData(frame, out _, out _, out _))
                            count++;
                    return count;
                }

        private static List<ulong> MessageLogTimes(IReadOnlyList<byte[]> frames)
                {
                    var list = new List<ulong>();
                    foreach (var frame in frames)
                        if (BinaryEncoding.TryDecodeServerMessageData(frame, out _, out var logTime, out _))
                            list.Add(logTime);
                    return list;
                }

        private sealed class ManualClock : IFoxgloveClock
                {
                    private ulong _nowNs;
                    public ulong NowNs => _nowNs;
                    public void AdvanceNs(ulong deltaNs) => _nowNs += deltaNs;
                }

        private sealed class RecordingReplayTransport : IFoxgloveTransport, IPrioritizedFoxgloveTransport, IReplayResettableFoxgloveTransport
                {
                    private readonly object _gate = new object();
                    private readonly Dictionary<uint, List<byte[]>> _binaries = new Dictionary<uint, List<byte[]>>();
                    public List<string> SentTexts { get; } = new List<string>();
                    public int ClearDataQueuesCount { get; private set; }
                    public int DataBinaryCount { get; private set; }
                    public int ControlBinaryCount { get; private set; }
                    public int DataBroadcastBinaryCount { get; private set; }
                    public int ControlBroadcastBinaryCount { get; private set; }
                    public bool IsRunning { get; private set; }
                    public event Action<uint> OnClientConnected;
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived;
                    public event Action<uint, byte[]> OnBinaryReceived;

                    public void Start(string host, int port) => IsRunning = true;
                    public void Stop() => IsRunning = false;
                    public void Dispose() { }
                    public void BroadcastText(string json) { lock (_gate) SentTexts.Add(json); }
                    public void SendText(uint clientId, string json) { lock (_gate) SentTexts.Add(json); }
                    public void BroadcastBinary(byte[] data) { lock (_gate) ControlBroadcastBinaryCount++; }
                    public void BroadcastDataBinary(byte[] data) { lock (_gate) DataBroadcastBinaryCount++; }
                    public void SendBinary(uint clientId, byte[] data) { lock (_gate) { ControlBinaryCount++; AddBinary(clientId, data); } }
                    public void SendDataBinary(uint clientId, byte[] data) { lock (_gate) { DataBinaryCount++; AddBinary(clientId, data); } }
                    public void ClearDataQueues() { lock (_gate) ClearDataQueuesCount++; }
                    public void ClearBinaries(uint clientId) { lock (_gate) { if (_binaries.TryGetValue(clientId, out var list)) list.Clear(); } }
                    public IReadOnlyList<byte[]> BinariesFor(uint clientId) { lock (_gate) return _binaries.TryGetValue(clientId, out var list) ? list.ToArray() : Array.Empty<byte[]>(); }
                    public void ResetPriorityCounters() { lock (_gate) { DataBinaryCount = ControlBinaryCount = DataBroadcastBinaryCount = ControlBroadcastBinaryCount = 0; } }
                    public void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
                    public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
                    public void Binary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);

                    private void AddBinary(uint clientId, byte[] data)
                    {
                        if (!_binaries.TryGetValue(clientId, out var list))
                            _binaries[clientId] = list = new List<byte[]>();
                        list.Add(data);
                    }
                }
    }
}
