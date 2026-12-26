// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Transport.Grpc;
using Xunit;

public sealed class RerunDualOutputTests
{
    [Fact]
    public void ExplicitTimelinesKeepTheirTickAcrossCopies()
    {
        var snapshot = new RerunTimelineSnapshot(new[]
        {
            new RerunTimelineEntry("sim_time", 0, RerunTimelineKind.DurationNs),
            new RerunTimelineEntry("log_tick", 17, RerunTimelineKind.Sequence)
        });
        Assert.Equal(17, snapshot.GetLogTick());
        Assert.Equal(17, snapshot.Clone().GetLogTick());
        Assert.Equal(17, snapshot.ToEntries().Single(entry => entry.Name == "log_tick").Value);
    }

    private static RerunOutputSessionOptions DualSettings(string path) => new()
    {
        RrdPath = path,
        OutputMode = RerunOutputMode.FileAndLive,
        ShutdownTimeoutMilliseconds = 3000
    };

    private static RerunGrpcClient LocalSink(RecordingStream stream, int count = 4)
        => new(RerunGrpcEndpoint.Default, maxQueueMessages: count)
        {
            CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(stream)
        };

    [Fact]
    public void ReplayingStoreInfoIsNotReadyUntilTheNewStreamWritesIt()
    {
        var options = DualSettings(string.Empty);
        options.OutputMode = RerunOutputMode.LiveOnly;
        var first = new RecordingStream();
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new RecordingStream { Gate = resume.Task };
        int attempts = 0;
        var client = new RerunGrpcClient(RerunGrpcEndpoint.Default, reconnectDelayMs: 10)
        {
            CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(
                Interlocked.Increment(ref attempts) == 1 ? first : second)
        };
        using var session = new RerunOutputSession(options, null, client);
        Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.SentStoreInfoCount == 1, 5000));
        first.Gate = Task.FromException(new IOException("viewer exited"));
        Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        try
        {
            Assert.True(SpinWait.SpinUntil(() => second.Calls > 0, 5000));
            var stats = session.LiveDiagnostics;
            Assert.Equal(RerunLiveState.Reconnecting, stats.LiveState);
            Assert.Contains("viewer exited", stats.LastError);
            Assert.Equal(1, session.LiveUnsent);
            Assert.Equal(1, stats.SentStoreInfoCount);
        }
        finally { resume.SetResult(); }
        Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.LiveState == RerunLiveState.Connected, 5000));
        Assert.Equal(2, session.LiveDiagnostics.SentStoreInfoCount);
        Assert.Empty(session.LiveDiagnostics.LastError);
    }

    private sealed class TestDisk : IRerunBackend
    {
        public Action? OnWrite;
        public Action? OnFlush;
        public int ShutdownCalls;
        public void Initialize(RerunRuntime runtime) { }
        public void Write(EncodedRerunMessage message)
        {
            if (!message.IsStoreInfo) OnWrite?.Invoke();
        }
        public void Flush() => OnFlush?.Invoke();
        public void Shutdown() => Interlocked.Increment(ref ShutdownCalls);
    }

    [Fact]
    public async Task StalledDiskWriteCannotHoldLiveOrPreventShutdownAfterFlushFault()
    {
        var path = Path.GetTempFileName();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var disk = new TestDisk
        {
            OnWrite = () =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            },
            OnFlush = () => throw new IOException("flush failed")
        };
        var options = DualSettings(path);
        options.ShutdownTimeoutMilliseconds = 150;
        options.MaximumQueueMessages = 1;
        using var session = new RerunOutputSession(options, _ => disk, LocalSink(new RecordingStream()));
        try
        {
            Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(10, 1)));
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(session.WriteScalar("value", 2, RerunTimelineSnapshot.Create(20, 2)));
            Assert.True(session.WriteScalar("value", 3, RerunTimelineSnapshot.Create(30, 3)));
            Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.SentDataCount == 3, 5000));
            Assert.Equal(1, session.Diagnostics.Dropped);
            await Task.Delay(2100);
            var timer = Stopwatch.StartNew();
            session.Stop();
            Assert.True(timer.ElapsedMilliseconds < 1500);
            Assert.True(session.Diagnostics.StopTimedOut);
            Assert.Equal(0, disk.ShutdownCalls);
        }
        finally
        {
            release.Set();
            await session.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));
            File.Delete(path);
        }
        Assert.Equal(1, disk.ShutdownCalls);
        Assert.Equal(2, session.Diagnostics.Dropped);
        Assert.Equal(1, session.Diagnostics.Written);
        Assert.Equal("flush failed", session.Diagnostics.LastError);
    }

    private sealed class RecordingStream : RerunGrpcClient.IWriteStreamAdapter
    {
        public int Calls;
        public Task Gate = Task.CompletedTask;
        public Task WriteAsync(Rerun.SdkComms.V1Alpha1.WriteMessagesRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Gate.WaitAsync(ct);
        }
        public Task CompleteAsync() => Task.CompletedTask;
        public Task ResponseAsync => Task.CompletedTask;
        void IDisposable.Dispose() { }
    }

    [Fact]
    public async Task SlowDiskStartupCannotBlockLiveAndStopStaysBounded()
    {
        var path = Path.GetTempFileName();
        var stream = new RecordingStream();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var options = DualSettings(path);
        options.MaximumQueueMessages = 1;
        options.ShutdownTimeoutMilliseconds = 150;
        var startup = Task.Run(() => new RerunOutputSession(options, file =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            return new RrdRerunBackend(new RrdWriter(file));
        }, LocalSink(stream)));
        RerunOutputSession? session = null;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            session = await startup.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(session.IsRunning);
            Assert.False(session.Diagnostics.IsRunning);
            for (var i = 1; i <= 2; i++)
                Assert.True(session.WriteScalar("sensor", i, RerunTimelineSnapshot.Create(11, i)));
            Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.SentDataCount == 2, 5000));
            Assert.Equal(3, stream.Calls);
            Assert.Equal(1, session.Diagnostics.Dropped);
            var timer = Stopwatch.StartNew();
            session.Stop();
            Assert.True(timer.ElapsedMilliseconds < 1500);
            Assert.True(session.Diagnostics.StopTimedOut);
            Assert.False(session.WriteScalar("sensor", 3, RerunTimelineSnapshot.Create(12, 3)));
        }
        finally
        {
            release.Set();
            session ??= await startup;
            session.Dispose();
            await session.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));
            File.Delete(path);
        }
    }

    [Fact]
    public void BlockedLiveQueueDoesNotDropFileRowsAndCountsUnsentData()
    {
        var path = Path.GetTempFileName();
        var stream = new RecordingStream();
        var options = DualSettings(path);
        options.ShutdownTimeoutMilliseconds = 300;
        try
        {
            using var session = new RerunOutputSession(options, null, LocalSink(stream, 1));
            Assert.True(SpinWait.SpinUntil(
                () => session.LiveDiagnostics.LiveState == RerunLiveState.Connected, 5000));
            stream.Gate = Task.Delay(Timeout.Infinite);
            Assert.True(session.WriteScalar("sensor", 0, RerunTimelineSnapshot.Create(12, 9)));
            Assert.True(SpinWait.SpinUntil(() => stream.Calls == 2, 5000));
            for (var i = 1; i <= 3; i++)
                Assert.True(session.WriteScalar("sensor", i, RerunTimelineSnapshot.Create(12, i)));
            Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.Written == 4, 5000));
            Assert.Equal(2, session.LiveDiagnostics.DroppedCount);
            session.Stop();
            Assert.True(session.LiveStopTimedOut);
            Assert.Equal(3, session.LiveDiagnostics.DroppedCount);
            Assert.Equal(0, session.LiveDiagnostics.QueuedBytes);
            Assert.Equal(0, session.Diagnostics.Dropped);
            Assert.Equal(4, RrdInspector.InspectFile(path).ArrowMsgCount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ARowCanBeSentAgainToTheOutputThatHadNoRoom()
    {
        var path = Path.GetTempFileName();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new RecordingStream { Gate = release.Task };
        try
        {
            using var session = new RerunOutputSession(DualSettings(path), null, LocalSink(stream, 1));
            Assert.True(SpinWait.SpinUntil(() => stream.Calls == 1, 5000));
            Assert.True(session.WriteScalar("sensor", 0, RerunTimelineSnapshot.Create(1, 1)));
            Assert.Equal(RerunOutputs.File, EmptyCloud(RerunOutputs.All));
            Assert.Equal(RerunOutputs.None, EmptyCloud(RerunOutputs.Live));
            Assert.Equal(2, session.LiveDiagnostics.DroppedCount);
            Assert.Equal(0, session.Diagnostics.Dropped);

            release.SetResult();
            Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.SentDataCount == 1, 5000));
            Assert.Equal(RerunOutputs.Live, EmptyCloud(RerunOutputs.Live));
            Assert.Equal(RerunOutputs.All, session.RunningOutputs);
            session.Stop();
            Assert.Equal(RerunOutputs.None, session.RunningOutputs);
            Assert.Equal(2, session.Diagnostics.Written);
            Assert.Equal(2, session.LiveDiagnostics.SentDataCount);

            RerunOutputs EmptyCloud(RerunOutputs to) => session.WritePointBatch(
                "cloud", Array.Empty<RerunPoint3D>(), RerunTimelineSnapshot.Create(1, 2), to);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void PromisedPosesAreTakenEvenIfBothQueuesAreFullByThen()
    {
        var path = Path.GetTempFileName();
        var viewer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new RecordingStream { Gate = viewer.Task };
        using var released = new ManualResetEventSlim();
        var disk = new TestDisk { OnWrite = () => released.Wait(TimeSpan.FromSeconds(15)) };
        var options = DualSettings(path);
        options.MaximumQueueMessages = 2;
        try
        {
            using var session = new RerunOutputSession(options, _ => disk, LocalSink(stream, 2));
            Assert.True(SpinWait.SpinUntil(() => stream.Calls == 1, 5000));
            Assert.Equal(RerunOutputs.All, session.PromisePoses(3));
            var rows = 0;
            while (session.WriteScalar("filler", rows, RerunTimelineSnapshot.Create(1, rows))) rows++;
            Assert.Equal(RerunOutputs.None, Pose(isPromised: false));
            for (var i = 0; i < 3; i++) Assert.Equal(RerunOutputs.All, Pose(isPromised: true));

            var (missing, unsent) = (session.Diagnostics.Dropped, session.LiveDiagnostics.DroppedCount);
            Assert.Equal(RerunOutputs.None, session.PromisePoses(5));
            Assert.Equal(missing + 5, session.Diagnostics.Dropped);
            Assert.Equal(unsent + 5, session.LiveDiagnostics.DroppedCount);

            released.Set();
            viewer.SetResult();
            Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.SentDataCount == session.LiveAccepted, 5000));
            session.Stop();
            Assert.Equal(session.Diagnostics.Queued, session.Diagnostics.Written);
            Assert.Equal(RerunOutputs.None, session.PromisePoses(1));

            RerunOutputs Pose(bool isPromised) => session.WritePose("arm", 1, 2, 3, 0, 0, 0, 1,
                RerunTimelineSnapshot.Create(2, 1), isPromised: isPromised);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedOutputIsNotRunning(bool isFile)
    {
        var path = Path.GetTempFileName();
        var options = DualSettings(path);
        if (!isFile) options.GrpcEndpoint = "invalid";
        try
        {
            using var session = isFile
                ? new RerunOutputSession(options, _ => throw new IOException("disk full"), LocalSink(new RecordingStream()))
                : new RerunOutputSession(options);
            var other = isFile ? RerunOutputs.Live : RerunOutputs.File;
            Assert.True(SpinWait.SpinUntil(() => session.RunningOutputs == other, 5000));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InvalidEndpointIsIsolatedFromHealthyFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            var options = DualSettings(path);
            options.GrpcEndpoint = "invalid";
            using var session = new RerunOutputSession(options);
            Assert.True(session.IsRunning);
            Assert.Equal(RerunLiveState.Failed, session.LiveDiagnostics.LiveState);
            Assert.True(session.WriteScalar("sensor", 4, RerunTimelineSnapshot.Create(123, 1)));
            session.Stop();
            Assert.Equal(1, session.Diagnostics.Written);
            Assert.Equal(1, session.LiveDiagnostics.DroppedCount);
            Assert.True(RrdInspector.InspectFile(path).SawStreamFooter);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void LiveOnlyNeedsNoPathAndRejectsBeforeReadingPointsOnceFull()
    {
        var options = DualSettings(string.Empty);
        options.ShutdownTimeoutMilliseconds = 200;
        options.OutputMode = RerunOutputMode.LiveOnly;
        var stream = new RecordingStream { Gate = Task.Delay(Timeout.Infinite) };
        using var session = new RerunOutputSession(options, null, LocalSink(stream, 1));
        Assert.True(SpinWait.SpinUntil(() => stream.Calls == 1, 5000));
        Assert.True(session.WriteScalar("sensor", 1, RerunTimelineSnapshot.Create(1, 1)));
        Assert.False(session.WritePoints3D("sensor", new ForbiddenReturns(), RerunTimelineSnapshot.Create(2, 2)));
        Assert.Equal(1, session.LiveDiagnostics.DroppedCount);
        Assert.Equal(0, session.Diagnostics.Faulted);
        Assert.Equal(0, session.Diagnostics.Queued);
        session.Stop();
        Assert.False(session.IsRunning);
    }

    [Fact]
    public void DiskFaultDoesNotRetireLiveAndNoRetryRetiresAFailedStream()
    {
        var path = Path.GetTempFileName();
        var options = DualSettings(path);
        try
        {
            using var session = new RerunOutputSession(options, _ => throw new IOException("disk full"),
                LocalSink(new RecordingStream()));
            Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.Faulted == 1, 5000));
            Assert.True(session.IsRunning);
            Assert.True(session.WriteScalar("sensor", 1, RerunTimelineSnapshot.Create(4, 1)));
            Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.SentDataCount == 1, 5000));
            Assert.Equal(1, session.Diagnostics.Dropped);
            Assert.Equal("disk full", session.Diagnostics.LastError);
            Assert.Equal(1, session.LiveAccepted);
            session.Stop();
            Assert.False(session.IsRunning);

            options.OutputMode = RerunOutputMode.LiveOnly;
            var failed = new RerunGrpcClient(RerunGrpcEndpoint.Default, reconnect: false)
            {
                CustomStreamFactory = (_, _) => throw new IOException("offline")
            };
            using var next = new RerunOutputSession(options, null, failed);
            Assert.True(SpinWait.SpinUntil(() => next.LiveDiagnostics.LiveState == RerunLiveState.Failed, 5000));
            Assert.False(next.IsRunning);
            Assert.False(next.WriteScalar("sensor", 2, RerunTimelineSnapshot.Create(5, 2)));
            Assert.Equal(0, next.LiveDiagnostics.ReconnectCount);
            Assert.Equal(1, next.LiveDiagnostics.DroppedCount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SharedEncodingFaultDoesNotFaultFileSinkBeforeOrAfterStartup()
    {
        var path = Path.GetTempFileName();
        var options = DualSettings(path);
        using var openStarted = new ManualResetEventSlim(false);
        using var allowOpen = new ManualResetEventSlim(false);
        var stream = new RecordingStream();
        try
        {
            using var session = new RerunOutputSession(
                options,
                fileStream =>
                {
                    openStarted.Set();
                    Assert.True(allowOpen.Wait(5000));
                    return new Unity.RerunSDK.IO.Rrd.RrdRerunBackend(
                        new Unity.RerunSDK.IO.Rrd.RrdWriter(fileStream));
                },
                LocalSink(stream, 8));

            Assert.True(openStarted.Wait(5000));
            Assert.False(session.Diagnostics.IsRunning);
            Assert.False(session.WritePoints3D("cloud", new ThrowingPoints(), RerunTimelineSnapshot.Create(10, 1)));
            var duringStartup = session.Diagnostics;
            Assert.False(duringStartup.IsFaulted);
            Assert.Equal(0, duringStartup.Faulted);
            Assert.Equal(1, duringStartup.EncodingFaulted);
            Assert.Contains("Shared encode boom", duringStartup.LastEncodingError);

            allowOpen.Set();
            Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.IsRunning, 5000));
            Assert.False(session.WritePoints3D("cloud", new ThrowingPoints(), RerunTimelineSnapshot.Create(11, 2)));
            var whileRunning = session.Diagnostics;
            Assert.True(whileRunning.IsRunning);
            Assert.False(whileRunning.IsFaulted);
            Assert.Equal(0, whileRunning.Faulted);
            Assert.Equal(2, whileRunning.EncodingFaulted);

            Assert.True(session.WriteScalar("sensor", 7, RerunTimelineSnapshot.Create(12, 3)));
            Assert.True(SpinWait.SpinUntil(
                () => session.Diagnostics.Written == 1 && session.LiveDiagnostics.SentDataCount == 1, 5000));

            session.Stop();
            var afterStop = session.Diagnostics;
            Assert.False(afterStop.IsFaulted);
            Assert.Equal(0, afterStop.Faulted);
            Assert.Equal(2, afterStop.EncodingFaulted);
            Assert.Equal(1, afterStop.Written);
            Assert.True(RrdInspector.InspectFile(path).SawStreamFooter);
        }
        finally
        {
            allowOpen.Set();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class ThrowingPoints : IReadOnlyList<RerunPoint3DValue>
    {
        public int Count => 1;
        public RerunPoint3DValue this[int index] => throw new InvalidDataException("Shared encode boom.");
        public IEnumerator<RerunPoint3DValue> GetEnumerator() => throw new InvalidDataException("Shared encode boom.");
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ForbiddenReturns : IReadOnlyList<RerunPoint3DValue>
    {
        public int Count => 2;
        public RerunPoint3DValue this[int index] => throw new InvalidOperationException();
        public IEnumerator<RerunPoint3DValue> GetEnumerator() => throw new InvalidOperationException();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
