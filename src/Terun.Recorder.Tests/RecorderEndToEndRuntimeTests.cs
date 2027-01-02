// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Runtime coverage for WSS+token, --subscribe filtering, queue backpressure, RRD storage faults, and CLI exit codes.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Terun.Recorder.Tests
{
    public sealed class RecorderEndToEndRuntimeTests
    {
        private const long BaseTimeNs = 1_700_000_000_000_000_000L;

        [Fact]
        public async Task FoxgloveWssAndSharedTokenRuntimeEnforcesTlsAndBearerToken()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-wss-");
            try
            {
                var pfxPath = Path.Combine(tempDir, "server.pfx");
                OfficialTools.CreateSelfSignedPfx(pfxPath, "test-pass");

                var options = new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    EnableHostMetrics = true,
                    HostMetricsInterval = TimeSpan.FromMilliseconds(100),
                    FoxgloveHost = "127.0.0.1",
                    FoxglovePort = 0,
                    FoxgloveSharedToken = "top-secret-token",
                    FoxgloveTls = new FoxgloveTlsOptions
                    {
                        CertificatePfxPath = pfxPath,
                        CertificatePassword = "test-pass",
                    },
                };

                using var host = new RecorderHost(options);
                host.Start();
                var port = Assert.IsType<int>(host.FoxgloveBoundPort);

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

                // 1. Plaintext ws:// must fail against ManagedWssBackend.
                using (var plainWs = new ClientWebSocket())
                {
                    plainWs.Options.AddSubProtocol(Subprotocol.SdkV1);
                    await Assert.ThrowsAnyAsync<Exception>(() =>
                        plainWs.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/?token=top-secret-token"), cts.Token));
                }

                // 2. WSS with missing or wrong token must be rejected with 401.
                using (var badTokenWs = new ClientWebSocket())
                {
                    badTokenWs.Options.AddSubProtocol(Subprotocol.SdkV1);
                    badTokenWs.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
                    await Assert.ThrowsAnyAsync<WebSocketException>(() =>
                        badTokenWs.ConnectAsync(new Uri($"wss://127.0.0.1:{port}/?token=wrong-token"), cts.Token));
                }

                // 3. WSS with valid token succeeds and receives serverInfo/advertise.
                using (var goodWss = new ClientWebSocket())
                {
                    goodWss.Options.AddSubProtocol(Subprotocol.SdkV1);
                    goodWss.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
                    await goodWss.ConnectAsync(new Uri($"wss://127.0.0.1:{port}/?token=top-secret-token"), cts.Token);

                    var msg = await RecorderOutputCombinationsTests.ReceiveTextAsync(goodWss, cts.Token);
                    Assert.Contains("\"serverInfo\"", msg, StringComparison.Ordinal);
                    await goodWss.CloseAsync(WebSocketCloseStatus.NormalClosure, "ok", cts.Token);
                }

                host.Stop();

                // 4. Missing PFX fails Start() cleanly without leaving the host stuck as started.
                var broken = new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    EnableHostMetrics = false,
                    FoxgloveHost = "127.0.0.1",
                    FoxglovePort = 0,
                    FoxgloveTls = new FoxgloveTlsOptions { CertificatePfxPath = Path.Combine(tempDir, "missing.pfx") },
                };
                using var brokenHost = new RecorderHost(broken);
                Assert.Throws<InvalidOperationException>(() => brokenHost.Start());
                Assert.Null(brokenHost.FoxgloveBoundPort);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public async Task InboundSubscriptionsFilterClientTopicsAndPreserveSchemaInMcap()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-subfilter-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    EnableMcap = true,
                    EnableHostMetrics = false,
                    FoxgloveHost = "127.0.0.1",
                    FoxglovePort = 0,
                    InboundSubscriptions = new List<string> { "allowed/cmd" },
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "subfilter" },
                };

                using var host = new RecorderHost(options);
                host.Start();
                var port = Assert.IsType<int>(host.FoxgloveBoundPort);

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var ws = new ClientWebSocket();
                ws.Options.AddSubProtocol(Subprotocol.SdkV1);
                await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);

                await RecorderOutputCombinationsTests.SendTextAsync(
                    ws,
                    "{\"op\":\"advertise\",\"channels\":[" +
                    "{\"id\":1,\"topic\":\"/allowed/cmd\",\"encoding\":\"json\",\"schemaName\":\"custom.AllowedCmd\",\"schema\":\"{\\\"type\\\":\\\"object\\\"}\",\"schemaEncoding\":\"jsonschema\"}," +
                    "{\"id\":2,\"topic\":\"/ignored/noise\",\"encoding\":\"json\",\"schemaName\":\"custom.Noise\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}" +
                    "]}",
                    cts.Token);

                await RecorderOutputCombinationsTests.SendClientBinaryAsync(ws, 1u, "{\"value\":7}", cts.Token);
                await RecorderOutputCombinationsTests.SendClientBinaryAsync(ws, 2u, "{\"value\":99}", cts.Token);
                await RecorderOutputCombinationsTests.SendTextAsync(ws, "{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"sync-sub\"}", cts.Token);
                while (true)
                {
                    var frame = await RecorderOutputCombinationsTests.ReceiveAnyAsync(ws, cts.Token);
                    if (frame.Type == WebSocketMessageType.Text && frame.Text.Contains("\"sync-sub\"", StringComparison.Ordinal))
                        break;
                }

                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
                host.Stop();

                Assert.Single(host.CompletedMcapFiles);
                using var reader = McapIndexedReader.OpenRead(host.CompletedMcapFiles[0]);
                var channelsById = reader.Channels.ToDictionary(c => c.Id);
                var schemasById = reader.Schemas.ToDictionary(s => s.Id);
                var msgs = reader.ReadMessages();
                var msg = Assert.Single(msgs);
                var ch = channelsById[msg.ChannelId];
                Assert.Equal("/allowed/cmd", ch.Topic);
                Assert.NotEqual(0, ch.SchemaId);
                Assert.Equal("custom.AllowedCmd", schemasById[ch.SchemaId].Name);
                Assert.Equal("jsonschema", schemasById[ch.SchemaId].Encoding);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public void ZeroMessageShutdownCreatesNoOrphanRecordingFiles()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-zero-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "empty" },
                };

                using var host = new RecorderHost(options);
                host.Start();
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.Empty(host.CompletedMcapFiles);
                Assert.Empty(host.CompletedRrdFiles);
                Assert.Empty(Directory.GetFiles(tempDir));
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public void BoundedQueueDropsOverflowOnSlowSinkWithoutBlockingOrDroppingHealthySink()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-queuecap-");
            try
            {
                using var slowGate = new ManualResetEventSlim(false);
                using var slowSink = new BlockingTestSink(maxQueueMessages: 4, slowGate);
                using var mcapSink = new McapOutputSink(
                    new RecorderOptions
                    {
                        EnableMcap = true,
                        EnableHostMetrics = false,
                        MaxQueueMessagesPerOutput = 64,
                        Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "fast" },
                    },
                    onFatalFault: null);

                slowSink.Start();
                mcapSink.Start();

                var sw = Stopwatch.StartNew();
                for (var i = 0; i < 30; i++)
                {
                    var sample = RecorderSample.CreateScalar("/q/v", i, BaseTimeNs + i * 1_000_000L);
                    slowSink.Enqueue(sample);
                    mcapSink.Enqueue(sample);
                }
                sw.Stop();
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"Non-blocking Enqueue took {sw.Elapsed}.");

                slowGate.Set();
                slowSink.Stop(5_000);
                mcapSink.Stop(5_000);

                var slowStats = slowSink.GetStatsSnapshot();
                var fastStats = mcapSink.GetStatsSnapshot();
                Assert.True(slowStats.Dropped >= 20, $"Expected slow bounded queue to drop overflow, got Dropped={slowStats.Dropped}.");
                Assert.Equal(30, fastStats.Written);
                Assert.Equal(0, fastStats.Dropped);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public async Task RerunRrdStorageFaultPropagatesFatalFaultAndPreservesCompletedSegment()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-rrdfault-");
            try
            {
                var blockingDir = Path.Combine(tempDir, "blocked_segment.rrd");
                Directory.CreateDirectory(blockingDir);

                var segmentNumber = 0;
                var options = new RecorderOptions
                {
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    Rotation = new FileRotationPolicy
                    {
                        OutputDirectory = tempDir,
                        FilePrefix = "rrdfault",
                        MaxFileDuration = TimeSpan.FromSeconds(1),
                    },
                    // Segment 1 writes normally; segment 2 targets an existing directory so
                    // RerunOutputSession.OpenFile fails asynchronously and sets Diagnostics.IsFaulted.
                    RrdSegmentPathOverride = path => ++segmentNumber >= 2 ? blockingDir : path,
                };

                using var host = new RecorderHost(options);
                host.Start();
                host.Emit(RecorderSample.CreateScalar("/rrd/v", 1.0, BaseTimeNs));
                host.Emit(RecorderSample.CreateScalar("/rrd/v", 2.0, BaseTimeNs + 2_000_000_000L));
                host.Emit(RecorderSample.CreateScalar("/rrd/v", 3.0, BaseTimeNs + 2_500_000_000L));

                var signaled = host.FatalFaultToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                host.Stop();

                Assert.True(signaled, "Expected Rerun RRD storage fault to cancel FatalFaultToken.");
                Assert.True(host.HasFatalFault);
                Assert.Equal(RerunRrdOutputSink.SinkName, host.FatalFault.SinkName);
                Assert.IsAssignableFrom<IOException>(host.FatalFault.Exception);

                Assert.Single(host.CompletedRrdFiles);
                Assert.Equal("RRF2", Encoding.ASCII.GetString(File.ReadAllBytes(host.CompletedRrdFiles[0]), 0, 4));
                if (!string.IsNullOrEmpty(OfficialTools.ProbeRerun.Value.Exe))
                    await OfficialTools.VerifyRrdAsync(host.CompletedRrdFiles[0]);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public async Task CliExecutableHandlesHelpValidationTimedRunAndFatalExitAcrossPlatforms()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-cli-");
            try
            {
                // 1. --help returns 0 and prints usage.
                var help = await OfficialTools.RunRecorderCliAsync(new[] { "--help" });
                Assert.Equal(0, help.ExitCode);
                Assert.Contains("Usage: Terun.Recorder", help.Stdout, StringComparison.Ordinal);
                Assert.Contains("FOXGLOVE_SHARED_TOKEN", help.Stdout, StringComparison.Ordinal);

                // 2. Unknown argument returns 2.
                var badArg = await OfficialTools.RunRecorderCliAsync(new[] { "--not-a-flag" });
                Assert.Equal(2, badArg.ExitCode);

                // 3. Non-loopback without TLS/token fails security validation with exit code 2.
                var badSec = await OfficialTools.RunRecorderCliAsync(new[] { "--foxglove-ws", "--foxglove-host", "0.0.0.0" });
                Assert.Equal(2, badSec.ExitCode);

                // 4. Clean timed run with --duration-seconds returns 0, prints READY + stats, and writes valid files.
                var outDir = Path.Combine(tempDir, "ok");
                var okRun = await OfficialTools.RunRecorderCliAsync(new[]
                {
                    "--foxglove-ws",
                    "--foxglove-port", "0",
                    "--mcap",
                    "--rerun-rrd",
                    "--output-dir", outDir,
                    "--file-prefix", "timed",
                    "--metrics-interval-ms", "100",
                    "--duration-seconds", "0.3",
                });
                Assert.True(okRun.ExitCode == 0, $"Timed run failed ({okRun.ExitCode}): {okRun.Stderr}\n{okRun.Stdout}");
                Assert.Contains("READY foxglove_port=", okRun.Stdout, StringComparison.Ordinal);
                Assert.Contains("mcap: state=stopped", okRun.Stdout, StringComparison.Ordinal);
                Assert.Contains("rerun-rrd: state=stopped", okRun.Stdout, StringComparison.Ordinal);

                var mcapFiles = Directory.GetFiles(outDir, "*.mcap");
                var rrdFiles = Directory.GetFiles(outDir, "*.rrd");
                Assert.Single(mcapFiles);
                Assert.Single(rrdFiles);
                using (var reader = McapIndexedReader.OpenRead(mcapFiles[0]))
                    Assert.NotEmpty(reader.ReadMessages());
                Assert.Equal("RRF2", Encoding.ASCII.GetString(File.ReadAllBytes(rrdFiles[0]), 0, 4));

                // 5. Unwritable output directory (path collides with a regular file) returns fatal exit code 1.
                var collidingFile = Path.Combine(tempDir, "not-a-dir");
                File.WriteAllText(collidingFile, "blocker");
                var fatalRun = await OfficialTools.RunRecorderCliAsync(new[]
                {
                    "--mcap",
                    "--output-dir", collidingFile,
                    "--duration-seconds", "1",
                });
                Assert.Equal(1, fatalRun.ExitCode);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        private sealed class BlockingTestSink : QueuedRecorderSink
        {
            private readonly ManualResetEventSlim _release;

            public BlockingTestSink(int maxQueueMessages, ManualResetEventSlim release)
                : base("slow-test", maxQueueMessages, onFatalFault: null)
            {
                _release = release;
            }

            protected override void WriteSample(RecorderSample sample)
            {
                _release.Wait(TimeSpan.FromSeconds(5));
                IncrementWritten();
            }
        }
    }
}
