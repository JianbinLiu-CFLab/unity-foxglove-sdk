// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Behavioral security hardening tests for Findings 1-4 (viewer identity/TLS, control auth/framing, live byte backpressure).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity.Control;
using Xunit;
using RerunSdkComms = Rerun.SdkComms.V1Alpha1;

public sealed class SecurityReviewHardeningTests
{
    // ---- Finding #1: Viewer authentication, HTTP/2 probe, TLS pinning, remote plaintext guard ----

    [Fact]
    public async Task ViewerProbe_RejectsHttp11Listener()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(() =>
        {
            try
            {
                using var client = listener.AcceptTcpClient();
                using var stream = client.GetStream();
                var response = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nOK");
                stream.Write(response, 0, response.Length);
            }
            catch { }
        });

        Assert.False(RerunGrpcViewerProbe.IsViewerListening($"http://127.0.0.1:{port}", timeoutMs: 400));
        listener.Stop();
        await Task.WhenAny(serverTask, Task.Delay(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task ViewerProbe_AcceptsHttp2SettingsPeer()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(() =>
        {
            using var client = listener.AcceptTcpClient();
            using var stream = client.GetStream();
            var prefaceBuf = new byte[24];
            var read = 0;
            while (read < prefaceBuf.Length)
            {
                var n = stream.Read(prefaceBuf, read, prefaceBuf.Length - read);
                if (n <= 0) return;
                read += n;
            }
            // Respond with valid empty HTTP/2 SETTINGS frame (length=0, type=0x04, flags=0, stream=0).
            var settingsFrame = new byte[] { 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00 };
            stream.Write(settingsFrame, 0, settingsFrame.Length);
            stream.Flush();
        });

        Assert.True(RerunGrpcViewerProbe.IsViewerListening($"http://127.0.0.1:{port}", timeoutMs: 1000));
        await Task.WhenAny(serverTask, Task.Delay(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void ViewerProbe_VerifiesCertificateSha256Pin()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using var sha = SHA256.Create();
        var expectedHex = BitConverter.ToString(sha.ComputeHash(cert.GetRawCertData())).Replace("-", "");
        var wrongHex = new string('0', 64);

        Assert.True(RerunGrpcViewerProbe.VerifyCertificatePin(cert, expectedHex));
        Assert.True(RerunGrpcViewerProbe.VerifyCertificatePin(cert, expectedHex.ToLowerInvariant()));
        Assert.False(RerunGrpcViewerProbe.VerifyCertificatePin(cert, wrongHex));
        Assert.False(RerunGrpcViewerProbe.VerifyCertificatePin(cert, "not-a-valid-pin"));
    }

    [Fact]
    public void GrpcEndpoint_RejectsPlaintextNonLoopbackByDefault()
    {
        var remotePlain = RerunGrpcEndpoint.Parse("rerun+http://10.0.0.5:9876/proxy");
        Assert.False(remotePlain.IsSecure);
        Assert.False(remotePlain.IsLoopback);
        Assert.Throws<InvalidOperationException>(() => new RerunGrpcClient(remotePlain));

        var remoteTls = RerunGrpcEndpoint.Parse("rerun+https://10.0.0.5:9876/proxy");
        Assert.True(remoteTls.IsSecure);
        using var tlsClient = new RerunGrpcClient(remoteTls, authToken: "secret-cap-123");
        var options = RerunGrpcClient.CreateChannelOptionsForEndpoint(remoteTls, null);
        Assert.Equal(ChannelCredentials.SecureSsl, options.Credentials);

        var metadata = tlsClient.BuildCallMetadata();
        Assert.NotNull(metadata);
        Assert.Contains(metadata!, entry =>
            entry.Key == "authorization" && entry.Value == "Bearer secret-cap-123");
    }

    // ---- Finding #2: Control server authentication, Host/Origin/Content-Type checks ----

    [Fact]
    public async Task ControlServer_RejectsUnauthenticatedRequestsAndPreservesQueue()
    {
        var commandCount = 0;
        using var server = CreateControlServer(() => commandCount++);
        server.Start(0);

        using var http = new HttpClient();
        var rootResp = await http.GetAsync(server.ControlUrl);
        Assert.Equal(HttpStatusCode.Unauthorized, rootResp.StatusCode);

        var stateResp = await http.GetAsync(server.ControlUrl + "state");
        Assert.Equal(HttpStatusCode.Unauthorized, stateResp.StatusCode);

        var cmdResp = await http.PostAsync(
            server.ControlUrl + "command",
            new StringContent("{\"type\":\"reset_pose\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, cmdResp.StatusCode);

        using var wrongReq = new HttpRequestMessage(HttpMethod.Post, server.ControlUrl + "command");
        wrongReq.Headers.Add("X-Rerun-Control-Token", "wrong-token");
        wrongReq.Content = new StringContent("{\"type\":\"reset_pose\"}", Encoding.UTF8, "application/json");
        var wrongResp = await http.SendAsync(wrongReq);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResp.StatusCode);

        Assert.Equal(0, commandCount);
        Assert.True(server.RejectedRequestCount >= 4);
    }

    [Fact]
    public async Task ControlServer_RejectsHostileHostOriginAndNonJsonContentType()
    {
        var commandCount = 0;
        using var server = CreateControlServer(() => commandCount++);
        server.Start(0);

        // 1. DNS rebinding: hostile Host header -> 403
        var hostileHostRaw =
            $"POST /command HTTP/1.1\r\n" +
            $"Host: attacker.example:{server.Port}\r\n" +
            $"X-Rerun-Control-Token: {server.SessionToken}\r\n" +
            $"Content-Type: application/json\r\n" +
            $"Content-Length: 21\r\n\r\n" +
            "{\"type\":\"reset_pose\"}";
        var hostileHostReply = await SendRawHttpAsync(server.Port, hostileHostRaw);
        Assert.StartsWith("HTTP/1.1 403 Forbidden", hostileHostReply);

        // 2. Cross-origin CSRF: hostile Origin header -> 403
        var hostileOriginRaw =
            $"POST /command HTTP/1.1\r\n" +
            $"Host: 127.0.0.1:{server.Port}\r\n" +
            $"Origin: https://evil.example\r\n" +
            $"X-Rerun-Control-Token: {server.SessionToken}\r\n" +
            $"Content-Type: application/json\r\n" +
            $"Content-Length: 21\r\n\r\n" +
            "{\"type\":\"reset_pose\"}";
        var hostileOriginReply = await SendRawHttpAsync(server.Port, hostileOriginRaw);
        Assert.StartsWith("HTTP/1.1 403 Forbidden", hostileOriginReply);

        // 3. Simple text/plain POST -> 415
        using var http = new HttpClient();
        using var plainReq = new HttpRequestMessage(HttpMethod.Post, server.ControlUrl + "command");
        plainReq.Headers.Add("Authorization", "Bearer " + server.SessionToken);
        plainReq.Content = new StringContent("{\"type\":\"reset_pose\"}", Encoding.UTF8, "text/plain");
        var plainResp = await http.SendAsync(plainReq);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, plainResp.StatusCode);

        Assert.Equal(0, commandCount);

        // 4. Authorized application/json request with loopback Host -> 200 and applied once
        using var okReq = new HttpRequestMessage(HttpMethod.Post, server.ControlUrl + "command");
        okReq.Headers.Add("Authorization", "Bearer " + server.SessionToken);
        okReq.Content = new StringContent("{\"type\":\"reset_pose\"}", Encoding.UTF8, "application/json");
        var okResp = await http.SendAsync(okReq);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        Assert.Equal(1, commandCount);
    }

    // ---- Finding #3: Bounded Content-Length, deadlines, slow-client isolation, prompt Stop ----

    [Fact]
    public async Task ControlServer_RejectsOversizedAndDuplicateContentLengthBeforeAllocation()
    {
        var commandCount = 0;
        using var server = CreateControlServer(() => commandCount++);
        server.Start(0);

        // 1 GiB declared Content-Length must be rejected with 413 immediately without allocating.
        var hugeRaw =
            $"POST /command HTTP/1.1\r\n" +
            $"Host: 127.0.0.1:{server.Port}\r\n" +
            $"X-Rerun-Control-Token: {server.SessionToken}\r\n" +
            $"Content-Type: application/json\r\n" +
            $"Content-Length: 1073741824\r\n\r\n";
        var hugeReply = await SendRawHttpAsync(server.Port, hugeRaw);
        Assert.StartsWith("HTTP/1.1 413 Payload Too Large", hugeReply);
        Assert.Equal(1, server.OversizedRequestCount);

        // Duplicate Content-Length -> 400
        var dupRaw =
            $"POST /command HTTP/1.1\r\n" +
            $"Host: 127.0.0.1:{server.Port}\r\n" +
            $"Content-Length: 5\r\n" +
            $"Content-Length: 10\r\n\r\n";
        var dupReply = await SendRawHttpAsync(server.Port, dupRaw);
        Assert.StartsWith("HTTP/1.1 400 Bad Request", dupReply);
        Assert.Equal(0, commandCount);
    }

    [Fact]
    public async Task ControlServer_SlowClientTimesOutAndDoesNotStarveAuthorizedClient()
    {
        var commandCount = 0;
        using var server = CreateControlServer(() => commandCount++, requestTimeoutMs: 350);
        server.Start(0);

        // Client 1 opens a TCP socket and stalls mid-header.
        using var slowClient = new TcpClient();
        await slowClient.ConnectAsync(IPAddress.Loopback, server.Port);
        var partial = Encoding.ASCII.GetBytes("POST /command HTTP/1.1\r\nHost: 127.0.0.1");
        await slowClient.GetStream().WriteAsync(partial, 0, partial.Length);

        // While Client 1 is stalled, authorized Client 2 must succeed promptly.
        using var http = new HttpClient();
        using var okReq = new HttpRequestMessage(HttpMethod.Post, server.ControlUrl + "command");
        okReq.Headers.Add("X-Rerun-Control-Token", server.SessionToken);
        okReq.Content = new StringContent("{\"type\":\"reset_pose\"}", Encoding.UTF8, "application/json");
        var sw = Stopwatch.StartNew();
        var okResp = await http.SendAsync(okReq);
        sw.Stop();

        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        Assert.Equal(1, commandCount);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Authorized request took too long: {sw.ElapsedMilliseconds}ms");

        // Wait for Client 1 to hit the server deadline.
        Assert.True(SpinWait.SpinUntil(() => server.TimedOutRequestCount >= 1, TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task ControlServer_StopExitsPromptlyWhileClientIsBlocked()
    {
        using var server = CreateControlServer(() => { }, requestTimeoutMs: 10000);
        server.Start(0);

        using var blockedClient = new TcpClient();
        await blockedClient.ConnectAsync(IPAddress.Loopback, server.Port);
        var partial = Encoding.ASCII.GetBytes("GET /state ");
        await blockedClient.GetStream().WriteAsync(partial, 0, partial.Length);
        await Task.Delay(50);

        var sw = Stopwatch.StartNew();
        server.Stop();
        sw.Stop();

        Assert.False(server.IsRunning);
        Assert.True(sw.ElapsedMilliseconds < 1500, $"Stop() blocked for {sw.ElapsedMilliseconds}ms");
    }

    // ---- Finding #4: Live queue byte budget, write deadline + reconnect, no unused RRD copy ----

    [Fact]
    public void GrpcClient_ByteBudgetAndSingleMessageLimitEnforcedUnderBurst()
    {
        const long maxQueueBytes = 1024 * 1024; // 1 MiB
        const long maxSingleBytes = 600 * 1024; // 600 KiB
        using var client = new RerunGrpcClient(
            RerunGrpcEndpoint.Default,
            maxQueueMessages: 2048,
            maxQueueBytes: maxQueueBytes,
            maxSingleMessageBytes: maxSingleBytes);

        // Oversized single message (> 600 KiB) rejected immediately.
        var hugeMsg = new EncodedRerunMessage(2, new byte[700 * 1024], new byte[700 * 1024], false, false);
        client.Write(hugeMsg);
        Assert.Equal(1L, client.DroppedCount);
        Assert.Equal(0L, client.QueuedBytes);

        // Send 10 x 512 KiB frames while not connected -> at most 2 fit in 1 MiB (1024 KiB), rest dropped.
        var frame = new EncodedRerunMessage(2, new byte[512 * 1024], new byte[512 * 1024], false, false);
        for (var i = 0; i < 10; i++)
            client.Write(frame);

        var stats = client.GetStatsSnapshot();
        Assert.True(stats.QueuedBytes <= maxQueueBytes, $"QueuedBytes {stats.QueuedBytes} exceeded {maxQueueBytes}");
        Assert.Equal(2L, stats.QueueDepth);
        Assert.Equal(9L, stats.DroppedCount); // 1 oversized + 8 over byte cap
    }

    [Fact]
    public async Task GrpcClient_StalledWriteTimesOutAndReconnects()
    {
        var openCount = 0;
        var deliveredAfterReconnect = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var client = new RerunGrpcClient(
            RerunGrpcEndpoint.Default,
            connectTimeoutMs: 200,
            reconnectDelayMs: 60,
            maxQueueMessages: 32,
            maxQueueBytes: 2 * 1024 * 1024,
            writeTimeoutMs: 150);

        client.CustomStreamFactory = (headers, ct) =>
        {
            var attempt = Interlocked.Increment(ref openCount);
            if (attempt == 1)
                return Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(new StallingWriteStream());
            return Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(
                new CompletingWriteStream(() => deliveredAfterReconnect.TrySetResult(true)));
        };

        var encoder = new ManagedRerunEncoder(RerunRecordingCompression.None, RerunPayloadTargets.Grpc);
        var msg1 = encoder.EncodeScalarMessage("rec", "app", "metrics/stall", 1.0, new[] { new RerunTimelineEntry("tick", 1, RerunTimelineKind.Sequence) });
        var msg2 = encoder.EncodeScalarMessage("rec", "app", "metrics/stall", 2.0, new[] { new RerunTimelineEntry("tick", 2, RerunTimelineKind.Sequence) });

        client.Start();
        client.Write(msg1);
        client.Write(msg2);

        var completed = await Task.WhenAny(deliveredAfterReconnect.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(deliveredAfterReconnect.Task, completed);

        var stats = client.GetStatsSnapshot();
        Assert.True(stats.ReconnectCount >= 1, "Expected stalled write to trigger reconnect.");
        Assert.True(stats.WriteTimeoutCount >= 1, "Expected stalled write to increment WriteTimeoutCount.");
        Assert.Equal(0L, stats.DroppedCount);
        Assert.True(openCount >= 2, $"Expected at least 2 stream attempts, got {openCount}.");
    }

    [Fact]
    public void ManagedRerunEncoder_LiveOnlyOmitsRrdPayload_AndGrpcClientDropsRrdCopy()
    {
        var liveEncoder = new ManagedRerunEncoder(RerunRecordingCompression.Lz4, RerunPayloadTargets.Grpc);
        var liveMsg = liveEncoder.EncodeEncodedImageMessage(
            "rec", "app", "camera/rgb", new byte[4096], "image/jpeg",
            new[] { new RerunTimelineEntry("tick", 1, RerunTimelineKind.Sequence) });

        Assert.Empty(liveMsg.RrdPayload);
        Assert.Null(liveMsg.ManifestChunkInfo);
        Assert.NotEmpty(liveMsg.GrpcLogMsgBytes);

        var fileEncoder = new ManagedRerunEncoder(RerunRecordingCompression.None, RerunPayloadTargets.Rrd);
        var fileMsg = fileEncoder.EncodeScalarMessage(
            "rec", "app", "metrics/file_only", 42.0,
            new[] { new RerunTimelineEntry("tick", 1, RerunTimelineKind.Sequence) });
        Assert.NotEmpty(fileMsg.RrdPayload);
        Assert.NotNull(fileMsg.ManifestChunkInfo);
        Assert.Empty(fileMsg.GrpcLogMsgBytes);

        var bothEncoder = new ManagedRerunEncoder(RerunRecordingCompression.None, RerunPayloadTargets.Both);
        var bothMsg = bothEncoder.EncodeEncodedImageMessage(
            "rec", "app", "camera/rgb", new byte[4096], "image/jpeg",
            new[] { new RerunTimelineEntry("tick", 2, RerunTimelineKind.Sequence) });
        Assert.NotEmpty(bothMsg.RrdPayload);
        Assert.NotEmpty(bothMsg.GrpcLogMsgBytes);

        using var client = new RerunGrpcClient(RerunGrpcEndpoint.Default, maxQueueMessages: 4, maxQueueBytes: 1024 * 1024);
        client.Write(bothMsg);
        // QueuedBytes must reflect ONLY GrpcLogMsgBytes, NOT RrdPayload + GrpcLogMsgBytes.
        Assert.Equal(bothMsg.GrpcLogMsgBytes.LongLength, client.QueuedBytes);
    }

    [Fact]
    public void LiveBackendInit_FileAndLivePreservesRrdOnLiveInitError_AndLiveOnlyFailsClosed()
    {
        var cleanupCalls = 0;
        var warnings = new List<string>();

        // 1. FileAndLive with rejected plaintext remote endpoint must NOT kill RRD recording.
        var fileAndLiveResult = RerunLiveBackendInit.Initialize(
            RerunOutputMode.FileAndLive,
            createLiveBackend: () =>
            {
                var remotePlain = RerunGrpcEndpoint.Parse("rerun+http://10.0.0.5:9876/proxy");
                remotePlain.ValidateTransportSecurity(allowInsecureRemote: false);
                return null;
            },
            cleanupFailedLive: () => cleanupCalls++,
            logWarning: warnings.Add);

        Assert.Null(fileAndLiveResult.LiveBackend);
        Assert.Equal(RerunLiveState.Failed, fileAndLiveResult.LiveState);
        Assert.Equal(RerunPayloadTargets.Rrd, fileAndLiveResult.PayloadTargets);
        Assert.Equal(1, cleanupCalls);
        Assert.Single(warnings);

        // Verify the degraded Rrd-only encoder still writes a complete, inspectable RRD file.
        var tempPath = Path.Combine(Path.GetTempPath(), $"rerun_f1_fallback_{Guid.NewGuid():N}.rrd");
        try
        {
            var encoder = new ManagedRerunEncoder(RerunRecordingCompression.None, fileAndLiveResult.PayloadTargets);
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var writer = new RrdWriter(fs))
            {
                var fileBackend = new RrdRerunBackend(writer);
                using var runtime = new RerunRuntime("f1_test", fileBackend);
                runtime.Start();
                fileBackend.Write(encoder.EncodeSetStoreInfoMessage(runtime.RecordingId, "f1_test"));
                fileBackend.Write(encoder.EncodeScalarMessage(
                    runtime.RecordingId, "f1_test", "metrics/fallback", 3.5,
                    runtime.CaptureTimelineSnapshot().ToEntries()));
                runtime.Stop();
            }

            var inspection = RrdInspector.InspectBytes(File.ReadAllBytes(tempPath), tempPath);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(1, inspection.ArrowMsgCount);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }

        // 2. LiveOnly with rejected plaintext remote endpoint must fail closed and run cleanup.
        var liveOnlyCleanup = 0;
        Assert.Throws<InvalidOperationException>(() =>
            RerunLiveBackendInit.Initialize(
                RerunOutputMode.LiveOnly,
                createLiveBackend: () =>
                {
                    var remotePlain = RerunGrpcEndpoint.Parse("rerun+http://10.0.0.5:9876/proxy");
                    remotePlain.ValidateTransportSecurity(allowInsecureRemote: false);
                    return null;
                },
                cleanupFailedLive: () => liveOnlyCleanup++,
                logWarning: _ => { }));
        Assert.Equal(1, liveOnlyCleanup);
    }

    [Fact]
    public void LiveBackendInit_ResolvesRuntimeAuthTokenFromMemoryOrEnv()
    {
        Assert.Equal(
            "mem-token",
            RerunLiveBackendInit.ResolveRuntimeAuthToken("  mem-token  ", _ => "env-token"));
        Assert.Equal(
            "env-token",
            RerunLiveBackendInit.ResolveRuntimeAuthToken("  ", key => key == RerunLiveBackendInit.LiveAuthTokenEnvVar ? " env-token " : null));
        Assert.Null(
            RerunLiveBackendInit.ResolveRuntimeAuthToken("", _ => "   "));
    }

    [Fact]
    public void ViewerProbe_WaitForViewerReadyEnforcesSingleWallClockDeadline()
    {
        var requestedTimeouts = new List<int>();
        var sw = Stopwatch.StartNew();

        var ready = RerunGrpcViewerProbe.WaitForViewerReady(
            probeTimeoutMs =>
            {
                requestedTimeouts.Add(probeTimeoutMs);
                Thread.Sleep(Math.Min(100, probeTimeoutMs));
                return false;
            },
            totalTimeoutMs: 260,
            maxProbeTimeoutMs: 500,
            pollIntervalMs: 40);

        sw.Stop();
        Assert.False(ready);
        Assert.NotEmpty(requestedTimeouts);
        Assert.All(requestedTimeouts, t => Assert.InRange(t, 1, 260));
        Assert.True(sw.ElapsedMilliseconds < 700, $"Wall-clock deadline overran: {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task ViewerProbe_RealLoopbackSlowDripPeerRespectsSingleWallClockDeadline()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stopCts = new CancellationTokenSource();

        var serverTask = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                // Drip 1 byte every 80ms (9 bytes would take ~720ms without a shared wall-clock deadline).
                var settingsFrame = new byte[] { 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00 };
                for (var i = 0; i < settingsFrame.Length && !stopCts.IsCancellationRequested; i++)
                {
                    await Task.Delay(80, stopCts.Token);
                    await stream.WriteAsync(settingsFrame, i, 1, stopCts.Token);
                    await stream.FlushAsync(stopCts.Token);
                }
            }
            catch { }
        });

        var sw = Stopwatch.StartNew();
        var ready = RerunGrpcViewerProbe.IsViewerListening($"http://127.0.0.1:{port}", timeoutMs: 220);
        sw.Stop();

        stopCts.Cancel();
        listener.Stop();
        await Task.WhenAny(serverTask, Task.Delay(TimeSpan.FromSeconds(2)));

        Assert.False(ready);
        Assert.True(sw.ElapsedMilliseconds < 550, $"Single-probe wall-clock deadline overran: {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task ViewerProbe_WaitForViewerReadyWithRealStallingTcpPeerRespectsTotalDeadline()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stopCts = new CancellationTokenSource();
        var heldClients = new List<TcpClient>();

        var acceptTask = Task.Run(async () =>
        {
            while (!stopCts.IsCancellationRequested)
            {
                try
                {
                    var accepted = await listener.AcceptTcpClientAsync();
                    lock (heldClients) heldClients.Add(accepted);
                }
                catch { break; }
            }
        });

        var sw = Stopwatch.StartNew();
        var ready = RerunGrpcViewerProbe.WaitForViewerReady(
            probeTimeoutMs => RerunGrpcViewerProbe.IsViewerListening($"http://127.0.0.1:{port}", probeTimeoutMs),
            totalTimeoutMs: 300,
            maxProbeTimeoutMs: 500,
            pollIntervalMs: 30);
        sw.Stop();

        stopCts.Cancel();
        listener.Stop();
        lock (heldClients)
        {
            foreach (var c in heldClients)
            {
                try { c.Dispose(); } catch { }
            }
        }
        await Task.WhenAny(acceptTask, Task.Delay(TimeSpan.FromSeconds(2)));

        Assert.False(ready);
        Assert.True(sw.ElapsedMilliseconds < 900, $"Combined real-network startup wait overran: {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void LiveBackendInit_RunsCleanupOnceAndIsolatesCleanupExceptions()
    {
        // 1. LiveOnly returning null must invoke cleanup exactly once (not twice).
        var liveOnlyCleanup = 0;
        Assert.Throws<InvalidOperationException>(() =>
            RerunLiveBackendInit.Initialize(
                RerunOutputMode.LiveOnly,
                createLiveBackend: () => null,
                cleanupFailedLive: () => liveOnlyCleanup++,
                logWarning: _ => { }));
        Assert.Equal(1, liveOnlyCleanup);

        // 2. FileAndLive when both createLiveBackend and cleanupFailedLive throw must still degrade cleanly to Rrd-only.
        var fallbackCleanup = 0;
        var warnings = new List<string>();
        var result = RerunLiveBackendInit.Initialize(
            RerunOutputMode.FileAndLive,
            createLiveBackend: () => throw new InvalidOperationException("bad endpoint"),
            cleanupFailedLive: () =>
            {
                fallbackCleanup++;
                throw new IOException("cleanup error");
            },
            logWarning: warnings.Add);

        Assert.Null(result.LiveBackend);
        Assert.Equal(RerunLiveState.Failed, result.LiveState);
        Assert.Equal(RerunPayloadTargets.Rrd, result.PayloadTargets);
        Assert.Equal(1, fallbackCleanup);
        Assert.Equal(2, warnings.Count);
    }

    // ---- Helpers ----

    private static RerunControlServer CreateControlServer(Action onCommand, int requestTimeoutMs = 2000)
    {
        var state = new RerunControlState
        {
            Position = new RerunControlVector3(0, 0, 0),
            RotationEuler = new RerunControlVector3(0, 0, 0),
            Scale = 1f,
            Color = new RerunControlColor(0, 1, 0, 1),
            ControlUrl = ""
        };
        return new RerunControlServer(
            () => state,
            _ =>
            {
                onCommand();
                return RerunControlCommandResult.Success();
            },
            requestTimeoutMs: requestTimeoutMs);
    }

    private static async Task<string> SendRawHttpAsync(int port, string rawRequest)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        client.ReceiveTimeout = 2000;
        var stream = client.GetStream();
        var bytes = Encoding.ASCII.GetBytes(rawRequest);
        await stream.WriteAsync(bytes, 0, bytes.Length);
        await stream.FlushAsync();

        var buffer = new byte[4096];
        var read = await stream.ReadAsync(buffer, 0, buffer.Length);
        return Encoding.ASCII.GetString(buffer, 0, read);
    }

    private sealed class StallingWriteStream : RerunGrpcClient.IWriteStreamAdapter
    {
        public Task WriteAsync(RerunSdkComms.WriteMessagesRequest request, CancellationToken ct)
        {
            // Never completes until cancelled — simulates a non-reading peer.
            return Task.Delay(Timeout.Infinite, ct);
        }

        public Task CompleteAsync() => Task.CompletedTask;
        public Task ResponseAsync => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class CompletingWriteStream : RerunGrpcClient.IWriteStreamAdapter
    {
        private readonly Action _onWrite;

        public CompletingWriteStream(Action onWrite) => _onWrite = onWrite;

        public Task WriteAsync(RerunSdkComms.WriteMessagesRequest request, CancellationToken ct)
        {
            _onWrite();
            return Task.CompletedTask;
        }

        public Task CompleteAsync() => Task.CompletedTask;
        public Task ResponseAsync => Task.CompletedTask;
        public void Dispose() { }
    }
}
