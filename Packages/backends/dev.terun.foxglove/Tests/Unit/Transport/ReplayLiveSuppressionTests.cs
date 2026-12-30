// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: FoxgloveRuntime explicit replay live-suppression policy test.

using System.IO;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class ReplayLiveSuppressionTests
    {
        [Fact]
                public void FoxgloveRuntimeReplayLiveSuppressionIsExplicitPolicyIndependentOfReplayAvailability()
                {
                    var path = Path.Combine(
                        Path.GetTempPath(),
                        "u2f-runtime-replay-suppression-" + Guid.NewGuid().ToString("N") + ".mcap");
                    try
                    {
                        using (var stream = File.Create(path))
                        using (var recorder = new McapRecorder(stream))
                        {
                            recorder.AddChannel(1, "/runtime/replay-suppression", "json", "", "", "");
                            recorder.WriteMessage(1, 100UL, Encoding.UTF8.GetBytes("{}"));
                            recorder.Close();
                        }

                        using var transport = new PassiveRuntimeTransport();
                        using var runtime = new FoxgloveRuntime(
                            transport,
                            new SystemClock(),
                            new DefaultSchemaRegistry(),
                            new CapturingTransportLogger());

                        Assert.False(runtime.ReplaySuppressesLivePublishing);

                        runtime.SetReplayLiveSuppression(true);
                        Assert.False(runtime.ReplaySuppressesLivePublishing);

                        runtime.EnableReplay(path, SchemaIdentityMode.Off);
                        Assert.True(runtime.ReplayEnabled);
                        Assert.True(runtime.ReplaySuppressesLivePublishing);

                        runtime.SetReplayLiveSuppression(false);
                        Assert.True(runtime.ReplayEnabled);
                        Assert.False(runtime.ReplaySuppressesLivePublishing);
                    }
                    finally
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                }

        private sealed class CapturingTransportLogger : IFoxgloveLogger
                {
                    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _warnings = new();

                    public void LogInfo(string message) { }
                    public void LogWarning(string message) => _warnings.Enqueue(message ?? string.Empty);
                    public void LogError(string message) { }

                    public string[] SnapshotWarnings() => _warnings.ToArray();
                }

        private sealed class PassiveRuntimeTransport : IFoxgloveTransport
                {
                    public bool IsRunning { get; private set; }
                    public event Action<uint> OnClientConnected;
                    public event Action<uint> OnClientDisconnected;
                    public event Action<uint, string> OnTextReceived;
                    public event Action<uint, byte[]> OnBinaryReceived;

                    public void Start(string host, int port) => IsRunning = true;
                    public void Stop() => IsRunning = false;
                    public void SendText(uint clientId, string json) { }
                    public void SendBinary(uint clientId, byte[] data) { }
                    public void BroadcastText(string json) { }
                    public void BroadcastBinary(byte[] data) { }
                    public void Dispose()
                    {
                        OnClientConnected = null;
                        OnClientDisconnected = null;
                        OnTextReceived = null;
                        OnBinaryReceived = null;
                    }
                }
    }
}
