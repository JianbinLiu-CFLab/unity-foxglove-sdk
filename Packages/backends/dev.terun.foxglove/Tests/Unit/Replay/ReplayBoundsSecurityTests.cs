// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay snapshot chunk buffering, history payload budget, and equal-timestamp hard-cap tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System;
using Foxglove;
using Google.Protobuf;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayBoundsSecurityTests
    {
        [Fact]
                public void McapReplayEngine_Snapshot_BuffersAtMostOneChunkConcurrently()
                {
                    var path = Path.Combine(Path.GetTempPath(), "u2f-sec-snap-" + Guid.NewGuid().ToString("N") + ".mcap");
                    try
                    {
                        using (var fs = File.Create(path))
                        using (var recorder = new McapRecorder(fs, new ConsoleLogger(), chunkSizeBytes: 64))
                        {
                            recorder.AddChannel(1, "/a", "json", "a.Msg", "jsonschema", "{}");
                            recorder.AddChannel(2, "/b", "json", "b.Msg", "jsonschema", "{}");
                            recorder.AddChannel(3, "/c", "json", "c.Msg", "jsonschema", "{}");
                            var payload = new byte[48];
                            recorder.WriteMessage(1, 1000UL, payload);
                            recorder.WriteMessage(2, 2000UL, payload);
                            recorder.WriteMessage(3, 3000UL, payload);
                            recorder.Close();
                        }

                        using var engine = new McapReplayEngine();
                        engine.Load(path);
                        var snapshot = new List<McapMessage>();
                        engine.Snapshot(3000UL, snapshot);
                        Assert.Equal(3, snapshot.Count);
                        Assert.True(engine.LastSnapshotMetrics.PeakBufferedChunkCount <= 1);
                    }
                    finally
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }

        [Fact]
                public void McapReplayTickThrottler_EnforcesHardCapOnEqualTimestampGroup()
                {
                    var messages = new List<McapMessage>(5000);
                    for (var i = 0; i < 5000; i++)
                    {
                        messages.Add(new McapMessage
                        {
                            ChannelId = 1,
                            Sequence = (uint)i,
                            LogTime = 1000UL,
                            PublishTime = 1000UL,
                            Data = Array.Empty<byte>()
                        });
                    }

                    var taken = McapReplayTickThrottler.CountPrefixPreservingLogTimeGroup(messages, maxMessagesPerTick: 100);
                    Assert.Equal(McapReplayTickThrottler.HardMessageCap(100), taken);
                    Assert.True(taken < messages.Count);
                }

        [Fact]
                public void McapReplayEngine_History_EnforcesMaxHistoryPayloadBytesAcrossPathsAndClearsResult()
                {
                    var path = Path.Combine(Path.GetTempPath(), "u2f-sec-hist-" + Guid.NewGuid().ToString("N") + ".mcap");
                    try
                    {
                        using (var fs = File.Create(path))
                        using (var recorder = new McapRecorder(fs, new ConsoleLogger(), chunkSizeBytes: 512))
                        {
                            recorder.AddChannel(1, "/h", "json", "h.Msg", "jsonschema", "{}");
                            var payload = new byte[1024];
                            for (uint i = 1; i <= 5; i++)
                                recorder.WriteMessage(1, i * 1000UL, payload);
                            recorder.Close();
                        }

                        using var engine = new McapReplayEngine();
                        engine.Load(path);
                        engine.MaxHistoryPayloadBytes = 2048;

                        var result = new List<McapMessage>();
                        Assert.Throws<InvalidOperationException>(() => engine.History(1000UL, 5000UL, result));
                        Assert.Empty(result);

                        Assert.Throws<InvalidOperationException>(() => engine.History(1000UL, 5000UL, result, maxMessages: 3));
                        Assert.Empty(result);

                        engine.History(1000UL, 5000UL, result, maxMessages: 2);
                        Assert.Equal(new[] { 4000UL, 5000UL }, result.Select(m => m.LogTime).ToArray());
                    }
                    finally
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }

        [Fact]
                public void McapReplayEngine_MultiTickEqualTimestampHardCap_PreservesAllMessagesOrderAndSeek()
                {
                    var path = Path.Combine(Path.GetTempPath(), "u2f-sec-replay-" + Guid.NewGuid().ToString("N") + ".mcap");
                    try
                    {
                        using (var fs = File.Create(path))
                        using (var recorder = new McapRecorder(fs, new ConsoleLogger(), chunkSizeBytes: 64 * 1024))
                        {
                            recorder.AddChannel(1, "/burst", "json", "b.Msg", "jsonschema", "{}");
                            recorder.WriteMessage(1, 1_000_000UL, BitConverter.GetBytes(0));
                            for (var i = 1; i <= 5000; i++)
                                recorder.WriteMessage(1, 2_000_000UL, BitConverter.GetBytes(i));
                            recorder.WriteMessage(1, 3_000_000UL, BitConverter.GetBytes(5001));
                            recorder.Close();
                        }

                        using var engine = new McapReplayEngine();
                        engine.Load(path);
                        engine.MaxMessagesPerTick = 100;
                        var hardCap = McapReplayTickThrottler.HardMessageCap(100);
                        engine.Play();

                        var emittedIds = new List<int>(5002);
                        var maxBatch = 0;
                        ulong lastTime = 0;
                        for (var step = 0; step < 20 && emittedIds.Count < 5002; step++)
                        {
                            var batch = engine.Tick(5_000_000UL);
                            Assert.True(batch.Count <= hardCap, $"Tick emitted {batch.Count} > HardMessageCap {hardCap}.");
                            maxBatch = Math.Max(maxBatch, batch.Count);
                            foreach (var msg in batch)
                            {
                                Assert.True(msg.LogTime >= lastTime);
                                lastTime = msg.LogTime;
                                emittedIds.Add(BitConverter.ToInt32(msg.Data, 0));
                            }
                        }

                        Assert.Equal(hardCap, maxBatch);
                        Assert.Equal(5002, emittedIds.Count);
                        Assert.Equal(Enumerable.Range(0, 5002).ToArray(), emittedIds.ToArray());

                        // Verify Pause/Seek/Play resumes cleanly from the equal-timestamp group.
                        engine.Pause();
                        engine.Seek(2_000_000UL);
                        Assert.Empty(engine.Tick(5_000_000UL));
                        engine.Play();
                        var afterSeek = new List<int>();
                        for (var step = 0; step < 20 && afterSeek.Count < 5001; step++)
                        {
                            foreach (var msg in engine.Tick(5_000_000UL))
                                afterSeek.Add(BitConverter.ToInt32(msg.Data, 0));
                        }
                        Assert.Equal(Enumerable.Range(1, 5001).ToArray(), afterSeek.ToArray());
                    }
                    finally
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }
    }
}
