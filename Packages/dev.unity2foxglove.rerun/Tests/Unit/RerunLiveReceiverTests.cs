// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunLiveReceiverTests
    {
        [Theory]
        [InlineData(RerunOutputMode.LiveOnly)]
        [InlineData(RerunOutputMode.FileAndLive)]
        public void RestartReceiverAndPreserveCapture(RerunOutputMode mode)
        {
            var executable = ResolveReceiverExecutable(Environment.GetEnvironmentVariable("RERUN_TEST_CLI"));
            Assert.True(File.Exists(executable), "Set RERUN_TEST_CLI to the Rerun CLI executable.");
            var root = Path.Combine(Environment.GetEnvironmentVariable("RERUN_TEST_OUTPUT"), mode.ToString());
            Directory.CreateDirectory(root);
            var port = ReserveReceiverPort();
            var provider = new GameObject("receiver-test").AddComponent<RerunTransportProvider>();
            provider.ConfigureOutput(mode, "sensors", Path.Combine(root, "local.rrd"),
                $"rerun+http://127.0.0.1:{port}/proxy", shutdownTimeoutMilliseconds: 5000);
            Assert.True(provider.TryCaptureSession(17, out var session, out var reason), reason);
            var output = Assert.IsType<RerunTransportSession>(session);
            ulong tick = 0;
            var receiverPaths = new List<string>();
            var roundStartTicks = new List<ulong>();
            using (output)
            {
                PublishPair(output, ref tick);
                WaitForReceiver(output, () => output.OutputDiagnostics.Live.ReconnectCount > 0);
                for (int round = 0; round < 2; round++)
                {
                    var receiverPath = Path.Combine(root, $"receiver-{round}.rrd");
                    receiverPaths.Add(receiverPath);
                    var previous = output.OutputDiagnostics.Live;
                    var start = new ProcessStartInfo(executable)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        ArgumentList = { "--bind", "127.0.0.1", "--port", port.ToString(), "--threads", "2",
                            "--save", receiverPath },
                        Environment = { ["RERUN_ANALYTICS_ENABLED"] = "false" }
                    };
                    using var receiver = Process.Start(start);
                    try
                    {
                        WaitForReceiver(output, () => !receiver.HasExited &&
                            output.OutputDiagnostics.Live.SentStoreInfoCount > previous.SentStoreInfoCount);
                        var sent = output.OutputDiagnostics.Live.SentDataCount;
                        roundStartTicks.Add(tick + 1);
                        PublishPair(output, ref tick);
                        WaitForReceiver(output, () => output.OutputDiagnostics.Live.SentDataCount >= sent + 2);
                        WaitForReceiver(output, () => File.Exists(receiverPath) && new FileInfo(receiverPath).Length > 256);
                        if (round == 1) output.Dispose();
                    }
                    finally
                    {
                        if (!receiver.HasExited) receiver.Kill();
                        Assert.True(receiver.WaitForExit(30000), "CLI process did not exit after termination.");
                    }
                    if (round == 0)
                    {
                        var reconnects = output.OutputDiagnostics.Live.ReconnectCount;
                        PublishPair(output, ref tick);
                        WaitForReceiver(output, () => output.OutputDiagnostics.Live.ReconnectCount > reconnects);
                    }
                }
            }
            var final = output.OutputDiagnostics;
            File.WriteAllText(Path.Combine(root, "stats.json"), System.Text.Json.JsonSerializer.Serialize(final));
            Assert.False(final.LiveStopTimedOut);
            Assert.Equal((long)tick, final.LiveAccepted);
            Assert.Equal(
                final.LiveAccepted,
                final.Live.SentDataCount + final.LiveUnsent + final.Live.DroppedCount);
            Assert.True(final.Live.DroppedCount <= final.LiveAccepted);
            Assert.True(final.Live.SentStoreInfoCount >= 2);
            var firstReceiver = RerunMappingLiveReconnectTests.ReadRrdStoreAndRows(receiverPaths[0], requireFooter: false);
            var secondReceiver = RerunMappingLiveReconnectTests.ReadRrdStoreAndRows(receiverPaths[1], requireFooter: false);
            Assert.False(string.IsNullOrWhiteSpace(firstReceiver.RecordingId));
            Assert.Equal(firstReceiver.RecordingId, secondReceiver.RecordingId);
            Assert.NotEmpty(firstReceiver.Rows);
            Assert.NotEmpty(secondReceiver.Rows);
            Assert.Contains(secondReceiver.Rows, row => row.Tick >= (long)roundStartTicks[1] && Math.Abs(row.Scalar - 4.5d) < 1e-6);
            if (mode == RerunOutputMode.FileAndLive)
            {
                Assert.Equal((long)tick, final.File.Written);
                Assert.Equal(0, final.File.Dropped);
                Assert.False(final.File.IsFaulted);
                var localArchive = RerunMappingLiveReconnectTests.ReadRrdStoreAndRows(output.RecordingPath, requireFooter: true);
                Assert.Equal(firstReceiver.RecordingId, localArchive.RecordingId);
                Assert.Equal((int)tick, localArchive.Rows.Count);
            }
            else Assert.Empty(output.RecordingPath);
        }

        private static int ReserveReceiverPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private static string ResolveReceiverExecutable(string configured)
        {
            if (string.IsNullOrWhiteSpace(configured))
                return configured;

            var path = Path.GetFullPath(configured);
            if (!OperatingSystem.IsWindows() ||
                !string.Equals(Path.GetFileName(path), "rerun.exe", StringComparison.OrdinalIgnoreCase))
                return path;

            var directory = Directory.GetParent(path);
            if (directory != null && string.Equals(directory.Name, "Scripts", StringComparison.OrdinalIgnoreCase))
            {
                var environmentRoot = directory.Parent;
                if (environmentRoot != null && File.Exists(Path.Combine(environmentRoot.FullName, "python.exe")))
                {
                    var native = Path.Combine(environmentRoot.FullName, "Lib", "site-packages", "rerun_sdk", "rerun_cli", Path.GetFileName(path));
                    if (File.Exists(native))
                    {
                        Console.WriteLine($"RERUN_TEST_CLI_RESOLVED={native}");
                        return native;
                    }
                }
            }

            return path;
        }

        private static void PublishPair(RerunTransportSession output, ref ulong tick)
        {
            var scan = new global::Foxglove.LaserScan { FrameId = "lidar", EndAngle = 1d, Ranges = { 2d, 3d } };
            foreach (object sample in new object[] { 4.5d, scan })
                Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, sample, ++tick).Accepted);
        }

        private static void WaitForReceiver(RerunTransportSession output, Func<bool> predicate)
        {
            var timer = Stopwatch.StartNew();
            while (!predicate() && timer.ElapsedMilliseconds < 45000) Thread.Sleep(50);
            Assert.True(predicate(), System.Text.Json.JsonSerializer.Serialize(output.OutputDiagnostics));
        }
    }
}
