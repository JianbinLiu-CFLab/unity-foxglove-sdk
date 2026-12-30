// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using Xunit;

public sealed class RerunViewerLauncherTests : IDisposable
{
    private readonly string _bin = Directory.CreateTempSubdirectory("rerun-launcher-").FullName;
    private readonly string _command;
    private readonly List<ProcessStartInfo> _started = new();
    private readonly List<Process> _processes = new();

    public RerunViewerLauncherTests()
    {
        _command = Path.Combine(_bin, OperatingSystem.IsWindows() ? "rerun.exe" : "rerun");
        File.WriteAllText(_command, "");
        ForgetViewer();
    }

    public void Dispose()
    {
        ForgetViewer();
        foreach (var process in _processes)
        {
            if (!process.HasExited) process.Kill();
            process.Dispose();
        }
        Directory.Delete(_bin, recursive: true);
    }

    [Fact]
    public void LaunchBindsToLoopbackOnAFreePort()
    {
        var endpoint = LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None);
        var info = Assert.Single(_started);
        Assert.Equal(_command, info.FileName);
        Assert.Equal($"--port {endpoint.Port} --bind 127.0.0.1 --expect-data-soon", info.Arguments);
        Assert.NotEqual(9876, endpoint.Port);
        Assert.Equal($"http://127.0.0.1:{endpoint.Port}/proxy", endpoint.GrpcAddress);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    public void NewViewerGetsAPortThatIsFreeOnItsAddress(string host)
    {
        var address = IPAddress.Parse(host);
        var request = LocalRequest();
        request.Endpoint = RerunGrpcEndpoint.Parse($"rerun+http://{host}:9876/proxy");
        var launcher = new RerunViewerLauncher(_ => null, (_, _, _) => true, () => _bin);
        var others = new List<Socket>();
        try
        {
            // Linux can hand out a port that is only free on another address; Windows never does. With 1000 used
            // ports, 200 starts would hit one of them.
            for (var i = 0; i < 1000; i++)
            {
                var other = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                others.Add(other);
                other.Bind(new IPEndPoint(address, 0));
            }
            var used = others.Select(other => ((IPEndPoint)other.LocalEndPoint!).Port).ToHashSet();
            for (var i = 0; i < 200; i++)
                Assert.DoesNotContain(launcher.EnsureReady(request, CancellationToken.None).Port, used);
        }
        finally
        {
            others.ForEach(other => other.Dispose());
        }
    }

