// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.Transport.Grpc;
using Xunit;

public sealed partial class RerunDualOutputTests
{
    /// <summary>A file and a Viewer that take nothing until they are released, so that both queues run full.</summary>
    private sealed class StalledOutputs : IDisposable
    {
        private readonly string _path = Path.GetTempFileName();
        private readonly ManualResetEventSlim _disk = new();
        private readonly TaskCompletionSource _viewer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly RerunOutputSession Session;

        public StalledOutputs(Action<RerunOutputSessionOptions> change,
            RerunRecordingCompression compression = RerunRecordingCompression.None)
        {
            var options = DualSettings(_path);
            options.RecordingCompression = compression;
            change(options);
            var stream = new RecordingStream();
            var client = new RerunGrpcClient(RerunGrpcEndpoint.Default, maxQueueMessages: options.MaximumLiveQueueMessages,
                maxQueueBytes: options.MaximumLiveQueueBytes, maxSingleMessageBytes: options.MaximumLiveMessageBytes)
            {
                CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(stream)
            };
            var disk = new TestDisk { OnWrite = () => _disk.Wait(TimeSpan.FromSeconds(15)) };
            Session = new RerunOutputSession(options, _ => disk, client);
            Assert.True(SpinWait.SpinUntil(() => Session.Diagnostics.IsRunning
                && Session.LiveDiagnostics.LiveState == RerunLiveState.Connected, 5000));
            stream.Gate = _viewer.Task;
            Assert.True(Session.WriteScalar("first", 0, RerunTimelineSnapshot.Create(1, 1)));
            Assert.True(SpinWait.SpinUntil(() => Session.Diagnostics.QueueDepth == 0
                && Session.LiveDiagnostics.QueueDepth == 0, 5000));
        }

        public void Release()
        {
            _disk.Set();
            _viewer.TrySetResult();
        }

        public void Dispose()
        {
            Release();
            Session.Dispose();
            _disk.Dispose();
            File.Delete(_path);
        }
    }

    private static readonly RerunTimelineSnapshot PoseTime = RerunTimelineSnapshot.Create(2, 1);
    private static readonly long PoseRoom = RerunOutputSession.PoseBytes("unity_app", "arm".Length, PoseTime);

    private static RerunOutputs Arm(RerunOutputSession session, RerunOutputSession.ReservedRows? room = null,
        string path = "arm", RerunOutputs to = RerunOutputs.All)
        => session.WritePose(path, 1, 2, 3, 0, 0, 0, 1, PoseTime, to: to, room: room);

