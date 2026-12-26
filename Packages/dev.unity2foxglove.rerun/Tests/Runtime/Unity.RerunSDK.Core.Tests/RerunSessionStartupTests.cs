// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Rerun.SdkComms.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Transport.Grpc;
using Xunit;
using LogMsgCase = Rerun.LogMsg.V1Alpha1.LogMsg.MsgOneofCase;

public sealed class RerunSessionStartupTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"rerun-startup-{Guid.NewGuid():N}.rrd");

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(
            Path.GetTempPath(), Path.GetFileNameWithoutExtension(_path) + "*.rrd"))
            File.Delete(file);
    }

    [Fact]
    public void SlowFileOpenDoesNotBlockTheCaller()
    {
        using var release = new ManualResetEventSlim();
        var clock = Stopwatch.StartNew();
        using var session = new RerunOutputSession(StartupSettings(RerunOutputMode.FileOnly), file =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return new RrdRerunBackend(new RrdWriter(file));
        });
        try
        {
            Assert.True(clock.ElapsedMilliseconds < 500, $"Construction took {clock.ElapsedMilliseconds} ms.");
            Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        }
        finally { release.Set(); }
        session.Stop();
        Assert.Equal(1, session.Diagnostics.Written);
        Assert.Equal(1, RrdInspector.InspectFile(_path).ArrowMsgCount);
    }

    [Fact]
    public void UnwritableFileIsReportedAfterStartup()
    {
        File.WriteAllText(_path, "a file, not a folder");
        var options = StartupSettings(RerunOutputMode.FileOnly);
        options.RrdPath = Path.Combine(_path, "recording.rrd");
        using var session = new RerunOutputSession(options);
        Assert.True(SpinWait.SpinUntil(() => !session.IsRunning, 5000));
        Assert.Equal(1, session.Diagnostics.Faulted);
        Assert.NotEmpty(session.Diagnostics.LastError);
        Assert.False(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
    }

    [Fact]
    public void RecordingsWithTheSameNameAreAllKept()
    {
        var options = StartupSettings(RerunOutputMode.FileOnly);
        options.KeepExistingFiles = true;
        var finished = new RerunOutputSession(options);
        Assert.True(finished.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        finished.Stop();
        var finishedBytes = File.ReadAllBytes(_path);

        using var second = new RerunOutputSession(options);
        using var third = new RerunOutputSession(options);
        Assert.True(second.WriteScalar("value", 2, RerunTimelineSnapshot.Create(2, 2)));
        Assert.True(third.WriteScalar("value", 3, RerunTimelineSnapshot.Create(3, 3)));
        second.Stop();
        third.Stop();

        Assert.Equal(_path, finished.FilePath);
        Assert.Equal(finishedBytes, File.ReadAllBytes(_path));
        var numbered = Path.ChangeExtension(_path, null);
        Assert.Equal(new[] { numbered + "_2.rrd", numbered + "_3.rrd" },
            new[] { second.FilePath, third.FilePath }.OrderBy(path => path, StringComparer.Ordinal));
        Assert.Equal(1, RrdInspector.InspectFile(second.FilePath).ArrowMsgCount);
        Assert.Equal(1, RrdInspector.InspectFile(third.FilePath).ArrowMsgCount);
    }

    [Fact]
    public void ExplicitPathIsReplaced()
    {
        File.WriteAllText(_path, "older content");
        using var session = new RerunOutputSession(StartupSettings(RerunOutputMode.FileOnly));
        Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        session.Stop();
        Assert.Equal(_path, session.FilePath);
        Assert.Equal(1, RrdInspector.InspectFile(_path).ArrowMsgCount);
    }

    [Fact]
    public void InvalidRecordingFolderDoesNotStopLiveOutput()
    {
        var stream = new MessageOrderStream();
        var options = StartupSettings(RerunOutputMode.FileAndLive);
        options.RrdPath = RerunRecordingPath.Build(
            "bad\0folder", "run", Path.GetTempPath(), Path.GetTempPath(), DateTime.UtcNow);
        using var session = new RerunOutputSession(options, null, ScriptedClient(null, stream));
        Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.IsFaulted, 5000));
        Assert.True(session.IsRunning);
        Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        Assert.True(SpinWait.SpinUntil(() => stream.Received.Count == 2, 5000));
        Assert.Equal(new[] { "SetStoreInfo", "Scalars" }, stream.Received);
        Assert.NotEmpty(session.Diagnostics.LastError);
    }

    [Fact]
    public void LiveStreamWaitsForThePreparedEndpoint()
    {
        using var release = new ManualResetEventSlim();
        var stream = new MessageOrderStream();
        var client = ScriptedClient(_ =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return RerunGrpcEndpoint.Default;
        }, stream);
        var options = StartupSettings(RerunOutputMode.LiveOnly);
        options.WriteViewCoordinates = true;
        using var session = new RerunOutputSession(options, null, client);
        try
        {
            Assert.True(SpinWait.SpinUntil(
                () => session.LiveDiagnostics.LiveState == RerunLiveState.LaunchingViewer, 5000));
            Assert.True(session.IsRunning);
            Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
            Assert.Empty(stream.Received);
        }
        finally { release.Set(); }
        Assert.True(SpinWait.SpinUntil(() => stream.Received.Count == 3, 5000));
        Assert.Equal(new[] { "SetStoreInfo", "ViewCoordinates", "Scalars" }, stream.Received);
        Assert.Equal(1, session.LiveDiagnostics.SentDataCount);
    }

    [Fact]
    public void FailedPreparationKeepsTheFile()
    {
        var calls = 0;
        var client = ScriptedClient(_ =>
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("Viewer missing");
        }, new MessageOrderStream());
        using var session = new RerunOutputSession(StartupSettings(RerunOutputMode.FileAndLive), null, client);
        Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.LiveState == RerunLiveState.Failed, 5000));
        Assert.Equal("Viewer missing", session.LiveDiagnostics.LastError);
        Assert.True(session.IsRunning);
        Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        session.Stop();
        Assert.Equal(1, calls);
        Assert.Equal(1, session.Diagnostics.Written);
    }

    [Fact]
    public void StopCancelsPreparation()
    {
        using var entered = new ManualResetEventSlim();
        using var ended = new ManualResetEventSlim();
        var cancelled = false;
        var stream = new MessageOrderStream();
        var client = ScriptedClient(token =>
        {
            entered.Set();
            cancelled = token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
            ended.Set();
            token.ThrowIfCancellationRequested();
            return RerunGrpcEndpoint.Default;
        }, stream);
        using var session = new RerunOutputSession(StartupSettings(RerunOutputMode.LiveOnly), null, client);
        Assert.True(entered.Wait(5000));
        var clock = Stopwatch.StartNew();
        session.Stop();
        Assert.True(clock.ElapsedMilliseconds < 1000, $"Stop took {clock.ElapsedMilliseconds} ms.");
        Assert.True(ended.Wait(5000));
        Assert.True(cancelled);
        Assert.False(session.LiveStopTimedOut);
        Assert.Equal(RerunLiveState.Disconnected, session.LiveDiagnostics.LiveState);
        Assert.Empty(stream.Received);
    }

    [Fact]
    public void StopDoesNotWaitForAPreparationStepThatIsStillRunning()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var client = ScriptedClient(_ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return RerunGrpcEndpoint.Default;
        }, new MessageOrderStream());
        using var session = new RerunOutputSession(StartupSettings(RerunOutputMode.LiveOnly), null, client);
        try
        {
            Assert.True(entered.Wait(5000));
            var clock = Stopwatch.StartNew();
            session.Stop();
            Assert.True(clock.ElapsedMilliseconds < 1000, $"Stop took {clock.ElapsedMilliseconds} ms.");
            Assert.False(session.LiveStopTimedOut);
        }
        finally { release.Set(); }
    }

    [Fact]
    public void PreparationCanUseItsTokenUntilItEnds()
    {
        using var entered = new ManualResetEventSlim();
        using var stopped = new ManualResetEventSlim();
        using var ended = new ManualResetEventSlim();
        var cancelled = false;
        Exception? problem = null;
        var client = ScriptedClient(token =>
        {
            entered.Set();
            stopped.Wait(TimeSpan.FromSeconds(10));
            problem = Record.Exception(() => cancelled = token.WaitHandle.WaitOne(0));
            ended.Set();
            return RerunGrpcEndpoint.Default;
        }, new MessageOrderStream());
        using var session = new RerunOutputSession(StartupSettings(RerunOutputMode.LiveOnly), null, client);
        Assert.True(entered.Wait(5000));
        session.Stop();
        stopped.Set();
        Assert.True(ended.Wait(5000));
        Assert.Null(problem);
        Assert.True(cancelled);
    }

    [Theory]
    [InlineData("SetStoreInfo")]
    [InlineData("ViewCoordinates")]
    public void OpeningMessageWithoutAnAnswerCountsAsAWriteTimeout(string stalled)
    {
        var stream = new MessageOrderStream { StallOn = stalled };
        var client = new RerunGrpcClient(RerunGrpcEndpoint.Default, connectTimeoutMs: 50, reconnect: false)
        {
            CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(stream)
        };
        var options = StartupSettings(RerunOutputMode.LiveOnly);
        options.WriteViewCoordinates = true;
        using var session = new RerunOutputSession(options, null, client);
        Assert.True(SpinWait.SpinUntil(() => !session.IsRunning, 5000));
        Assert.Contains("no answer within 50 ms", session.LiveDiagnostics.LastError);
        Assert.Equal(1, session.LiveDiagnostics.WriteTimeoutCount);
    }

    [Fact]
    public void StopIsQuickWhenNothingListens()
    {
        var closedPort = new TcpListener(IPAddress.Loopback, 0);
        closedPort.Start();
        var port = ((IPEndPoint)closedPort.LocalEndpoint).Port;
        closedPort.Stop();
        var options = StartupSettings(RerunOutputMode.LiveOnly);
        options.GrpcEndpoint = $"rerun+http://127.0.0.1:{port}/proxy";
        using var session = new RerunOutputSession(options);
        Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        Thread.Sleep(200);
        var clock = Stopwatch.StartNew();
        session.Stop();
        Assert.True(clock.ElapsedMilliseconds < 1000, $"Stop took {clock.ElapsedMilliseconds} ms.");
        Assert.Equal(0, session.LiveDiagnostics.SentDataCount);
    }

    [Fact]
    public void EveryNewStreamStartsWithViewCoordinates()
    {
        var first = new MessageOrderStream { FailOn = "Scalars" };
        var second = new MessageOrderStream();
        var options = StartupSettings(RerunOutputMode.FileAndLive);
        options.WriteViewCoordinates = true;
        using var session = new RerunOutputSession(options, null, ScriptedClient(null, first, second));
        Assert.True(session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        Assert.True(SpinWait.SpinUntil(() => second.Received.Count == 2, 5000));
        Assert.Equal(new[] { "SetStoreInfo", "ViewCoordinates" }, second.Received);
        session.Stop();
        Assert.Equal(2, RrdInspector.InspectFile(_path).ArrowMsgCount);
        Assert.Equal(1, session.Diagnostics.Written);
    }

    [Theory]
    [InlineData(RerunOutputMode.FileAndLive, true)]
    [InlineData(RerunOutputMode.LiveOnly, false)]
    public void PlaintextRemoteEndpointIsRefusedWithoutStoppingTheFile(RerunOutputMode mode, bool keepsRunning)
    {
        var options = StartupSettings(mode);
        options.GrpcEndpoint = "rerun+http://10.0.0.5:9876/proxy";
        using var session = new RerunOutputSession(options);
        Assert.Equal(RerunLiveState.Failed, session.LiveDiagnostics.LiveState);
        Assert.Contains("Plaintext live transport", session.LiveDiagnostics.LastError);
        Assert.Equal(keepsRunning, session.IsRunning);
        Assert.Equal(keepsRunning, session.WriteScalar("value", 1, RerunTimelineSnapshot.Create(1, 1)));
        session.Stop();
        Assert.Equal(keepsRunning ? 1 : 0, session.Diagnostics.Written);
        if (keepsRunning) Assert.True(RrdInspector.InspectFile(_path).SawStreamFooter);
    }

    [Fact]
    public void UnreachableViewerIsNamedWhileTheClientKeepsTrying()
    {
        var options = StartupSettings(RerunOutputMode.LiveOnly);
        var client = new RerunGrpcClient(RerunGrpcEndpoint.Default, reconnectDelayMs: 50)
        {
            CustomStreamFactory = (_, _) => throw new IOException("refused")
        };
        using var session = new RerunOutputSession(options, null, client);
        Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.ReconnectCount > 2, 5000));
        Assert.True(session.IsRunning);
        Assert.Equal(RerunLiveState.Reconnecting, session.LiveDiagnostics.LiveState);
        Assert.Equal("Could not reach the Rerun Viewer at http://127.0.0.1:9876/proxy (refused).",
            session.LiveDiagnostics.LastError);
    }

    [Fact]
    public void RowsWaitUntilAViewerAnswers()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var options = StartupSettings(RerunOutputMode.LiveOnly);
        options.GrpcEndpoint = $"rerun+http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}/proxy";
        options.ConnectTimeoutMilliseconds = 200;
        options.ReconnectDelayMilliseconds = 50;
        using var session = new RerunOutputSession(options);
        for (var row = 0; row < 5; row++)
            Assert.True(session.WriteScalar("metrics/waiting", row, new RerunTimelineSnapshot()));

        Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.ReconnectCount > 1, 5000));
        var live = session.LiveDiagnostics;
        Assert.Equal(RerunLiveState.Reconnecting, live.LiveState);
        Assert.Equal(0, live.SentDataCount);
        Assert.Equal(6, live.QueueDepth); // The rows and the recording header.
        Assert.StartsWith("Could not reach the Rerun Viewer at ", live.LastError);
        var stop = Stopwatch.StartNew();
        session.Stop();
        Assert.True(stop.ElapsedMilliseconds < 1000, $"Stop took {stop.ElapsedMilliseconds} ms");
    }

    private RerunOutputSessionOptions StartupSettings(RerunOutputMode mode) => new()
    {
        ApplicationId = "startup",
        OutputMode = mode,
        RrdPath = mode == RerunOutputMode.LiveOnly ? string.Empty : _path,
        ShutdownTimeoutMilliseconds = 3000
    };

    private static RerunGrpcClient ScriptedClient(
        Func<CancellationToken, RerunGrpcEndpoint>? prepare, params MessageOrderStream[] streams)
    {
        var opened = -1;
        return new RerunGrpcClient(RerunGrpcEndpoint.Default, reconnectDelayMs: 50, prepareEndpoint: prepare)
        {
            CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(
                streams[Math.Min(Interlocked.Increment(ref opened), streams.Length - 1)])
        };
    }

    private sealed class MessageOrderStream : RerunGrpcClient.IWriteStreamAdapter
    {
        internal readonly ConcurrentQueue<string> Received = new();
        internal string? FailOn;
        internal string? StallOn;

        public Task WriteAsync(WriteMessagesRequest request, CancellationToken ct)
        {
            var kind = Describe(request.LogMsg);
            if (kind == FailOn) throw new IOException("stream closed");
            if (kind == StallOn) return Task.Delay(Timeout.Infinite, ct);
            Received.Enqueue(kind);
            return Task.CompletedTask;
        }

        public Task CompleteAsync() => Task.CompletedTask;
        public Task ResponseAsync => Task.CompletedTask;
        void IDisposable.Dispose() { }

        private static string Describe(Rerun.LogMsg.V1Alpha1.LogMsg message)
        {
            if (message.MsgCase != LogMsgCase.ArrowMsg) return message.MsgCase.ToString();
            using var table = new Apache.Arrow.Ipc.ArrowStreamReader(message.ArrowMsg.Payload.ToByteArray());
            return table.Schema.FieldsList.Any(field => field.Name.Contains("ViewCoordinates"))
                ? "ViewCoordinates"
                : "Scalars";
        }
    }
}
