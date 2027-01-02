// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Tests size/duration rotation with zero loss, backend isolation, disk-full exit, and Linux SIGTERM.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Terun.Recorder.Tests
{
    public sealed class RecorderRotationAndIsolationTests
    {
        private const long BaseTimeNs = 1_700_000_000_000_000_000L;

        [OfficialDualFact]
        public async Task SizeBasedRotationCreatesMultipleValidSegmentsWithZeroLoss()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-rot-size-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    McapCompression = "",
                    Rotation = new FileRotationPolicy
                    {
                        OutputDirectory = tempDir,
                        FilePrefix = "size",
                        MaxFileBytes = 3_072,
                    },
                };

                const int totalSamples = 12;
                using var host = new RecorderHost(options);
                host.Start();
                for (var i = 0; i < totalSamples; i++)
                {
                    var text = $"{i:D3}_" + new string('X', 700);
                    host.Emit(RecorderSample.CreateText("/rot/seq", text, "INFO", BaseTimeNs + i * 1_000_000L));
                }
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.True(host.CompletedMcapFiles.Count >= 2, $"Expected >=2 MCAP files, got {host.CompletedMcapFiles.Count}.");
                Assert.True(host.CompletedRrdFiles.Count >= 2, $"Expected >=2 RRD files, got {host.CompletedRrdFiles.Count}.");

                var expectedSeqs = Enumerable.Range(0, totalSamples).ToArray();

                // Verify every MCAP segment independently and union of sequences.
                var mcapSeqs = new List<int>();
                var mcapDump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                using (var mcapDoc = JsonDocument.Parse(mcapDump))
                {
                    foreach (var row in mcapDoc.RootElement.EnumerateArray())
                    {
                        using var payload = JsonDocument.Parse(row.GetProperty("dataUtf8").GetString());
                        var prefix = payload.RootElement.GetProperty("text").GetString().Substring(0, 3);
                        mcapSeqs.Add(int.Parse(prefix));
                    }
                }
                mcapSeqs.Sort();
                Assert.Equal(expectedSeqs, mcapSeqs);

                // Verify every RRD segment independently with rerun rrd verify and union of sequences.
                foreach (var rrd in host.CompletedRrdFiles)
                    await OfficialTools.VerifyRrdAsync(rrd);

                var rrdSeqs = new List<int>();
                var rrdDump = await OfficialTools.DumpRrdJsonAsync(host.CompletedRrdFiles);
                using (var rrdDoc = JsonDocument.Parse(rrdDump))
                {
                    foreach (var row in rrdDoc.RootElement.EnumerateArray())
                    {
                        if (row.GetProperty("entity").GetString() != "/rot/seq")
                            continue;
                        var text = row.GetProperty("components").GetProperty("TextLog:text")[0].GetString();
                        rrdSeqs.Add(int.Parse(text.Substring(0, 3)));
                    }
                }
                rrdSeqs.Sort();
                Assert.Equal(expectedSeqs, rrdSeqs);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [OfficialDualFact]
        public async Task DurationBasedRotationUsesSharedRuleForMcapAndRrd()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-rot-time-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    Rotation = new FileRotationPolicy
                    {
                        OutputDirectory = tempDir,
                        FilePrefix = "time",
                        MaxFileDuration = TimeSpan.FromSeconds(1),
                    },
                };

                using var host = new RecorderHost(options);
                host.Start();
                host.Emit(RecorderSample.CreateScalar("/t/v", 0, BaseTimeNs));
                host.Emit(RecorderSample.CreateScalar("/t/v", 1, BaseTimeNs + 500_000_000L));
                host.Emit(RecorderSample.CreateScalar("/t/v", 2, BaseTimeNs + 1_100_000_000L));
                host.Emit(RecorderSample.CreateScalar("/t/v", 3, BaseTimeNs + 1_500_000_000L));
                host.Emit(RecorderSample.CreateScalar("/t/v", 4, BaseTimeNs + 2_200_000_000L));
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.Equal(3, host.CompletedMcapFiles.Count);
                Assert.Equal(3, host.CompletedRrdFiles.Count);

                foreach (var rrd in host.CompletedRrdFiles)
                    await OfficialTools.VerifyRrdAsync(rrd);

                var mcapDump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                using var mcapDoc = JsonDocument.Parse(mcapDump);
                Assert.Equal(5, mcapDoc.RootElement.GetArrayLength());

                var rrdDump = await OfficialTools.DumpRrdJsonAsync(host.CompletedRrdFiles);
                using var rrdDoc = JsonDocument.Parse(rrdDump);
                var scalarRows = rrdDoc.RootElement.EnumerateArray().Count(r => r.GetProperty("entity").GetString() == "/t/v");
                Assert.Equal(5, scalarRows);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public void StoppingOneBackendOrUnreachableRerunLiveDoesNotAffectOtherOutputs()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-isolation-");
            try
            {
                var closedPort = OfficialTools.FindClosedLoopbackPort();
                var options = new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    EnableMcap = true,
                    EnableRerunLive = true,
                    EnableRerunRrd = true,
                    EnableHostMetrics = false,
                    FoxgloveHost = "127.0.0.1",
                    FoxglovePort = 0,
                    RerunGrpcEndpoint = $"rerun+http://127.0.0.1:{closedPort}/proxy",
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "iso" },
                };

                using var host = new RecorderHost(options);
                host.Start();

                for (var i = 0; i < 5; i++)
                    host.Emit(RecorderSample.CreateScalar("/iso/v", i, BaseTimeNs + i * 1_000_000L));

                // Stop live outputs explicitly while recording sinks keep running.
                Assert.True(host.StopOutput(RerunLiveOutputSink.SinkName));
                Assert.True(host.StopOutput(FoxgloveWsOutputSink.SinkName));

                for (var i = 5; i < 10; i++)
                    host.Emit(RecorderSample.CreateScalar("/iso/v", i, BaseTimeNs + i * 1_000_000L));

                host.Stop();

                Assert.False(host.HasFatalFault);
                var stats = host.GetStatsSnapshot().ToDictionary(s => s.Name);
                Assert.Equal(10, stats["mcap"].Written);
                Assert.Equal(0, stats["mcap"].Dropped);
                Assert.Equal(0, stats["mcap"].Errors);
                Assert.Equal(10, stats["rerun-rrd"].Written);
                Assert.Equal(0, stats["rerun-rrd"].Dropped);
                Assert.Equal(0, stats["rerun-rrd"].Errors);
                Assert.True(stats["rerun-live"].Dropped > 0);
                Assert.True(stats["foxglove-ws"].Dropped > 0);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [OfficialMcapFact]
        public async Task DiskFullFailureReportsFatalFaultAndKeepsCompletedSegmentReadable()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-diskfull-");
            try
            {
                var segmentNumber = 0;
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableHostMetrics = false,
                    McapCompression = "",
                    Rotation = new FileRotationPolicy
                    {
                        OutputDirectory = tempDir,
                        FilePrefix = "full",
                        MaxFileBytes = 2_048,
                    },
                    McapStreamFactory = path =>
                    {
                        segmentNumber++;
                        var inner = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
                        return segmentNumber >= 2 ? (Stream)new DiskFullAfterBytesStream(inner, 64) : inner;
                    },
                };

                using var host = new RecorderHost(options);
                host.Start();
                for (var i = 0; i < 10; i++)
                    host.Emit(RecorderSample.CreateText("/full/msg", $"{i:D2}_" + new string('A', 400), "INFO", BaseTimeNs + i * 1_000_000L));

                var signaled = host.FatalFaultToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                host.Stop();

                Assert.True(signaled, "Expected fatal storage fault to cancel FatalFaultToken.");
                Assert.True(host.HasFatalFault);
                Assert.Equal(McapOutputSink.SinkName, host.FatalFault.SinkName);
                Assert.IsAssignableFrom<IOException>(host.FatalFault.Exception);

                // First segment completed before the simulated disk-full fault and must remain readable via official mcap.
                Assert.NotEmpty(host.CompletedMcapFiles);
                var dump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                using var doc = JsonDocument.Parse(dump);
                Assert.True(doc.RootElement.GetArrayLength() > 0);
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [LinuxSignalFact]
        public async Task SigTermTriggersGracefulShutdownWithValidOutputs()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-sigterm-");
            try
            {
                var dllPath = typeof(RecorderHost).Assembly.Location;
                var psi = new ProcessStartInfo("dotnet")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("exec");
                psi.ArgumentList.Add(dllPath);
                psi.ArgumentList.Add("--mcap");
                psi.ArgumentList.Add("--rerun-rrd");
                psi.ArgumentList.Add("--output-dir");
                psi.ArgumentList.Add(tempDir);
                psi.ArgumentList.Add("--file-prefix");
                psi.ArgumentList.Add("sigterm");
                psi.ArgumentList.Add("--metrics-interval-ms");
                psi.ArgumentList.Add("100");

                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Terun.Recorder.");
                var stderrTask = proc.StandardError.ReadToEndAsync();
                using var readyCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                string line;
                do
                {
                    line = await proc.StandardOutput.ReadLineAsync(readyCts.Token);
                } while (line != null && !line.StartsWith("READY", StringComparison.Ordinal));
                Assert.NotNull(line);

                await Task.Delay(350);

                // Send POSIX SIGTERM cleanly via system kill.
                using var kill = Process.Start(new ProcessStartInfo("kill", $"-TERM {proc.Id}") { UseShellExecute = false });
                Assert.NotNull(kill);
                Assert.True(kill.WaitForExit(5_000));

                var stdoutTail = await proc.StandardOutput.ReadToEndAsync();
                var stderr = await stderrTask;
                Assert.True(proc.WaitForExit(15_000), "Terun.Recorder did not exit gracefully on SIGTERM.");
                Assert.True(proc.ExitCode == 0, $"Expected exit code 0 on SIGTERM, got {proc.ExitCode}: {stderr}\n{stdoutTail}");

                var mcapFiles = Directory.GetFiles(tempDir, "*.mcap");
                var rrdFiles = Directory.GetFiles(tempDir, "*.rrd");
                Assert.NotEmpty(mcapFiles);
                Assert.NotEmpty(rrdFiles);

                if (!string.IsNullOrEmpty(OfficialTools.ProbeMcap.Value.Exe))
                {
                    var dump = await OfficialTools.DumpMcapJsonAsync(mcapFiles);
                    using var doc = JsonDocument.Parse(dump);
                    Assert.True(doc.RootElement.GetArrayLength() > 0);
                }
                if (!string.IsNullOrEmpty(OfficialTools.ProbeRerun.Value.Exe))
                {
                    foreach (var rrd in rrdFiles)
                        await OfficialTools.VerifyRrdAsync(rrd);
                }
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        private sealed class DiskFullAfterBytesStream : Stream
        {
            private readonly Stream _inner;
            private readonly long _limitBytes;
            private long _written;

            public DiskFullAfterBytesStream(Stream inner, long limitBytes)
            {
                _inner = inner;
                _limitBytes = limitBytes;
            }

            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;
            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override void Flush() => _inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void SetLength(long value) => _inner.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (_written + count > _limitBytes)
                    throw new IOException("No space left on device (simulated).");
                _inner.Write(buffer, offset, count);
                _written += count;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _inner.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
