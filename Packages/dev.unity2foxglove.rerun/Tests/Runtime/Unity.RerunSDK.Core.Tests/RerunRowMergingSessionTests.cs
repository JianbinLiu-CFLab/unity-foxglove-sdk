// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Checks that merging small rows loses nothing and keeps the counters and limits of a session.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using Log = Rerun.LogMsg.V1Alpha1;

public sealed class RerunRowMergingSessionTests
{
    private sealed class ChunkCollector : IRerunBackend
    {
        public readonly ConcurrentQueue<EncodedRerunMessage> Chunks = new();
        public Action<EncodedRerunMessage>? BeforeWrite;
        public void Initialize(RerunRuntime runtime) { }
        public void Write(EncodedRerunMessage message)
        {
            if (message.IsStoreInfo) return;
            BeforeWrite?.Invoke(message);
            Chunks.Enqueue(message);
        }
        public void Flush() { }
        public void Shutdown() { }
    }

    private const int LongerThanTheTest = 600_000;

    private static RerunOutputSession SessionWith(ChunkCollector chunks, Action<RerunOutputSessionOptions>? change = null)
    {
        var options = new RerunOutputSessionOptions
        {
            RrdPath = Path.Combine(Path.GetTempPath(), $"merge-{Guid.NewGuid():N}.rrd"),
            ShutdownTimeoutMilliseconds = 5000,
            RowDelayMilliseconds = LongerThanTheTest
        };
        change?.Invoke(options);
        return new RerunOutputSession(options, file =>
        {
            file.Dispose();
            File.Delete(options.RrdPath);
            return chunks;
        });
    }

    private static bool WriteFrame(RerunOutputSession session, string path, long frame)
        => session.WriteScalar(path, frame * 0.5, RerunTimelineSnapshot.Create(frame * 1_000_000, frame));

    private static RecordBatch ColumnsIn(EncodedRerunMessage chunk)
    {
        var arrow = Log.ArrowMsg.Parser.ParseFrom(chunk.RrdPayload);
        using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
        return reader.ReadNextRecordBatch();
    }

    private static int RowsWritten(ChunkCollector chunks) => chunks.Chunks.Sum(chunk => ColumnsIn(chunk).Length);

    private static void AssertNothingIsLost(RerunOutputDiagnostics counters)
        => Assert.Equal(counters.Queued, counters.Written + counters.Dropped + counters.QueueDepth);

