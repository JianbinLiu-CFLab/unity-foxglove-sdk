// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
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
