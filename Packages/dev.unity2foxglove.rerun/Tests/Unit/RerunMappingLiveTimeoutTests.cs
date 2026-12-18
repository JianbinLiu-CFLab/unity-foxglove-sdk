// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport.Grpc;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingLiveTimeoutTests
    {
        private sealed class SlowCompletion : MemoryStream, RerunGrpcClient.IWriteStreamAdapter
        {
            internal readonly TaskCompletionSource<bool> ReleaseStream =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task WriteAsync(global::Rerun.SdkComms.V1Alpha1.WriteMessagesRequest request, CancellationToken ct)
                => Task.CompletedTask;
            public Task CompleteAsync() => ReleaseStream.Task;
            public Task ResponseAsync => Task.CompletedTask;
        }

        private sealed class BrokenPoints : IReadOnlyList<RerunPoint3DValue>
        {
            public int Count => 1;
            public RerunPoint3DValue this[int index] => throw new InvalidDataException("Point copy failed.");
            public IEnumerator<RerunPoint3DValue> GetEnumerator() => throw new InvalidDataException("Point copy failed.");
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Fact]
        public void LiveEncodingFailureDoesNotInventAFailedFileSink()
        {
            using var stream = new SlowCompletion();
            stream.ReleaseStream.TrySetResult(true);
            var client = new RerunGrpcClient(RerunGrpcEndpoint.Default)
            {
                CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(stream)
            };
            using var session = new RerunTransportSession(6, "fault", null, 4, 65536L, 200,
                deferStart: true, mode: RerunOutputMode.LiveOnly);
            using var output = new RerunOutputSession(new RerunOutputSessionOptions
            {
                OutputMode = RerunOutputMode.LiveOnly
            }, null, client);
            typeof(RerunTransportSession).GetField("_output", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, output);
            Assert.True(SpinWait.SpinUntil(() =>
                session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish.IsReady, 30000));
            var timeline = new RerunTimelineSnapshot();
            Assert.False(output.WritePoints3D("cloud", new BrokenPoints(), timeline));
            Assert.False(output.Diagnostics.IsFaulted);
            Assert.Equal(0, output.Diagnostics.Faulted);
            Assert.Equal(1, output.Diagnostics.EncodingFaulted);
            Assert.Contains("Point copy failed", output.Diagnostics.LastEncodingError);
            Assert.Equal(1, output.LiveDiagnostics.DroppedCount);
            Assert.True(output.WriteScalar("value", 1, timeline));
            Assert.True(SpinWait.SpinUntil(() => output.LiveDiagnostics.SentDataCount == 1, 30000));
            var status = session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
            Assert.True(status.IsReady);
            Assert.Equal(1, status.ObservedContractCount);
            Assert.Equal(1, status.ReadyContractCount);
            Assert.Equal(0, status.FailedContractCount);
            Assert.Equal("RERUN_LIVE", status.Diagnostic.Value.Code);
            Assert.Contains("Point copy failed", session.OutputDiagnostics.LastError);
        }

        [Fact]
        public void FileAndLiveEncodingFailureKeepsFileSinkReadyAndContinuesRecording()
        {
            var rrdPath = Path.Combine(
                Path.GetTempPath(),
                "rerun-file-and-live-encode-fault-" + Guid.NewGuid().ToString("N") + ".rrd");
            using var stream = new SlowCompletion();
            stream.ReleaseStream.TrySetResult(true);
            var client = new RerunGrpcClient(RerunGrpcEndpoint.Default)
            {
                CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(stream)
            };
            using var session = new RerunTransportSession(7, "fault-dual", rrdPath, 4, 65536L, 5000,
                deferStart: true, mode: RerunOutputMode.FileAndLive);
            using var output = new RerunOutputSession(new RerunOutputSessionOptions
            {
                ApplicationId = "fault-dual",
                OutputMode = RerunOutputMode.FileAndLive,
                RrdPath = session.RecordingPath,
                ShutdownTimeoutMilliseconds = 5000
            }, null, client);
            typeof(RerunTransportSession).GetField("_output", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, output);
            try
            {
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    var current = session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
                    return current.IsReady && current.ReadyContractCount == 2;
                }, 30000), session.OutputDiagnostics.LastError);

                var timeline = new RerunTimelineSnapshot();
                Assert.False(output.WritePoints3D("cloud", new BrokenPoints(), timeline));
                Assert.True(output.Diagnostics.IsRunning);
                Assert.False(output.Diagnostics.IsFaulted);
                Assert.Equal(0, output.Diagnostics.Faulted);
                Assert.Equal(1, output.Diagnostics.EncodingFaulted);
                Assert.Contains("Point copy failed", output.Diagnostics.LastEncodingError);
                Assert.False(session.OutputDiagnostics.File.IsFaulted);
                Assert.Equal(1, output.LiveDiagnostics.DroppedCount);

                var afterFault = session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
                Assert.True(afterFault.IsReady);
                Assert.Equal(2, afterFault.ObservedContractCount);
                Assert.Equal(2, afterFault.ReadyContractCount);
                Assert.Equal(0, afterFault.FailedContractCount);
                Assert.Equal("RERUN_OUTPUT", afterFault.Diagnostic.Value.Code);
                Assert.Contains("Point copy failed", afterFault.Diagnostic.Value.Message);

                Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(session, 4.5d, 1).Accepted);
                Assert.True(SpinWait.SpinUntil(() =>
                    output.Diagnostics.Written == 1 && output.LiveDiagnostics.SentDataCount == 1, 15000),
                    session.OutputDiagnostics.LastError);

                session.Dispose();
                var stopped = session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
                Assert.Equal(FoxRunTransportObservedState.Stopped, stopped.State);
                Assert.Equal(0, stopped.FailedContractCount);
                var recorded = Assert.Single(RerunIngressRecording.Decode(session.RecordingPath));
                Assert.Equal(4.5d, recorded.Scalar, 6);
                Assert.Equal(1L, recorded.Tick);
            }
            finally
            {
                session.Dispose();
                if (!session.Diagnostics.StopTimedOut && File.Exists(session.RecordingPath))
                    File.Delete(session.RecordingPath);
            }
        }

        [Fact]
        public void RetiredLiveStreamCannotBeReadyAndFailedDuringCompletionTimeout()
        {
            using var stream = new SlowCompletion();
            var client = new RerunGrpcClient(RerunGrpcEndpoint.Default)
            {
                CustomStreamFactory = (_, _) => Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(stream)
            };
            using var session = new RerunTransportSession(5, "stop", null, 4, 65536L, 200,
                deferStart: true, mode: RerunOutputMode.LiveOnly);
            using var output = new RerunOutputSession(new RerunOutputSessionOptions
            {
                OutputMode = RerunOutputMode.LiveOnly,
                ShutdownTimeoutMilliseconds = 200
            }, null, client);
            typeof(RerunTransportSession).GetField("_output", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, output);
            try
            {
                Assert.True(SpinWait.SpinUntil(() =>
                    session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish.IsReady, 30000), session.OutputDiagnostics.LastError);
                session.Dispose();
                Assert.True(session.OutputDiagnostics.LiveStopTimedOut);
                var status = session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
                Assert.Equal(FoxRunTransportObservedState.Failed, status.State);
                Assert.Equal(1, status.ObservedContractCount);
                Assert.Equal(0, status.ReadyContractCount);
                Assert.Equal(1, status.FailedContractCount);
                Assert.Equal("RERUN_LIVE", status.Diagnostic.Value.Code);
            }
            finally
            {
                stream.ReleaseStream.TrySetResult(true);
            }
        }
    }
}
