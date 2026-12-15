// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Tight steady-state allocation budget and lock-discipline contract tests for multi-channel MCAP scratch reuse.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>
    /// Pins tight multi-channel chunk-flush allocation budgets, scratch collection identity reuse
    /// across server and client channels, and lock-serialized access to McapRecorder scratch state.
    /// </summary>
    [Trait("Domain", "Mcap")]
    [Collection(nameof(McapWriterAllocationTestCollection))]
    public sealed class McapMultiChannelScratchBudgetContractTests
    {
        private const long MultiChannelFlushBudgetBytes = 1024L;

        [Fact]
        public void MultiChannelChunkFlushesReuseScratchCollectionsWithinTightAllocationBudget()
        {
            var output = new MemoryStream(8 << 20);
            var payload = new byte[1024];
            using var recorder = new McapRecorder(
                output,
                null,
                new McapWriterOptions { ChunkSizeBytes = 16 * 1024, Compression = "" },
                leaveOpen: true);

            recorder.AddChannel(1, "/mcap/scratch/server-a", "json", "Scratch", "jsonschema", "{}");
            recorder.AddChannel(2, "/mcap/scratch/server-b", "json", "Scratch", "jsonschema", "{}");
            recorder.WriteClientMessage(10, 1, 1UL, payload, "/mcap/scratch/client-a", "json", "Scratch", "jsonschema", "{}");
            recorder.WriteClientMessage(10, 2, 2UL, payload, "/mcap/scratch/client-b", "json", "Scratch", "jsonschema", "{}");

            var seenField = typeof(McapRecorder).GetField("_seenChannelIds", BindingFlags.Instance | BindingFlags.NonPublic);
            var statesField = typeof(McapRecorder).GetField("_allChannelWriteStates", BindingFlags.Instance | BindingFlags.NonPublic);
            var offsetsField = typeof(McapRecorder).GetField("_messageIndexOffsetsScratch", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(seenField);
            Assert.NotNull(statesField);
            Assert.NotNull(offsetsField);
            Assert.True(seenField.IsInitOnly);
            Assert.True(statesField.IsInitOnly);
            Assert.True(offsetsField.IsInitOnly);

            var initialSeen = seenField.GetValue(recorder);
            var initialStates = statesField.GetValue(recorder);
            var initialOffsets = offsetsField.GetValue(recorder);

            ulong timestamp = 10UL;
            for (var warmup = 0; warmup < 1100; warmup++)
            {
                switch (warmup % 4)
                {
                    case 0: recorder.WriteMessage(1, timestamp++, payload); break;
                    case 1: recorder.WriteMessage(2, timestamp++, payload); break;
                    case 2: recorder.WriteClientMessage(10, 1, timestamp++, payload, "/mcap/scratch/client-a", "json", "Scratch", "jsonschema", "{}"); break;
                    default: recorder.WriteClientMessage(10, 2, timestamp++, payload, "/mcap/scratch/client-b", "json", "Scratch", "jsonschema", "{}"); break;
                }
            }

            var inChunkAllocations = new List<long>(320);
            var flushAllocations = new List<long>();
            Assert.True(GC.TryStartNoGCRegion(8 << 20), "Steady-state multi-channel sampling requires a GC-free window.");
            try
            {
                for (var index = 0; index < 320; index++)
                {
                    var beforePos = output.Position;
                    var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                    switch (index % 4)
                    {
                        case 0: recorder.WriteMessage(1, timestamp++, payload); break;
                        case 1: recorder.WriteMessage(2, timestamp++, payload); break;
                        case 2: recorder.WriteClientMessage(10, 1, timestamp++, payload, "/mcap/scratch/client-a", "json", "Scratch", "jsonschema", "{}"); break;
                        default: recorder.WriteClientMessage(10, 2, timestamp++, payload, "/mcap/scratch/client-b", "json", "Scratch", "jsonschema", "{}"); break;
                    }
                    var delta = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
                    if (output.Position == beforePos)
                        inChunkAllocations.Add(delta);
                    else
                        flushAllocations.Add(delta);
                }
            }
            finally
            {
                GC.EndNoGCRegion();
            }

            Assert.Same(initialSeen, seenField.GetValue(recorder));
            Assert.Same(initialStates, statesField.GetValue(recorder));
            Assert.Same(initialOffsets, offsetsField.GetValue(recorder));
            Assert.NotEmpty(inChunkAllocations);
            Assert.NotEmpty(flushAllocations);
            Assert.Equal(0L, inChunkAllocations.Max());
            Assert.True(
                flushAllocations.Max() <= MultiChannelFlushBudgetBytes,
                $"Multi-channel flush allocated {flushAllocations.Max()} bytes (tight budget is {MultiChannelFlushBudgetBytes} bytes).");

            recorder.Close();
            output.Position = 0;
            using var reader = new McapIndexedReader(output, leaveOpen: true);
            Assert.Equal(4, reader.Summary.Channels.Count);
        }

        [Fact]
        public void RecorderScratchChannelListDeduplicatesServerAndClientChannelsUnderLock()
        {
            var output = new MemoryStream();
            using var recorder = new McapRecorder(output, leaveOpen: true);
            recorder.AddChannel(1, "/mcap/lock/server", "json", "Lock", "jsonschema", "{}");
            recorder.WriteMessage(1, 10UL, new byte[] { 1 });
            recorder.WriteClientMessage(7, 1, 20UL, new byte[] { 2 }, "/mcap/lock/client", "json", "Lock", "jsonschema", "{}");
            // Same topic from a second client with an omitted schema body reuses the existing input ChannelWriteState
            // under a distinct (clientId, channelId) key, so FillAndGetScratchChannelWriteStates must deduplicate it.
            recorder.WriteClientMessage(8, 2, 30UL, new byte[] { 3 }, "/mcap/lock/client", "json", "Lock", "jsonschema", "");

            var lockField = typeof(McapRecorder).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic);
            var serverMapField = typeof(McapRecorder).GetField("_serverChannelWriteStates", BindingFlags.Instance | BindingFlags.NonPublic);
            var clientMapField = typeof(McapRecorder).GetField("_clientChannelWriteState", BindingFlags.Instance | BindingFlags.NonPublic);
            var statesField = typeof(McapRecorder).GetField("_allChannelWriteStates", BindingFlags.Instance | BindingFlags.NonPublic);
            var fillMethod = typeof(McapRecorder).GetMethod("FillAndGetScratchChannelWriteStates", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(lockField);
            Assert.NotNull(serverMapField);
            Assert.NotNull(clientMapField);
            Assert.NotNull(statesField);
            Assert.NotNull(fillMethod);

            var recorderLock = lockField.GetValue(recorder);
            var serverMap = (IDictionary)serverMapField.GetValue(recorder);
            var clientMap = (IDictionary)clientMapField.GetValue(recorder);
            Assert.NotNull(recorderLock);
            Assert.NotNull(serverMap);
            Assert.NotNull(clientMap);
            Assert.Single(serverMap);
            Assert.Equal(2, clientMap.Count);

            using var writerStarted = new ManualResetEventSlim(false);
            using var writerFinished = new ManualResetEventSlim(false);
            Exception writerError = null;
            var writerThread = new Thread(() =>
            {
                try
                {
                    writerStarted.Set();
                    recorder.WriteMessage(1, 40UL, new byte[] { 4 });
                }
                catch (Exception ex)
                {
                    writerError = ex;
                }
                finally
                {
                    writerFinished.Set();
                }
            }) { IsBackground = true };

            var lockHeld = false;
            try
            {
                Monitor.Enter(recorderLock, ref lockHeld);
                var expectedScratch = statesField.GetValue(recorder);
                var returnedScratch = (ICollection)fillMethod.Invoke(recorder, null);
                Assert.Same(expectedScratch, returnedScratch);
                Assert.Equal(2, returnedScratch.Count);

                writerThread.Start();
                Assert.True(writerStarted.Wait(TimeSpan.FromSeconds(5)), "Concurrent writer thread did not start.");
                Assert.False(
                    writerFinished.Wait(TimeSpan.FromMilliseconds(120)),
                    "McapRecorder.WriteMessage proceeded while _lock was held by another thread.");
            }
            finally
            {
                if (lockHeld)
                    Monitor.Exit(recorderLock);
            }

            Assert.True(writerFinished.Wait(TimeSpan.FromSeconds(5)), "Concurrent writer thread did not unblock after _lock release.");
            Assert.True(writerThread.Join(TimeSpan.FromSeconds(5)));
            Assert.Null(writerError);

            recorder.Close();
            output.Position = 0;
            using var reader = new McapIndexedReader(output, leaveOpen: true);
            Assert.Equal(2, reader.Summary.Channels.Count);
            Assert.Equal(4UL, reader.Summary.Statistics.MessageCount);
        }
    }
}