    [Fact]
    public void SmallRowsShareAChunk()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks);
        for (var frame = 1; frame <= 50; frame++)
        {
            Assert.True(WriteFrame(session, "a", frame));
            Assert.True(WriteFrame(session, "b", frame));
        }
        session.Stop();

        Assert.True(chunks.Chunks.Count < 20, $"{chunks.Chunks.Count} chunks for 100 rows");
        foreach (var path in new[] { "a", "b" })
        {
            var values = chunks.Chunks.Select(ColumnsIn).Where(c => c.Schema.Metadata["rerun:entity_path"] == path)
                .SelectMany(c => ((DoubleArray)((ListArray)c.Column("Scalars:scalars")).Values).Values.ToArray());
            Assert.Equal(Enumerable.Range(1, 50).Select(frame => frame * 0.5), values);
        }
    }

    [Fact]
    public void WrittenCountsRows()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks);
        for (var frame = 1; frame <= 20; frame++) WriteFrame(session, "a", frame);
        session.Stop();

        Assert.Equal(20, session.Diagnostics.Queued);
        Assert.Equal(20, session.Diagnostics.Written);
        Assert.Equal(0, session.Diagnostics.QueueDepth);
        Assert.Equal(0, session.Diagnostics.QueueBytes);
        Assert.Equal(20, RowsWritten(chunks));
        AssertNothingIsLost(session.Diagnostics);
    }

    [Fact]
    public void WaitingRowsAreCountedAsQueued()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks);
        for (var frame = 1; frame <= 3; frame++) Assert.True(WriteFrame(session, "a", frame));
        // A static row is written at once. The rows before it wait for their neighbours.
        Assert.True(session.WriteScalar("static", 1, new RerunTimelineSnapshot()));
        Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.Written == 1, 5000));

        var counters = session.Diagnostics;
        AssertNothingIsLost(counters);
        Assert.Equal(3, counters.QueueDepth);
        Assert.True(counters.QueueBytes > 0);
    }

    [Fact]
    public void WaitingRowsAreWrittenWithoutFurtherInput()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks, options => options.RowDelayMilliseconds = 1);
        WriteFrame(session, "a", 1);

        Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.Written == 1, 5000));
        Assert.Equal(0, session.Diagnostics.QueueDepth);
    }

    [Fact]
    public void WaitingRowsNeverFillTheQueue()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks, options => options.MaximumQueueMessages = 4);
        for (var frame = 1; frame <= 40; frame++)
        {
            Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.QueueDepth < 4, 5000),
                $"row {frame} found the queue full of waiting rows");
            Assert.True(WriteFrame(session, "a", frame));
        }
        session.Stop();
        Assert.Equal(40, session.Diagnostics.Written);
    }

    [Fact]
    public void UnwrittenRowsCountAgainstTheLimit()
    {
        var chunks = new ChunkCollector();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        chunks.BeforeWrite = _ =>
        {
            entered.Set();
            release.Wait(5000);
        };
        using var session = SessionWith(chunks, options => options.MaximumQueueMessages = 8);
        for (var frame = 101; frame <= 103; frame++) Assert.True(WriteFrame(session, "a", frame));
        Assert.True(session.WriteScalar("static", 1, new RerunTimelineSnapshot()));
        Assert.True(entered.Wait(5000));

        var accepted = Enumerable.Range(1, 20).Count(frame => WriteFrame(session, "a", frame));
        Assert.Equal(5, accepted);
        Assert.Equal(15, session.Diagnostics.Dropped);
        release.Set();
        session.Stop();
        Assert.Equal(9, session.Diagnostics.Written);
    }

    [Fact]
    public void WaitingBytesNeverFillTheQueue()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks, options => options.MaximumQueueBytes = 100_000);
        var image = new byte[20_000];
        for (var frame = 1; frame <= 12; frame++)
        {
            Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.QueueBytes < 70_000, 5000),
                $"row {frame} found the queue full of waiting bytes");
            Assert.True(session.WriteEncodedImage("a", image, "image/png", RerunTimelineSnapshot.Create(frame, frame)));
        }
        session.Stop();
        Assert.Equal(12, session.Diagnostics.Written);
    }

    [Fact]
    public void UnwrittenBytesCountAgainstTheLimit()
    {
        var chunks = new ChunkCollector();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        chunks.BeforeWrite = _ =>
        {
            entered.Set();
            release.Wait(5000);
        };
        using var session = SessionWith(chunks, options => options.MaximumQueueBytes = 100_000);
        bool WriteImage(long frame) => session.WriteEncodedImage(
            "a", new byte[20_000], "image/png", RerunTimelineSnapshot.Create(frame, frame));
        Assert.True(WriteImage(101));
        Assert.True(WriteImage(102));
        Assert.True(session.WriteScalar("static", 1, new RerunTimelineSnapshot()));
        Assert.True(entered.Wait(5000));

        // Two images of about 22 kB wait already, so two more fit into 100 kB.
        Assert.Equal(2, Enumerable.Range(1, 10).Count(frame => WriteImage(frame)));
        release.Set();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LongMetadataCountsAgainstQueueByteLimit(bool isPath)
    {
        var chunks = new ChunkCollector();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        chunks.BeforeWrite = _ =>
        {
            entered.Set();
            release.Wait(5000);
        };
        using var session = SessionWith(chunks, options => options.MaximumQueueBytes = 100_000);
        Assert.True(session.WriteScalar("static", 1, new RerunTimelineSnapshot()));
        Assert.True(entered.Wait(5000));

        var name = new string('n', 20_000);
        var timelines = new RerunTimelineSnapshot(new[]
            { new RerunTimelineEntry(isPath ? "frame" : name, 1, RerunTimelineKind.Sequence) });
        Assert.InRange(Enumerable.Range(1, 10).Count(_ => session.WriteScalar(isPath ? name : "a", 1, timelines)), 1, 4);
        release.Set();
    }

    [Fact]
    public async System.Threading.Tasks.Task FailedWriteReleasesPendingMergedRows()
    {
        var chunks = new ChunkCollector { BeforeWrite = _ => throw new IOException("disk full") };
        using var session = SessionWith(chunks);
        for (var frame = 1; frame <= 3; frame++) Assert.True(WriteFrame(session, "a", frame));
        Assert.True(session.WriteScalar("static", 1, new RerunTimelineSnapshot()));
        await session.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("disk full", session.Diagnostics.LastError);

        chunks.BeforeWrite = null;
        var merger = (RerunRowMerger)typeof(RerunOutputSession).GetField(
            "_merger", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
        merger.WriteAll();
        Assert.Empty(chunks.Chunks);
    }

    [Fact]
    public void FlushWritesTheRowsBeingMerged()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks);
        for (var round = 1; round <= 5; round++)
        {
            for (var frame = 1; frame <= 3; frame++) WriteFrame(session, "a", round * 10 + frame);
            session.Flush();
            Assert.Equal(round * 3, session.Diagnostics.Written);
            Assert.Equal(round * 3, RowsWritten(chunks));
        }
    }

    [Fact]
    public void StopWritesTheRowsBeingMerged()
    {
        var chunks = new ChunkCollector();
        using var session = SessionWith(chunks);
        for (var entity = 0; entity < 30; entity++) WriteFrame(session, "entity" + entity, 1);
        session.Stop();

        Assert.Equal(30, chunks.Chunks.Count);
        Assert.Equal(30, session.Diagnostics.Written);
        Assert.False(session.Diagnostics.StopTimedOut);
    }

    [Fact]
    public async System.Threading.Tasks.Task RowsThatCannotBeWrittenInTimeAreCountedAsDropped()
    {
        var chunks = new ChunkCollector();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        chunks.BeforeWrite = _ =>
        {
            entered.Set();
            release.Wait(5000);
        };
        using var session = SessionWith(chunks, options => options.ShutdownTimeoutMilliseconds = 100);
        for (var entity = 0; entity < 10; entity++) WriteFrame(session, "entity" + entity, 1);
        session.Stop();
        Assert.True(entered.IsSet);
        release.Set();
        await session.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(session.Diagnostics.StopTimedOut);
        Assert.Equal(1, session.Diagnostics.Written);
        Assert.Equal(9, session.Diagnostics.Dropped);
        AssertNothingIsLost(session.Diagnostics);
    }

    [Fact]
    public void RowsOfAFailedWriteAreCountedAsDropped()
    {
        var chunks = new ChunkCollector { BeforeWrite = _ => throw new IOException("disk full") };
        using var session = SessionWith(chunks);
        for (var frame = 1; frame <= 5; frame++) WriteFrame(session, "a", frame);
        session.Stop();

        Assert.Equal(1, session.Diagnostics.Faulted);
        Assert.Equal("disk full", session.Diagnostics.LastError);
        Assert.Equal(0, session.Diagnostics.Written);
        AssertNothingIsLost(session.Diagnostics);
    }

    [Fact]
    public void RecordingWithMergedRowsHasACompleteIndex()
    {
        var path = Path.Combine(Path.GetTempPath(), $"merged-{Guid.NewGuid():N}.rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions { RrdPath = path, ShutdownTimeoutMilliseconds = 5000 }))
            {
                for (var frame = 1; frame <= 100; frame++) WriteFrame(session, "a", frame);
                session.Stop();
                Assert.Equal(100, session.Diagnostics.Written);
            }
            var file = RrdInspector.InspectFile(path);
            Assert.True(file.SawStreamFooter);
            Assert.InRange(file.ArrowMsgCount, 1, 20);
        }
        finally { File.Delete(path); }
    }
}
