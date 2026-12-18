// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.RerunSDK.Core;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingLiveOutputTests
    {
        [Fact]
        public void LiveMessageLimitAppliesBeforeCloudCopyOnlyWhenThereIsNoFileSink()
        {
            const int points = 4 * 1024 * 1024 / 32;
            const int budget = 16 * 1024 * 1024;
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var endpoint = $"rerun+http://{listener.LocalEndpoint}/proxy";
            using var live = new RerunTransportSession(17, "points", null, 16, (long)budget, 200,
                mode: RerunOutputMode.LiveOnly, endpoint: endpoint);
            var sessions = new IFoxRunTransportSession[] { live };
            using var snapshot = new FoxRunTransportSessionSnapshot(17, sessions, null, sessions);
            var router = new FoxRunIngressRouter(new FoxRunTransportId("ros2.native"),
                new FoxRunTransportId("unity2foxglove.r2fu"));
            using var probe = new PackedPointCloudFrame(
                1, "lidar", 1, points + 1, new UnreadableLiveFields(), 3, new byte[(points + 1) * 3], true, "/scan");
            var result = router.Publish(snapshot, probe, probe.Data.Length);
            Assert.Equal(1, result.Rejected);
            Assert.Equal(0, result.Failed);
            Assert.Equal(FoxRunTransportRouteResultState.Accepted, live.TryAdmitPointCloud(points, 3 * points).State);
            using var dual = new RerunTransportSession(18, "points", Path.Combine(Path.GetTempPath(), "dual.rrd"),
                16, (long)budget, 5000, mode: RerunOutputMode.FileAndLive, endpoint: "invalid");
            try
            {
                Assert.Equal(FoxRunTransportRouteResultState.Accepted, dual.TryAdmitPointCloud(points + 1, probe.Data.Length).State);
            }
            finally
            {
                dual.Dispose();
                if (!dual.Diagnostics.StopTimedOut)
                    File.Delete(dual.RecordingPath);
            }
        }

        private sealed class UnreadableLiveFields : IReadOnlyList<PointCloudPackedField>
        {
            public int Count => throw new InvalidOperationException("Unexpected cloud copy");
            public PointCloudPackedField this[int index] => throw new InvalidOperationException();
            public IEnumerator<PointCloudPackedField> GetEnumerator()
                => throw new InvalidOperationException();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Fact]
        public void InvalidViewerAddressKeepsRecordingAndReportsEachSink()
        {
            var provider = new GameObject("dual").AddComponent<RerunTransportProvider>();
            provider.ConfigureOutput(RerunOutputMode.FileAndLive, "sensors",
                Path.Combine(Path.GetTempPath(), "dual.rrd"), "bad address", shutdownTimeoutMilliseconds: 5000);
            Assert.True(provider.TryCaptureSession(42, out var session, out var reason), reason);
            var output = Assert.IsType<RerunTransportSession>(session);
            try
            {
                using (output)
                {
                    Assert.True(SpinWait.SpinUntil(() => output.Diagnostics.IsRunning || output.Diagnostics.IsFaulted, 15000));
                    var status = output.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
                    Assert.Equal(FoxRunTransportObservedState.Degraded, status.State);
                    Assert.Equal(2, status.ObservedContractCount);
                    Assert.Equal(1, status.ReadyContractCount);
                    Assert.Equal(1, status.FailedContractCount);
                    Assert.Equal("RERUN_LIVE", status.Diagnostic.Value.Code);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, 4.5, 1).Accepted);
                    Assert.True(SpinWait.SpinUntil(() => output.Diagnostics.Written == 1 || output.Diagnostics.IsFaulted, 15000));
                }
                var sinks = ((IRerunProviderDiagnosticsSource)session).OutputDiagnostics;
                Assert.Equal(42UL, sinks.SessionGeneration);
                Assert.False(sinks.File.StopTimedOut, sinks.File.LastError);
                Assert.Equal(1, sinks.File.Written);
                using (File.Open(output.RecordingPath, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                Assert.Equal(1, sinks.Live.DroppedCount);
                Assert.Single(RerunIngressRecording.Decode(output.RecordingPath));
                Assert.False(output.IsRunning);
                Assert.Equal(0, RerunMappingRangeSensorTests.RouteMeasurement(output, 5.5, 2).Accepted);
            }
            finally
            {
                output.Dispose();
                if (!output.Diagnostics.StopTimedOut)
                    File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void LiveOnlyRequiresNoFileAndNeverLaunchesAnInvalidViewer()
        {
            var provider = new GameObject("live").AddComponent<RerunTransportProvider>();
            provider.ConfigureOutput(RerunOutputMode.LiveOnly, "sensors", null, "invalid");
            Assert.False(provider.TryCaptureSession(77, out var broken, out var reason));
            Assert.Null(broken);
            Assert.Contains("endpoint", reason, StringComparison.OrdinalIgnoreCase);
            provider.ConfigureFileOnly("file", Path.Combine(Path.GetTempPath(), "file.rrd"));
            Assert.True(provider.TryCaptureSession(78, out var file, out reason), reason);
            var output = Assert.IsType<RerunTransportSession>(file);
            using (file)
            {
                Assert.Equal(RerunOutputMode.FileOnly, output.OutputDiagnostics.Mode);
                Assert.Equal(1, output.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish.ReadyContractCount);
            }
            File.Delete(output.RecordingPath);
        }
    }
}
