// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using Xunit;

/// <summary>Runs alone, because it occupies the whole thread pool.</summary>
[CollectionDefinition(nameof(RerunBusyThreadPoolTests), DisableParallelization = true)]
[Collection(nameof(RerunBusyThreadPoolTests))]
public sealed class RerunBusyThreadPoolTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    public void TakenPortIsRecognizedWhileTheThreadPoolIsBusy(string host)
    {
        using var other = new TcpListener(IPAddress.Parse(host), 0);
        other.Start();
        var port = ((IPEndPoint)other.LocalEndpoint).Port;
        var launcher = new RerunViewerLauncher(
            _ => throw new InvalidOperationException("A Viewer was started."), (_, _, _) => false, () => null);
        var request = new RerunViewerRequest
        {
            Endpoint = RerunGrpcEndpoint.Parse($"rerun+http://{host}:{port}/proxy"),
            ExecutablePath = "rerun",
            AutoLaunch = true,
            AllowAttach = true
        };

        using var release = new ManualResetEventSlim();
        ThreadPool.GetMinThreads(out var threads, out _);
        var started = 0;
        var busy = Enumerable.Range(0, threads + 64).Select(_ => Task.Run(() =>
        {
            Interlocked.Increment(ref started);
            release.Wait();
        })).ToArray();
        try
        {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref started) >= threads, 10000));
            var error = Assert.Throws<InvalidOperationException>(
                () => launcher.EnsureReady(request, CancellationToken.None));
            Assert.StartsWith($"Port {port} is used by another program.", error.Message);
        }
        finally
        {
            release.Set();
            Task.WaitAll(busy);
        }
    }
}
