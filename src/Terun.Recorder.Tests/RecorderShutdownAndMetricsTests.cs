// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Regression tests for SDK-authoritative immutable client schemas, fatal stop timeouts, deterministic atomic naming, and host metrics.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Terun.Recorder.Tests
{
    public sealed class RecorderShutdownAndMetricsTests
    {
        private const long BaseTimeNs = 1_700_000_000_000_000_000L;

        [Fact]
        public async Task OverBudgetClientAdvertiseRejectedBySdkDoesNotPoisonRecorderSchemaAndChannelIsImmutable()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-overbudget-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    EnableMcap = true,
                    EnableHostMetrics = false,
                    FoxgloveHost = "127.0.0.1",
                    FoxglovePort = 0,
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "schema" },
                };

                using var host = new RecorderHost(options);
                host.Start();
                var port = Assert.IsType<int>(host.FoxgloveBoundPort);

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var ws = new ClientWebSocket();
                ws.Options.AddSubProtocol(Subprotocol.SdkV1);
                await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);

                // 1. Over-budget advertise batch (257 > 256 per-client limit) is rejected atomically by SDK.
                var overBudget = new StringBuilder("{\"op\":\"advertise\",\"channels\":[");
                for (uint id = 1; id <= 257; id++)
                {
                    if (id > 1) overBudget.Append(',');
                    var topic = id == 1 ? "/in/schema_test" : $"/in/bulk_{id}";
                    overBudget.Append($"{{\"id\":{id},\"topic\":\"{topic}\",\"encoding\":\"json\",\"schemaName\":\"stale.OverBudget\",\"schema\":\"{{\\\"stale\\\":true}}\",\"schemaEncoding\":\"jsonschema\"}}");
                }
                overBudget.Append("]}");
                await RecorderOutputCombinationsTests.SendTextAsync(ws, overBudget.ToString(), cts.Token);
                // Publish on channel 2 from the rejected batch: must be dropped by SDK.
                await RecorderOutputCombinationsTests.SendClientBinaryAsync(ws, 2u, "{\"value\":999}", cts.Token);

                // 2. Legitimate advertise for id=1 with fresh schema body and encoding.
                const string freshSchemaBody = "{\"type\":\"object\",\"properties\":{\"value\":{\"type\":\"number\"}}}";
                await RecorderOutputCombinationsTests.SendTextAsync(
                    ws,
                    "{\"op\":\"advertise\",\"channels\":[{\"id\":1,\"topic\":\"/in/schema_test\",\"encoding\":\"json\",\"schemaName\":\"fresh.Accepted\",\"schema\":\"{\\\"type\\\":\\\"object\\\",\\\"properties\\\":{\\\"value\\\":{\\\"type\\\":\\\"number\\\"}}}\",\"schemaEncoding\":\"jsonschema\"}]}",
                    cts.Token);

                await RecorderOutputCombinationsTests.SendClientBinaryAsync(ws, 1u, "{\"value\":42}", cts.Token);
                await RecorderOutputCombinationsTests.SendTextAsync(ws, "{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"sync-ob\"}", cts.Token);
                while (true)
                {
                    var frame = await RecorderOutputCombinationsTests.ReceiveAnyAsync(ws, cts.Token);
                    if (frame.Type == WebSocketMessageType.Text
                        && frame.Text.Contains("\"parameterValues\"", StringComparison.Ordinal)
                        && frame.Text.Contains("\"sync-ob\"", StringComparison.Ordinal))
                        break;
                }

                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
                host.Stop();

                Assert.Single(host.CompletedMcapFiles);
                using var reader = McapIndexedReader.OpenRead(host.CompletedMcapFiles[0]);
                var channelsById = reader.Channels.ToDictionary(c => c.Id);
                var schemasById = reader.Schemas.ToDictionary(s => s.Id);
                var msg = Assert.Single(reader.ReadMessages());
                var ch = channelsById[msg.ChannelId];
                Assert.Equal("/in/schema_test", ch.Topic);
                Assert.NotEqual(0, ch.SchemaId);
                Assert.Equal("fresh.Accepted", schemasById[ch.SchemaId].Name);
                Assert.Equal("jsonschema", schemasById[ch.SchemaId].Encoding);
                Assert.Equal(freshSchemaBody, Encoding.UTF8.GetString(schemasById[ch.SchemaId].Data));

                // 3. Direct SDK lifecycle check: OnClientPublishedMessage exposes immutable AdvertiseChannel and clears on Dispose().
                var backend = new ManagedWsBackend();
                var session = new FoxgloveSession("immutable-test", backend, new SystemClock(), new DefaultSchemaRegistry());
                AdvertiseChannel delivered = null;
                session.OnClientPublishedMessage += (_, channel, _) => delivered = channel;
                session.Start("127.0.0.1", 0);
                var directPort = Assert.IsType<int>(backend.BoundPort);
                using (var ws2 = new ClientWebSocket())
                {
                    ws2.Options.AddSubProtocol(Subprotocol.SdkV1);
                    await ws2.ConnectAsync(new Uri($"ws://127.0.0.1:{directPort}/"), cts.Token);
                    await RecorderOutputCombinationsTests.SendTextAsync(
                        ws2,
                        "{\"op\":\"advertise\",\"channels\":[{\"id\":5,\"topic\":\"/imm/t\",\"encoding\":\"json\",\"schemaName\":\"imm.S\",\"schema\":\"{}\",\"schemaEncoding\":\"jsonschema\"}]}",
                        cts.Token);
                    await RecorderOutputCombinationsTests.SendClientBinaryAsync(ws2, 5u, "1", cts.Token);
                    await RecorderOutputCombinationsTests.SendTextAsync(ws2, "{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"sync-imm\"}", cts.Token);
                    while (true)
                    {
                        var frame = await RecorderOutputCombinationsTests.ReceiveAnyAsync(ws2, cts.Token);
                        if (frame.Type == WebSocketMessageType.Text && frame.Text.Contains("\"sync-imm\"", StringComparison.Ordinal))
                            break;
                    }
                    await ws2.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
                }
                Assert.NotNull(delivered);
                Assert.Throws<InvalidOperationException>(() => delivered.Topic = "/mutated");
                session.Dispose();
                backend.Dispose();
                var evtField = typeof(FoxgloveSession).GetField(nameof(FoxgloveSession.OnClientPublishedMessage), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.Null(evtField?.GetValue(session));
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public void StorageSinkStopTimeoutReturnsExitCodeOneWhileNonStorageTimeoutRemainsNonFatal()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-stoptimeout-");
            using var writeStarted = new ManualResetEventSlim(false);
            using var releaseWrite = new ManualResetEventSlim(false);
            try
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableHostMetrics = false,
                    McapCompression = "",
                    ShutdownTimeoutMilliseconds = 150,
                    RunDuration = TimeSpan.FromMilliseconds(50),
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "timeout" },
                    McapStreamFactory = path =>
                    {
                        var inner = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
                        return new BlockingWriteStream(inner, writeStarted, releaseWrite);
                    },
                };

                var stdout = new StringWriter();
                var stderr = new StringWriter();
                var host = new RecorderHost(options, extraInputs: new[] { new SingleSampleInput(RecorderSample.CreateScalar("/stall/v", 1.0, BaseTimeNs)) });
                var sw = Stopwatch.StartNew();
                var exitCode = Program.RunHostAndReport(host, options, CancellationToken.None, stdout, stderr);
                sw.Stop();

                Assert.Equal(1, exitCode);
                Assert.True(host.HasFatalFault);
                Assert.Equal(McapOutputSink.SinkName, host.FatalFault.SinkName);
                Assert.IsType<TimeoutException>(host.FatalFault.Exception);
                Assert.Contains("[Terun.Recorder][Fatal]", stderr.ToString(), StringComparison.Ordinal);

                // Dispose() must NOT re-block 5s or inflate Errors/clobber LastError after Stop() already timed out.
                var stats = host.GetStatsSnapshot().Single(s => s.Name == McapOutputSink.SinkName);
                Assert.True(stats.IsFaulted);
                Assert.Equal(1, stats.Errors);
                Assert.Contains("150ms", stats.LastError, StringComparison.Ordinal);
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Stop+Dispose should not re-wait after timeout, took {sw.Elapsed}.");

                // Verify RerunRrdOutputSink also marks stop timeouts fatal, whereas base non-storage sink stays non-fatal.
                using var rrdSink = new RerunRrdOutputSink(
                    new RecorderOptions { EnableRerunRrd = true, Rotation = new FileRotationPolicy { OutputDirectory = tempDir } },
                    new ClientMessageTranslator(),
                    onFatalFault: null);
                Assert.True(GetIsStopTimeoutFatal(rrdSink));

                using var nonStorageGate = new ManualResetEventSlim(false);
                using var nonStorageStarted = new ManualResetEventSlim(false);
                var nonStorageFatal = false;
                using var nonStorageSink = new SlowNonStorageSink(nonStorageStarted, nonStorageGate, (_, _) => nonStorageFatal = true);
                nonStorageSink.Start();
                nonStorageSink.Enqueue(RecorderSample.CreateScalar("/ns/v", 1.0, BaseTimeNs));
                Assert.True(nonStorageStarted.Wait(TimeSpan.FromSeconds(5)));
                nonStorageSink.Stop(100);
                Assert.False(nonStorageFatal);
                Assert.False(nonStorageSink.GetStatsSnapshot().IsFaulted);
                nonStorageGate.Set();
            }
            finally
            {
                releaseWrite.Set();
                Thread.Sleep(50);
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public async Task DeterministicMcapAndRrdCollisionsAvoidOverwriteAndKeepExactPaths()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-collision-");
            try
            {
                // 1. Deterministic RRD collision: pre-create target path and verify KeepExistingFiles writes *_2.rrd + size rotation works.
                var preExistingRrd = Path.Combine(tempDir, "preexisting.rrd");
                var sentinelBytes = Encoding.ASCII.GetBytes("ORIGINAL-RRD-SENTINEL");
                File.WriteAllBytes(preExistingRrd, sentinelBytes);

                var rrdOverrides = 0;
                var rrdOpts = new RecorderOptions
                {
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    Rotation = new FileRotationPolicy
                    {
                        OutputDirectory = tempDir,
                        FilePrefix = "rrdcol",
                        MaxFileBytes = 3_072,
                    },
                    RrdSegmentPathOverride = path => Interlocked.Increment(ref rrdOverrides) == 1 ? preExistingRrd : path,
                };

                using (var rrdHost = new RecorderHost(rrdOpts))
                {
                    rrdHost.Start();
                    for (var i = 0; i < 6; i++)
                        rrdHost.Emit(RecorderSample.CreateText("/col/rrd", $"{i:D2}_" + new string('R', 700), "INFO", BaseTimeNs + i * 1_000_000L));
                    rrdHost.Stop();

                    Assert.False(rrdHost.HasFatalFault);
                    Assert.Equal(sentinelBytes, File.ReadAllBytes(preExistingRrd));
                    Assert.NotEmpty(rrdHost.CompletedRrdFiles);
                    Assert.EndsWith("preexisting_2.rrd", rrdHost.CompletedRrdFiles[0], StringComparison.Ordinal);
                    Assert.True(File.Exists(rrdHost.CompletedRrdFiles[0]));
                    if (OfficialTools.IsLinuxCi || !string.IsNullOrEmpty(OfficialTools.ProbeRerun.Value.Exe))
                        await OfficialTools.VerifyRrdAsync(rrdHost.CompletedRrdFiles[0]);
                }

                // 2. Deterministic MCAP TOCTOU collision: pre-create path between NextSegmentPath and CreateNew.
                var mcapCollidedPath = string.Empty;
                var mcapCollidedOnce = 0;
                var mcapOpts = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableHostMetrics = false,
                    McapCompression = "",
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "mcapcol" },
                    BeforeMcapFileOpen = path =>
                    {
                        if (Interlocked.Exchange(ref mcapCollidedOnce, 1) == 0)
                        {
                            mcapCollidedPath = path;
                            File.WriteAllText(path, "PRE-EXISTING-MCAP");
                        }
                    },
                };

                using (var mcapHost = new RecorderHost(mcapOpts))
                {
                    mcapHost.Start();
                    mcapHost.Emit(RecorderSample.CreateScalar("/col/mcap", 77.5, BaseTimeNs));
                    mcapHost.Stop();

                    Assert.False(mcapHost.HasFatalFault);
                    Assert.Equal("PRE-EXISTING-MCAP", File.ReadAllText(mcapCollidedPath));
                    var actualMcap = Assert.Single(mcapHost.CompletedMcapFiles);
                    Assert.NotEqual(mcapCollidedPath, actualMcap);
                    using var reader = McapIndexedReader.OpenRead(actualMcap);
                    Assert.Single(reader.ReadMessages());
                }

                // 3. Concurrent two-host test sharing identical OutputDirectory and FilePrefix.
                var raceDir = Path.Combine(tempDir, "race");
                RecorderOptions MakeRaceOptions() => new RecorderOptions
                {
                    EnableMcap = true,
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    McapCompression = "",
                    Rotation = new FileRotationPolicy { OutputDirectory = raceDir, FilePrefix = "shared" },
                };

                using var hostA = new RecorderHost(MakeRaceOptions());
                using var hostB = new RecorderHost(MakeRaceOptions());
                hostA.Start();
                hostB.Start();

                using var barrier = new ManualResetEventSlim(false);
                var taskA = Task.Run(() => { barrier.Wait(); hostA.Emit(RecorderSample.CreateScalar("/race/m", 101.0, BaseTimeNs)); hostA.Stop(); });
                var taskB = Task.Run(() => { barrier.Wait(); hostB.Emit(RecorderSample.CreateScalar("/race/m", 202.0, BaseTimeNs + 1_000_000L)); hostB.Stop(); });
                barrier.Set();
                await Task.WhenAll(taskA, taskB);

                Assert.False(hostA.HasFatalFault);
                Assert.False(hostB.HasFatalFault);
                Assert.NotEqual(Assert.Single(hostA.CompletedMcapFiles), Assert.Single(hostB.CompletedMcapFiles));
                Assert.NotEqual(Assert.Single(hostA.CompletedRrdFiles), Assert.Single(hostB.CompletedRrdFiles));
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public void HostMetricsCalculatorsAndLiveSamplingDistinguishHostFromProcessFallback()
        {
            // Pure calculator checks (kill Win32 idle double-count and memory inversion mutants).
            Assert.True(HostMetricsInput.TryComputeWindowsCpuCounters(idleTime: 300, kernelTime: 500, userTime: 500, out var total1, out var idle1));
            Assert.Equal(1000UL, total1); // kernelTime already includes idleTime (not 300+500+500=1300)
            Assert.Equal(300UL, idle1);
            Assert.False(HostMetricsInput.TryComputeWindowsCpuCounters(idleTime: 600, kernelTime: 500, userTime: 100, out _, out _));

            Assert.Equal(75.0, HostMetricsInput.ComputeCpuPercent(1000, 300, 2000, 550), precision: 6);
            Assert.Equal(0.0, HostMetricsInput.ComputeCpuPercent(2000, 550, 2000, 550), precision: 6);
            Assert.Equal(6_000_000.0, HostMetricsInput.ComputeMemoryUsedBytes(10_000_000, 4_000_000), precision: 6);
            Assert.Equal(0.0, HostMetricsInput.ComputeMemoryUsedBytes(1_000, 2_000), precision: 6);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var captured = new ConcurrentQueue<RecorderSample>();
                using var input = new HostMetricsInput(TimeSpan.FromMinutes(1), () => BaseTimeNs, Path.GetTempPath());
                input.Start(captured.Enqueue);
                Thread.Sleep(25);
                input.SampleOnce();
                input.Stop();

                var all = captured.ToArray();
                var topics = all.Select(s => s.Topic).ToHashSet(StringComparer.Ordinal);
                Assert.Contains("/host/cpu_percent", topics);
                Assert.Contains("/host/memory_used_bytes", topics);
                Assert.Contains("/host/memory_total_bytes", topics);
                Assert.DoesNotContain("/process/cpu_percent", topics);

                var heartbeat = all.Last(s => s.Topic == "/host/heartbeat").TextValue;
                Assert.Contains("scope=host", heartbeat, StringComparison.Ordinal);

                var totalMem = all.Last(s => s.Topic == "/host/memory_total_bytes").ScalarValue;
                var usedMem = all.Last(s => s.Topic == "/host/memory_used_bytes").ScalarValue;
                Assert.True(totalMem > 0);
                Assert.InRange(usedMem, 0.0, totalMem);
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    Assert.True(usedMem > Environment.WorkingSet, $"Expected Windows host RAM used ({usedMem}) > process WorkingSet ({Environment.WorkingSet}).");
            }

            // Explicit process-fallback mode labels metrics under /process/* and heartbeat scope=process-fallback.
            var fbQueue = new ConcurrentQueue<RecorderSample>();
            using var fbInput = new HostMetricsInput(TimeSpan.FromMinutes(1), () => BaseTimeNs, Path.GetTempPath(), forceProcessFallback: true);
            fbInput.Start(fbQueue.Enqueue);
            Thread.Sleep(15);
            fbInput.SampleOnce();
            fbInput.Stop();

            var fbAll = fbQueue.ToArray();
            var fbTopics = fbAll.Select(s => s.Topic).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("/process/cpu_percent", fbTopics);
            Assert.Contains("/process/memory_working_set_bytes", fbTopics);
            Assert.Contains("/process/memory_available_bytes", fbTopics);
            Assert.DoesNotContain("/host/cpu_percent", fbTopics);
            Assert.DoesNotContain("/host/memory_used_bytes", fbTopics);
            Assert.Contains("scope=process-fallback", fbAll.Last(s => s.Topic == "/host/heartbeat").TextValue, StringComparison.Ordinal);
            Assert.True(fbAll.Last(s => s.Topic == "/process/memory_working_set_bytes").ScalarValue > 0);
            Assert.True(fbAll.Last(s => s.Topic == "/process/memory_available_bytes").ScalarValue >= 0);
            Assert.All(fbAll.Where(s => s.Topic == "/process/cpu_percent"), s => Assert.InRange(s.ScalarValue, 0.0, 100.0));
        }

        private static bool GetIsStopTimeoutFatal(QueuedRecorderSink sink)
        {
            var prop = typeof(QueuedRecorderSink).GetProperty("IsStopTimeoutFatal", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return (bool)prop.GetValue(sink);
        }

        private sealed class SingleSampleInput : IRecorderInput
        {
            private readonly RecorderSample _sample;
            public SingleSampleInput(RecorderSample sample) => _sample = sample;
            public string Name => "single-sample";
            public void Start(Action<RecorderSample> emit) => emit(_sample);
            public void Stop() { }
            public void Dispose() { }
        }

        private sealed class SlowNonStorageSink : QueuedRecorderSink
        {
            private readonly ManualResetEventSlim _started;
            private readonly ManualResetEventSlim _release;

            public SlowNonStorageSink(ManualResetEventSlim started, ManualResetEventSlim release, Action<string, Exception> onFatal)
                : base("non-storage-test", 8, onFatal)
            {
                _started = started;
                _release = release;
            }

            protected override void WriteSample(RecorderSample sample)
            {
                _started.Set();
                _release.Wait(TimeSpan.FromSeconds(5));
                IncrementWritten();
            }
        }

        private sealed class BlockingWriteStream : Stream
        {
            private readonly Stream _inner;
            private readonly ManualResetEventSlim _writeStarted;
            private readonly ManualResetEventSlim _release;
            private bool _blockedOnce;

            public BlockingWriteStream(Stream inner, ManualResetEventSlim writeStarted, ManualResetEventSlim release)
            {
                _inner = inner;
                _writeStarted = writeStarted;
                _release = release;
            }

            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => _inner.Position = value; }
            public override void Flush() => _inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void SetLength(long value) => _inner.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
            {
                _inner.Write(buffer, offset, count);
                if (!_blockedOnce)
                {
                    _blockedOnce = true;
                    _writeStarted.Set();
                    _release.Wait(TimeSpan.FromSeconds(5));
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) _inner.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
