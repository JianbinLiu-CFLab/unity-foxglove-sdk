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
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.IO;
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
                    var topic = i % 2 == 0 ? "/rot/even" : "/rot/odd";
                    host.Emit(RecorderSample.CreateText(topic, text, "WARN", BaseTimeNs + i * 1_000_000L));
                }
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.InRange(host.CompletedMcapFiles.Count, 2, totalSamples - 1);
                Assert.InRange(host.CompletedRrdFiles.Count, 2, totalSamples - 1);

                var expectedSeqs = Enumerable.Range(0, totalSamples).ToArray();

                // Verify every MCAP segment independently, multi-channel re-registration, timestamps, and union.
                var mcapSeqs = new List<int>();
                var mcapDump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                using (var mcapDoc = JsonDocument.Parse(mcapDump))
                {
                    foreach (var row in mcapDoc.RootElement.EnumerateArray())
                    {
                        using var payload = JsonDocument.Parse(row.GetProperty("dataUtf8").GetString());
                        var seq = int.Parse(payload.RootElement.GetProperty("text").GetString().Substring(0, 3));
                        Assert.Equal("WARN", payload.RootElement.GetProperty("level").GetString());
                        Assert.Equal((BaseTimeNs + seq * 1_000_000L).ToString(), row.GetProperty("logTimeNs").GetString());
                        mcapSeqs.Add(seq);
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
                        var entity = row.GetProperty("entity").GetString();
                        if (entity != "/rot/even" && entity != "/rot/odd")
                            continue;
                        var comps = row.GetProperty("components");
                        var text = comps.GetProperty("TextLog:text")[0].GetString();
                        Assert.Equal("WARN", comps.GetProperty("TextLog:level")[0].GetString());
                        var seq = int.Parse(text.Substring(0, 3));
                        Assert.Equal((BaseTimeNs + seq * 1_000_000L).ToString(), row.GetProperty("sourceTimeNs").GetString());
                        rrdSeqs.Add(seq);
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
        public async Task DurationBasedRotationUsesSharedRuleAndExactPartitionForMcapAndRrd()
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

                var timestamps = new[]
                {
                    BaseTimeNs,
                    BaseTimeNs + 500_000_000L,
                    BaseTimeNs + 1_100_000_000L,
                    BaseTimeNs + 1_500_000_000L,
                    BaseTimeNs + 2_200_000_000L,
                };

                using var host = new RecorderHost(options);
                host.Start();
                for (var i = 0; i < timestamps.Length; i++)
                    host.Emit(RecorderSample.CreateScalar("/t/v", i, timestamps[i]));
                host.Stop();

                Assert.False(host.HasFatalFault);
                Assert.Equal(3, host.CompletedMcapFiles.Count);
                Assert.Equal(3, host.CompletedRrdFiles.Count);

                foreach (var rrd in host.CompletedRrdFiles)
                    await OfficialTools.VerifyRrdAsync(rrd);

                var mcapDump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                using (var mcapDoc = JsonDocument.Parse(mcapDump))
                {
                    var byFile = mcapDoc.RootElement.EnumerateArray()
                        .GroupBy(r => r.GetProperty("file").GetString())
                        .ToDictionary(g => g.Key, g => g.Select(r => r.GetProperty("logTimeNs").GetString()).ToArray());
                    Assert.Equal(new[] { timestamps[0].ToString(), timestamps[1].ToString() }, byFile[host.CompletedMcapFiles[0]]);
                    Assert.Equal(new[] { timestamps[2].ToString(), timestamps[3].ToString() }, byFile[host.CompletedMcapFiles[1]]);
                    Assert.Equal(new[] { timestamps[4].ToString() }, byFile[host.CompletedMcapFiles[2]]);
                }

                var rrdDump = await OfficialTools.DumpRrdJsonAsync(host.CompletedRrdFiles);
                using (var rrdDoc = JsonDocument.Parse(rrdDump))
                {
                    var byFile = rrdDoc.RootElement.EnumerateArray()
                        .Where(r => r.GetProperty("entity").GetString() == "/t/v")
                        .GroupBy(r => r.GetProperty("file").GetString())
                        .ToDictionary(g => g.Key, g => g.Select(r => r.GetProperty("sourceTimeNs").GetString()).ToArray());
                    Assert.Equal(new[] { timestamps[0].ToString(), timestamps[1].ToString() }, byFile[host.CompletedRrdFiles[0]]);
                    Assert.Equal(new[] { timestamps[2].ToString(), timestamps[3].ToString() }, byFile[host.CompletedRrdFiles[1]]);
                    Assert.Equal(new[] { timestamps[4].ToString() }, byFile[host.CompletedRrdFiles[2]]);
                }
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public void UnreachableRerunLiveRetainsPostStopDropsAndErrorsWhileOtherOutputsContinue()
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

                // Do NOT call StopOutput("rerun-live") before Stop(): post-Stop stats must preserve
                // live gRPC drops and LastError when the target server was unreachable.
                Assert.False(host.StopOutput("unknown-sink"));
                Assert.True(host.StopOutput(McapOutputSink.SinkName));
                Assert.True(host.StopOutput(FoxgloveWsOutputSink.SinkName));

                for (var i = 5; i < 10; i++)
                    host.Emit(RecorderSample.CreateScalar("/iso/v", i, BaseTimeNs + i * 1_000_000L));

                host.Stop();

                Assert.False(host.HasFatalFault);
                var stats = host.GetStatsSnapshot().ToDictionary(s => s.Name);
                Assert.Equal(5, stats["mcap"].Written);
                Assert.Equal(5, stats["mcap"].Dropped);
                Assert.Equal(0, stats["mcap"].Errors);
                Assert.Equal(10, stats["rerun-rrd"].Written);
                Assert.Equal(0, stats["rerun-rrd"].Dropped);
                Assert.Equal(0, stats["rerun-rrd"].Errors);
                Assert.True(stats["rerun-live"].Dropped > 0, $"Expected unreachable rerun-live drops to survive Stop(), got: {stats["rerun-live"]}");
                Assert.True(stats["foxglove-ws"].Dropped >= 5);

                Assert.Single(host.CompletedMcapFiles);
                using var reader = McapIndexedReader.OpenRead(host.CompletedMcapFiles[0]);
                Assert.Equal(5, reader.ReadMessages().Count);
                Assert.Single(host.CompletedRrdFiles);
                Assert.Equal("RRF2", Encoding.ASCII.GetString(File.ReadAllBytes(host.CompletedRrdFiles[0]), 0, 4));
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public async Task DiskFullFailureReportsFatalFaultAndKeepsCompletedSegmentReadableOnAllPlatforms()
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

                // First segment completed before disk-full and must remain readable via managed McapIndexedReader
                // (runs on both Windows and Linux) plus official Python mcap when available.
                Assert.NotEmpty(host.CompletedMcapFiles);
                using (var reader = McapIndexedReader.OpenRead(host.CompletedMcapFiles[0]))
                    Assert.NotEmpty(reader.ReadMessages());

                if (!string.IsNullOrEmpty(OfficialTools.ProbeMcap.Value.Exe))
                {
                    var dump = await OfficialTools.DumpMcapJsonAsync(host.CompletedMcapFiles);
                    using var doc = JsonDocument.Parse(dump);
                    Assert.True(doc.RootElement.GetArrayLength() > 0);
                }
            }
            finally
            {
                OfficialTools.DeleteTempDir(tempDir);
            }
        }

        [Fact]
        public void McapCloseRecoveryAfterChunkFlushDiskFullStillReportsFatalFault()
        {
            var tempDir = OfficialTools.CreateTempDir("terun-rec-close-diskfull-");
            try
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    EnableHostMetrics = false,
                    McapCompression = "",
                    McapChunkSizeBytes = 16_384,
                    Rotation = new FileRotationPolicy { OutputDirectory = tempDir, FilePrefix = "closefull" },
                    McapStreamFactory = path =>
                    {
                        var inner = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
                        // Allow header + schema/channel + small recovery trailer, but fail when final 6 KiB chunk flushes on Close().
                        return new DiskFullSingleWriteLimitStream(inner, maxSingleWriteBytes: 2_048);
                    },
                };

                using var host = new RecorderHost(options);
                host.Start();
                for (var i = 0; i < 8; i++)
                    host.Emit(RecorderSample.CreateText("/closefull/msg", new string('B', 600), "INFO", BaseTimeNs + i * 1_000_000L));
                host.Stop();

                Assert.True(host.HasFatalFault, "Expected chunk-flush recovery disk-full to report a fatal fault.");
                Assert.Equal(McapOutputSink.SinkName, host.FatalFault.SinkName);
                Assert.Empty(host.CompletedMcapFiles);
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
            Process proc = null;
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

                proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Terun.Recorder.");
                using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var stderrTask = proc.StandardError.ReadToEndAsync(exitCts.Token);

                string line;
                do
                {
                    line = await proc.StandardOutput.ReadLineAsync(exitCts.Token);
                } while (line != null && !line.StartsWith("READY", StringComparison.Ordinal));
                Assert.NotNull(line);

                await Task.Delay(250, exitCts.Token);

                using var kill = Process.Start(new ProcessStartInfo("kill", $"-TERM {proc.Id}") { UseShellExecute = false });
                Assert.NotNull(kill);
                Assert.True(kill.WaitForExit(5_000), "kill -TERM did not complete within 5s.");
                Assert.Equal(0, kill.ExitCode);

                var stdoutTailTask = proc.StandardOutput.ReadToEndAsync(exitCts.Token);
                await proc.WaitForExitAsync(exitCts.Token);
                await Task.WhenAll(stdoutTailTask, stderrTask);

                var stdoutTail = await stdoutTailTask;
                var stderr = await stderrTask;
                Assert.True(proc.ExitCode == 0, $"Expected exit code 0 on SIGTERM, got {proc.ExitCode}: {stderr}\n{stdoutTail}");
                Assert.Contains("mcap: state=stopped", stdoutTail, StringComparison.Ordinal);
                Assert.Contains("rerun-rrd: state=stopped", stdoutTail, StringComparison.Ordinal);

                var mcapFiles = Directory.GetFiles(tempDir, "*.mcap");
                var rrdFiles = Directory.GetFiles(tempDir, "*.rrd");
                Assert.NotEmpty(mcapFiles);
                Assert.NotEmpty(rrdFiles);

                using (var reader = McapIndexedReader.OpenRead(mcapFiles[0]))
                    Assert.NotEmpty(reader.ReadMessages());
                Assert.Equal("RRF2", Encoding.ASCII.GetString(File.ReadAllBytes(rrdFiles[0]), 0, 4));

                if (OfficialTools.IsLinuxCi || !string.IsNullOrEmpty(OfficialTools.ProbeMcap.Value.Exe))
                {
                    var dump = await OfficialTools.DumpMcapJsonAsync(mcapFiles);
                    using var doc = JsonDocument.Parse(dump);
                    Assert.True(doc.RootElement.GetArrayLength() > 0);
                }
                if (OfficialTools.IsLinuxCi || !string.IsNullOrEmpty(OfficialTools.ProbeRerun.Value.Exe))
                {
                    foreach (var rrd in rrdFiles)
                        await OfficialTools.VerifyRrdAsync(rrd);
                }
            }
            finally
            {
                if (proc != null)
                {
                    OfficialTools.KillAndReap(proc);
                    proc.Dispose();
                }
                OfficialTools.DeleteTempDir(tempDir);
            }
        }
    }
}
