// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Verify U2R2 response validation and worker delivery across bridge restarts.

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed class Ros2BridgeContractBehaviorTests
    {
        [Theory]
        [InlineData(0, 0, 0, "U2R2 response magic is invalid.")]
        [InlineData(4, 0, 0, "U2R2 response version is unsupported.")]
        [InlineData(6, 0, 0, "U2R2 response flags must be zero.")]
        [InlineData(-1, 0, 0, "U2R2 response JSON header length is invalid.")]
        [InlineData(-1, Ros2BridgeFrameWriter.MaxHeaderBytes + 1, 0, "U2R2 response JSON header length is invalid.")]
        [InlineData(-1, 16, Ros2BridgeFrameWriter.MaxPayloadBytes + 1, "U2R2 response payload length exceeds maximum.")]
        public void HealthProbeRejectsInvalidFixedHeaderBeforeReadingBody(
            int corruptByte, int headerLength, int payloadLength, string expected)
        {
            var response = new byte[32];
            System.Text.Encoding.ASCII.GetBytes("U2R2", response.AsSpan());
            response[4] = 1;
            if (corruptByte >= 0)
                response[corruptByte] ^= 1;
            BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(8), headerLength);
            BinaryPrimitives.WriteInt32LittleEndian(response.AsSpan(12), payloadLength);

            using var stream = new FixedHeaderStream(response);
            var readHeader = typeof(Ros2BridgeU2R2HealthProbe)
                .GetMethod("ReadU2R2Header", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate<Func<Stream, int, Stopwatch, CancellationToken, byte[]>>();
            var error = Assert.Throws<FormatException>(() =>
                readHeader(stream, 5000, Stopwatch.StartNew(), CancellationToken.None));
            Assert.Equal(expected, error.Message);
            Assert.Equal(16L, stream.Position);
        }

        [Theory]
        [InlineData("pkg", "foxglove_msgs package lookup failed with exit code 37")]
        [InlineData("interface", "foxglove_msgs interface catalog lookup failed with exit code 37")]
        [InlineData("launch", "ROS2 Bridge launch failed with exit code 37")]
        [InlineData("none", "Preflight passed for sample schemas.")]
        public async System.Threading.Tasks.Task SamplePreflightPropagatesRos2ExitCodes(string failure, string expected)
        {
            const string script = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.ps1";
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, script)))
                root = root.Parent;
            Assert.NotNull(root);
            var start = new ProcessStartInfo("pwsh")
            {
                WorkingDirectory = root.FullName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.Environment["BRIDGE_FAILURE_STEP"] = failure;
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add(@"
function global:ros2 {
    $global:LASTEXITCODE = if ($args[0] -eq $env:BRIDGE_FAILURE_STEP) { 37 } else { 0 }
    if ($args[0] -eq 'interface') {
        'FrameTransform','SceneUpdate','CompressedImage','CameraCalibration','LaserScan','PointCloud','CompressedPointCloud' |
            ForEach-Object { 'foxglove_msgs/msg/' + $_ }
    }
    if ($args[0] -eq 'launch') { 'launch-invoked' }
}
try { & './" + script + @"' -Run }
catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }");
            using var process = Process.Start(start);
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(deadline.Token);
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            var stdout = await output;
            var stderr = await errors;
            Assert.Equal(failure == "none" ? 0 : 1, process.ExitCode);
            Assert.Contains(expected, failure == "none" ? stdout : stderr);
            Assert.Equal(failure == "none" || failure == "launch", stdout.Contains("launch-invoked", StringComparison.Ordinal));
        }


        private sealed class FixedHeaderStream : MemoryStream
        {
            internal FixedHeaderStream(byte[] header) : base(header, writable: false) { }

            public override int ReadTimeout { get; set; }
        }

        [Fact]
        public void WorkerUsesTheCurrentSinkAndConfiguredTimeoutAcrossRestarts()
        {
            const int timeout = 731;
            var raw = new RawWireDestination();
            var standard = new FrameDestination();
            var owner = TerunTransportRetirementOwner.CreateForTests(1);
            var attempts = 0;
            using var runtime = new Ros2BridgeRuntime(
                "127.0.0.1", 19401, 8, 25, timeout,
                () => ++attempts == 1 ? raw : standard, owner,
                new TerunTransportId("unity2foxglove.ros2bridge.contract-tests"),
                TerunTransportDirection.Publish, generation: 201, joinTimeoutMs: 3000);

            var first = Ros2BridgeFrame.CreateOwned("/bridge/raw", "foxglove_msgs/msg/Log",
                Ros2BridgeFrame.CdrEncoding, 1001, 1, new byte[] { 0, 1, 0, 0, 5 });
            var second = Ros2BridgeFrame.CreateOwned("/bridge/frame", "foxglove_msgs/msg/Log",
                Ros2BridgeFrame.CdrEncoding, 1002, 2, new byte[] { 0, 1, 0, 0, 6 });

            runtime.Start(enabled: true, autoConnect: true);
            Assert.True(runtime.TryEnqueue(first, out var reason), reason);
            Assert.True(SpinWait.SpinUntil(() => runtime.GetStatsSnapshot().SentFrames == 1, 5000));
            runtime.Stop();
            Assert.Equal(0, owner.OccupiedCount);
            Assert.Equal(timeout, raw.ConnectTimeout);
            Assert.Equal(timeout, raw.SendTimeout);
            Assert.Null(raw.Frame);
            Assert.Equal(Ros2BridgeFrameWriter.Write(first), raw.Wire);

            runtime.Start(enabled: true, autoConnect: true);
            Assert.True(runtime.TryEnqueue(second, out reason), reason);
            Assert.True(SpinWait.SpinUntil(() => runtime.GetStatsSnapshot().SentFrames == 2, 5000));
            runtime.Stop();
            Assert.Equal(0, owner.OccupiedCount);
            Assert.Equal(2, attempts);
            Assert.Equal(timeout, standard.ConnectTimeout);
            Assert.Equal(timeout, standard.SendTimeout);
            Assert.NotNull(standard.Frame);
            Assert.Equal(Ros2BridgeFrameWriter.Write(second), Ros2BridgeFrameWriter.Write(standard.Frame));
            Assert.Equal(1, raw.SendCount);
            Assert.Equal(1, standard.SendCount);
        }

        [Fact]
        public void RunningLeaseRejectsAStaleGenerationBeforeShutdown()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            using var runtime = new Ros2BridgeRuntime("127.0.0.1", 19401, 8, 25, 500, () => new FrameDestination());
            runtime.Start(enabled: true, autoConnect: true);
            Assert.True(SpinWait.SpinUntil(() => runtime.GetStatsSnapshot().Connected, 5000));
            var lease = Assert.IsType<Ros2BridgeWorkerLease>(typeof(Ros2BridgeRuntime).GetField("_run", flags).GetValue(runtime));
            var generationField = typeof(Ros2BridgeWorkerLease).GetField("_workerGeneration", flags);
            var generation = Assert.IsType<long>(generationField.GetValue(lease));
            var shouldStop = typeof(Ros2BridgeWorkerLease).GetMethod("ShouldStop", flags).CreateDelegate<Func<long, bool>>(lease);
            Assert.False(shouldStop(generation));
            Assert.True(shouldStop(generation - 1));
            runtime.Stop();
            Assert.NotEqual(generation, (long)generationField.GetValue(lease));
            Assert.True(shouldStop(generation));
        }

        private class FrameDestination : IRos2BridgeSink
        {
            public bool IsConnected { get; private set; }
            internal int ConnectTimeout { get; private set; }
            internal int SendTimeout { get; set; }
            internal int SendCount { get; set; }
            internal Ros2BridgeFrame Frame { get; private set; }

            void IRos2BridgeSink.Connect(string host, int port, int timeoutMs)
            {
                ConnectTimeout = timeoutMs;
                IsConnected = true;
            }

            void IRos2BridgeSink.Send(Ros2BridgeFrame frame, int timeoutMs)
            {
                SendCount++;
                Frame = frame;
                SendTimeout = timeoutMs;
            }

            void IRos2BridgeSink.Disconnect() => IsConnected = false;
            void IDisposable.Dispose() => IsConnected = false;
        }

        private sealed class RawWireDestination : FrameDestination, IRos2BridgeRawWireSink
        {
            internal byte[] Wire { get; private set; }

            void IRos2BridgeRawWireSink.SendWire(ReadOnlyMemory<byte> wireBytes, ReadOnlyMemory<byte> payload, int timeoutMs)
            {
                SendCount++;
                Wire = wireBytes.ToArray().Concat(payload.ToArray()).ToArray();
                SendTimeout = timeoutMs;
            }
        }
    }
}