    [Fact]
    public async Task ReservedPosesFitWhileOtherThreadsFillTheQueues()
    {
        using var outputs = new StalledOutputs(options =>
        {
            options.ApplicationId = "unity_app";
            options.MaximumQueueMessages = options.MaximumLiveQueueMessages = 20;
        });
        var session = outputs.Session;
        using var room = session.Reserve(12, 12, PoseRoom);
        Assert.Equal(RerunOutputs.All, room.Outputs);
        using var stop = new CancellationTokenSource();
        var (inFile, inViewer) = (0, 0L);
        var others = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            for (var row = 0; !stop.IsCancellationRequested; row++)
                session.WriteScalar("filler", row, RerunTimelineSnapshot.Create(1, row));
        })).ToArray();
        Assert.True(SpinWait.SpinUntil(() => session.Diagnostics.Dropped > 0 && session.LiveDiagnostics.DroppedCount > 0, 5000));
        Assert.Equal(RerunOutputs.None, Arm(session));
        for (var i = 0; i < 12; i++)
        {
            Assert.Equal(RerunOutputs.All, Arm(session, room));
            inFile = Math.Max(inFile, session.Diagnostics.QueueDepth);
            inViewer = Math.Max(inViewer, session.LiveDiagnostics.QueueDepth);
        }
        Assert.Equal(RerunOutputs.None, Arm(session, room));
        stop.Cancel();
        await Task.WhenAll(others);
        Assert.Equal(20, inFile);
        Assert.Equal(20, inViewer);

        outputs.Release();
        Assert.True(SpinWait.SpinUntil(() => session.LiveDiagnostics.SentDataCount == session.LiveAccepted, 5000));
        session.Stop();
        Assert.Equal(session.Diagnostics.Queued, session.Diagnostics.Written);
    }

    [Theory]
    [InlineData("count")]
    [InlineData("bytes")]
    [InlineData("message")]
    public void ABatchThatDoesNotFitIsRefusedAsAWhole(string limit)
    {
        using var outputs = new StalledOutputs(options =>
        {
            options.ApplicationId = "unity_app";
            if (limit == "count") options.MaximumQueueMessages = options.MaximumLiveQueueMessages = 5;
            if (limit != "count") options.MaximumLiveQueueBytes = 6 * PoseRoom - 1;
            if (limit != "count") options.MaximumQueueBytes = 6 * PoseRoom - 1;
            if (limit == "message") options.MaximumLiveMessageBytes = PoseRoom - 1;
        });
        var session = outputs.Session;
        using (var large = session.Reserve(6, 6, PoseRoom))
        {
            Assert.Equal(RerunOutputs.None, large.Outputs);
            Assert.Equal(6, session.Diagnostics.Dropped);
            Assert.Equal(6, session.LiveDiagnostics.DroppedCount);
            Assert.Equal("Rerun output queue capacity was exceeded.", session.Diagnostics.LastError);
        }
        using var small = session.Reserve(5, 5, PoseRoom);
        Assert.Equal(limit == "message" ? RerunOutputs.File : RerunOutputs.All, small.Outputs);
        for (var i = 0; i < 5; i++) Assert.Equal(small.Outputs, Arm(session, small, to: small.Outputs));
        Assert.Equal(6, session.Diagnostics.Dropped);
    }

    [Fact]
    public void EachOutputReservesItsOwnRows()
    {
        using var outputs = new StalledOutputs(options =>
        {
            options.ApplicationId = "unity_app";
            options.MaximumQueueMessages = 2;
            options.MaximumLiveQueueMessages = 3;
        });
        using var room = outputs.Session.Reserve(3, 3, PoseRoom);
        Assert.Equal(RerunOutputs.Live, room.Outputs);
        using var none = outputs.Session.Reserve(0, 1, PoseRoom);
        Assert.Equal(RerunOutputs.None, none.Outputs);
        Assert.Equal(3, outputs.Session.Diagnostics.Dropped);
        using var file = outputs.Session.Reserve(2, 0, PoseRoom);
        Assert.Equal(RerunOutputs.File, file.Outputs);
        Assert.Equal(1, outputs.Session.LiveDiagnostics.DroppedCount);
    }

    [Fact]
    public void RoomThatIsNotUsedIsGivenBack()
    {
        using var outputs = new StalledOutputs(options =>
        {
            options.ApplicationId = "unity_app";
            options.MaximumQueueMessages = options.MaximumLiveQueueMessages = 4;
            options.MaximumQueueBytes = options.MaximumLiveQueueBytes = 4 * PoseRoom;
        });
        var session = outputs.Session;
        for (var i = 0; i < 10; i++)
        {
            using var room = session.Reserve(4, 4, PoseRoom);
            Assert.Equal(RerunOutputs.All, room.Outputs);
            Assert.Equal(RerunOutputs.None, Arm(session, room, path: ""));
        }
        var used = session.Reserve(4, 4, PoseRoom);
        Assert.Equal(RerunOutputs.All, Arm(session, used));
        used.Dispose();
        used.Dispose();
        using (var rest = session.Reserve(3, 3, PoseRoom)) Assert.Equal(RerunOutputs.All, rest.Outputs);
        using (var tooMany = session.Reserve(4, 4, PoseRoom)) Assert.Equal(RerunOutputs.None, tooMany.Outputs);

        var late = session.Reserve(3, 3, PoseRoom);
        outputs.Release();
        session.Stop();
        Assert.Equal(RerunOutputs.None, Arm(session, late));
        late.Dispose();
        using var afterwards = session.Reserve(1, 1, PoseRoom);
        Assert.Equal(RerunOutputs.None, afterwards.Outputs);
        Assert.Equal(2, session.Diagnostics.Written);
    }

    [Theory]
    [InlineData(RerunRecordingCompression.None)]
    [InlineData(RerunRecordingCompression.Lz4)]
    public void APoseNeverNeedsMoreThanItsRoom(RerunRecordingCompression compression)
    {
        var texts = new[] { "a", " ", "\n", "\u81c2", "\U0001F600", "\ud800" }
            .SelectMany(letter => new[] { 1, 37, 3000 }.Select(count => string.Concat(Enumerable.Repeat(letter, count))));
        foreach (var application in new[] { "a", new string('\u81c2', 500) })
        {
            using var outputs = new StalledOutputs(options => options.ApplicationId = application, compression);
            var session = outputs.Session;
            foreach (var text in texts)
            foreach (var path in new[] { text, RerunEntityPath.Child("world", text) })
            foreach (var timelines in new[] { 0, 1, 30 })
            {
                var time = new RerunTimelineSnapshot(Enumerable.Range(0, timelines).Select(i => new RerunTimelineEntry(
                    (text.Length > 100 ? text[..100] : text) + i, long.MinValue, (RerunTimelineKind)(i % 3))));
                var room = RerunOutputSession.PoseBytes(application, path.Length, time);
                var (file, live) = (session.Diagnostics.QueueBytes, session.LiveDiagnostics.QueuedBytes);
                if (session.WritePose(path, float.NaN, float.MaxValue, 1.1f, 0.1f, 0.2f, 0.3f, float.NegativeInfinity, time)
                    != RerunOutputs.All)
                {
                    Assert.True(string.IsNullOrWhiteSpace(path), session.Diagnostics.LastEncodingError);
                    continue;
                }
                Assert.InRange(session.Diagnostics.QueueBytes - file, 1, room);
                Assert.InRange(session.LiveDiagnostics.QueuedBytes - live, 1, room);
            }
        }
    }
}