    [Fact]
    public void OnlyWindowsUsesTheShell()
    {
        LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None);
        Assert.Equal(OperatingSystem.IsWindows(), _started[0].UseShellExecute);
        Assert.Equal(!OperatingSystem.IsWindows(), _started[0].CreateNoWindow);
        if (OperatingSystem.IsWindows())
            Assert.Equal(ProcessWindowStyle.Hidden, _started[0].WindowStyle);
    }

    [Fact]
    public void NextStartReusesTheRunningViewer()
    {
        var first = LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None);
        var second = LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None);
        Assert.Equal(first.Port, second.Port);
        Assert.Single(_started);
    }

    [Theory]
    [InlineData("127.0.0.1", "[::1]")]
    [InlineData("[::1]", "127.0.0.1")]
    [InlineData("localhost", "[::1]")]
    public void RunningViewerIsReusedAtItsOwnAddress(string firstHost, string nextHost)
    {
        var request = LocalRequest();
        request.Endpoint = RerunGrpcEndpoint.Parse($"rerun+http://{firstHost}:9876/proxy");
        var first = LauncherWith(LongLived).EnsureReady(request, CancellationToken.None);
        request.Endpoint = RerunGrpcEndpoint.Parse($"rerun+http://{nextHost}:9876/proxy");
        var next = LauncherWith(LongLived).EnsureReady(request, CancellationToken.None);

        Assert.Single(_started);
        var boundHost = firstHost == "localhost" ? "127.0.0.1" : firstHost;
        Assert.Equal($"http://{boundHost}:{first.Port}/proxy", next.GrpcAddress);
        Assert.True(next.IsLoopback);
    }

    [Fact]
    public void ClosedViewerIsReplacedOnTheSamePortUnlessItIsTaken()
    {
        var first = LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None);
        _processes[0].Kill();
        _processes[0].WaitForExit();
        var second = LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None);
        Assert.Equal(first.Port, second.Port);
        Assert.Equal(2, _started.Count);

        _processes[1].Kill();
        _processes[1].WaitForExit();
        using var other = new TcpListener(IPAddress.Loopback, first.Port);
        other.Start();
        var third = LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None);
        Assert.NotEqual(first.Port, third.Port);
        Assert.Equal(3, _started.Count);
    }

    [Fact]
    public void CancelledRequestLaunchesNothing()
    {
        Assert.ThrowsAny<OperationCanceledException>(
            () => LauncherWith(LongLived).EnsureReady(LocalRequest(), new CancellationToken(canceled: true)));
        Assert.Empty(_started);
    }

    [Fact]
    public void StopWhileTheViewerStartsEndsTheWait()
    {
        using var stop = new CancellationTokenSource(200);
        var launcher = new RerunViewerLauncher(LongLived, (_, _, _) => false, () => _bin);
        var clock = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => launcher.EnsureReady(LocalRequest(), stop.Token));
        Assert.True(clock.ElapsedMilliseconds < 5000, $"The wait took {clock.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void MissingCommandExplainsHowToInstall()
    {
        File.Delete(_command);
        var error = Assert.Throws<InvalidOperationException>(
            () => LauncherWith(LongLived).EnsureReady(LocalRequest(), CancellationToken.None));
        Assert.Equal("The rerun command was not found. Install Rerun as described in the manual (Prerequisites) "
            + "or set the Viewer path, then restart Unity Hub and Unity.", error.Message);
    }

    [Fact]
    public void WrongViewerPathIsNamed()
    {
        var request = LocalRequest();
        request.ExecutablePath = Path.Combine(_bin, "missing", "rerun.exe");
        var error = Assert.Throws<InvalidOperationException>(
            () => LauncherWith(LongLived).EnsureReady(request, CancellationToken.None));
        Assert.Equal($"The Viewer path does not exist: {request.ExecutablePath}", error.Message);
    }

    [Fact]
    public void BusyPortIsNamed()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var port = ((IPEndPoint)other.LocalEndpoint).Port;
        var request = LocalRequest();
        request.AllowAttach = true;
        request.Endpoint = request.Endpoint.WithPort(port);
        var launcher = new RerunViewerLauncher(LongLived, (_, _, _) => false, () => _bin);
        var error = Assert.Throws<InvalidOperationException>(
            () => launcher.EnsureReady(request, CancellationToken.None));
        Assert.Equal($"Port {port} is used by another program. Close it or change the endpoint port.", error.Message);
        Assert.Empty(_started);
    }

    [Fact]
    public void AttachUsesTheViewerOnTheConfiguredPort()
    {
        var request = LocalRequest();
        request.AllowAttach = true;
        var endpoint = new RerunViewerLauncher(LongLived, (_, _, _) => true, () => _bin)
            .EnsureReady(request, CancellationToken.None);
        Assert.Equal(9876, endpoint.Port);
        Assert.Empty(_started);
    }

    [Fact]
    public void ViewerThatExitsWithAnErrorIsReported()
    {
        var launcher = new RerunViewerLauncher(info =>
        {
            _started.Add(info);
            return OperatingSystem.IsWindows()
                ? Process.Start("cmd.exe", "/c exit 3")
                : Process.Start("/bin/sh", new[] { "-c", "exit 3" });
        }, (_, _, _) => false, () => _bin);
        var error = Assert.Throws<InvalidOperationException>(
            () => launcher.EnsureReady(LocalRequest(), CancellationToken.None));
        Assert.Equal("The Rerun Viewer closed right after it started (exit code 3).", error.Message);
    }

    [Fact]
    public void PlayerWithoutProcessSupportIsExplained()
    {
        var launcher = new RerunViewerLauncher(
            _ => throw new PlatformNotSupportedException(), (_, _, _) => false, () => _bin);
        var error = Assert.Throws<InvalidOperationException>(
            () => launcher.EnsureReady(LocalRequest(), CancellationToken.None));
        Assert.Equal("This Player cannot start the Rerun Viewer. Start it yourself and turn off Auto Launch Viewer.",
            error.Message);
    }

    [Theory]
    [InlineData("rerun+http://192.168.1.5:9876/proxy", "The endpoint is on another computer. Start the Viewer there.")]
    [InlineData("rerun+https://127.0.0.1:9876/proxy", "The Viewer cannot be started with rerun+https. Start it yourself.")]
    public void RemoteAndSecureEndpointsAreNeverLaunched(string address, string reason)
    {
        var request = LocalRequest();
        request.Endpoint = RerunGrpcEndpoint.Parse(address);
        Assert.False(RerunViewerLauncher.CanLaunch(request.Endpoint, out var actual));
        Assert.Equal(reason, actual);
        Assert.Equal(request.Endpoint, LauncherWith(LongLived).EnsureReady(request, CancellationToken.None));
        Assert.Empty(_started);
    }

    [Fact]
    public void AutoLaunchOffOnlyUsesTheConfiguredEndpoint()
    {
        var request = LocalRequest();
        request.AutoLaunch = false;
        Assert.Equal(9876, LauncherWith(LongLived).EnsureReady(request, CancellationToken.None).Port);
        Assert.Empty(_started);
    }

    private static void ForgetViewer()
        => Environment.SetEnvironmentVariable(RerunViewerLauncher.ProcessVariable, null);

    private static RerunViewerRequest LocalRequest() => new()
    {
        Endpoint = RerunGrpcEndpoint.Default,
        AutoLaunch = true,
        TimeoutMilliseconds = 5000
    };

    private RerunViewerLauncher LauncherWith(Func<ProcessStartInfo, Process> start)
        => new(start, (_, _, _) => _processes.Count > 0 && !_processes[^1].HasExited, () => _bin);

    private Process LongLived(ProcessStartInfo info)
    {
        _started.Add(info);
        var process = OperatingSystem.IsWindows()
            ? Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { RedirectStandardOutput = true })!
            : Process.Start("/bin/sleep", "60");
        _processes.Add(Process.GetProcessById(process.Id));
        return process;
    }
}
