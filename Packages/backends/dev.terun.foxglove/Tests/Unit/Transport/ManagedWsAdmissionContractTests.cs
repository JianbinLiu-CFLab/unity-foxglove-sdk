// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: ManagedWsBackend client admission budget, header bounds, and stop retirement tests.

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
    public sealed class ManagedWsAdmissionContractTests
    {
        [Fact]
                public void ManagedWebSocketRejectsOverBudgetClientDuringHandshakeWithHttp503()
                {
                    var port = ReserveLoopbackPort();
                    var logger = new CapturingTransportLogger();
                    using var backend = new ManagedWsBackend(new ManagedWebSocketOptions { MaxClients = 1 }, logger);
                    TcpClient firstClient = null;
                    try
                    {
                        backend.Start("127.0.0.1", port);
                        firstClient = OpenRawWebSocketConnection(port);
                        Assert.True(
                            SpinWait.SpinUntil(() => backend.GetStatsSnapshot().ActiveClientCount == 1, TimeSpan.FromSeconds(3)),
                            "First WebSocket client did not become active.");

                        var rejected = ExchangeRawHandshakeResponse(port);
                        Assert.StartsWith("HTTP/1.1 503", rejected, StringComparison.Ordinal);

                        var stats = backend.GetStatsSnapshot();
                        Assert.Equal(1, stats.ActiveClientCount);
                        Assert.Equal(1L, stats.TotalAcceptedClients);
                        Assert.True(stats.TotalRejectedClients >= 1L);
                        Assert.Contains(
                            logger.SnapshotWarnings(),
                            message => message.Contains("active client limit 1", StringComparison.Ordinal));
                    }
                    finally
                    {
                        firstClient?.Dispose();
                        backend.Stop();
                    }
                }

        [Fact]
                public void ManagedWebSocketStopForcesCloseAndRetiresSilentConnectedClientWithinBoundedTime()
                {
                    var port = ReserveLoopbackPort();
                    using var backend = new ManagedWsBackend();
                    backend.Start("127.0.0.1", port);
                    using var silentClient = OpenRawWebSocketConnection(port);

                    Assert.True(
                        SpinWait.SpinUntil(() => backend.GetStatsSnapshot().ActiveClientCount == 1, TimeSpan.FromSeconds(3)));

                    var started = DateTime.UtcNow;
                    backend.Stop();
                    var elapsed = DateTime.UtcNow - started;

                    Assert.False(backend.IsRunning);
                    Assert.Equal(0, backend.GetStatsSnapshot().ActiveClientCount);
                    Assert.True(elapsed < TimeSpan.FromSeconds(5), $"ManagedWsBackend.Stop took {elapsed.TotalMilliseconds:F0} ms.");
                }

        /// <summary>ManagedWsBackend rejects overlong request/header lines and excessive headers while accepting valid handshakes.</summary>
                [Fact]
                public void ManagedWebSocketEnforcesHandshakeLineAndHeaderBounds()
                {
                    Assert.DoesNotContain(
                        "101 Switching Protocols",
                        ExchangeCustomHandshake(BuildBoundedHandshake(requestTargetLength: 9_000)),
                        StringComparison.Ordinal);
                    Assert.DoesNotContain(
                        "101 Switching Protocols",
                        ExchangeCustomHandshake(BuildBoundedHandshake(extraHeader: "X-Long: " + new string('a', 9_000))),
                        StringComparison.Ordinal);
                    Assert.DoesNotContain(
                        "101 Switching Protocols",
                        ExchangeCustomHandshake(BuildBoundedHandshake(extraHeaderCount: 101)),
                        StringComparison.Ordinal);

                    var accepted = ExchangeCustomHandshake(BuildBoundedHandshake());
                    Assert.Contains("101 Switching Protocols", accepted, StringComparison.Ordinal);
                    Assert.Contains("Sec-WebSocket-Protocol: foxglove.sdk.v1", accepted, StringComparison.Ordinal);
                }

        private static string BuildBoundedHandshake(
                    int requestTargetLength = 1,
                    string extraHeader = null,
                    int extraHeaderCount = 0)
                {
                    var target = "/" + new string('x', Math.Max(0, requestTargetLength - 1));
                    var sb = new StringBuilder();
                    sb.Append("GET ").Append(target).Append(" HTTP/1.1\r\n");
                    sb.Append("Host: 127.0.0.1\r\n");
                    sb.Append("Connection: Upgrade\r\n");
                    sb.Append("Upgrade: websocket\r\n");
                    sb.Append("Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n");
                    sb.Append("Sec-WebSocket-Version: 13\r\n");
                    sb.Append("Sec-WebSocket-Protocol: foxglove.sdk.v1\r\n");
                    if (extraHeader != null)
                        sb.Append(extraHeader).Append("\r\n");
                    for (var i = 0; i < extraHeaderCount; i++)
                        sb.Append("X-Test-").Append(i).Append(": value\r\n");
                    sb.Append("\r\n");
                    return sb.ToString();
                }

        private static string ExchangeCustomHandshake(string request)
                {
                    var port = ReserveLoopbackPort();
                    using var backend = new ManagedWsBackend();
                    backend.Start("127.0.0.1", port);
                    try
                    {
                        using var client = new TcpClient { SendTimeout = 2000, ReceiveTimeout = 2000 };
                        client.Connect("127.0.0.1", port);
                        var stream = client.GetStream();
                        var bytes = Encoding.ASCII.GetBytes(request);
                        stream.Write(bytes, 0, bytes.Length);
                        var buffer = new byte[4096];
                        try
                        {
                            var read = stream.Read(buffer, 0, buffer.Length);
                            return Encoding.ASCII.GetString(buffer, 0, read);
                        }
                        catch (IOException)
                        {
                            return string.Empty;
                        }
                        catch (SocketException)
                        {
                            return string.Empty;
                        }
                    }
                    finally
                    {
                        backend.Stop();
                    }
                }

        private static int ReserveLoopbackPort()
                {
                    var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    try
                    {
                        return ((IPEndPoint)listener.LocalEndpoint).Port;
                    }
                    finally
                    {
                        listener.Stop();
                    }
                }

        private static TcpClient OpenRawWebSocketConnection(int port)
                {
                    var client = new TcpClient { SendTimeout = 2000, ReceiveTimeout = 2000 };
                    client.Connect("127.0.0.1", port);
                    var stream = client.GetStream();
                    WriteWebSocketUpgradeRequest(stream, port);
                    var response = ReadHttpStatusAndHeaders(stream);
                    Assert.StartsWith("HTTP/1.1 101", response, StringComparison.Ordinal);
                    return client;
                }

        private static string ExchangeRawHandshakeResponse(int port)
                {
                    using var client = new TcpClient { SendTimeout = 2000, ReceiveTimeout = 2000 };
                    client.Connect("127.0.0.1", port);
                    var stream = client.GetStream();
                    WriteWebSocketUpgradeRequest(stream, port);
                    return ReadHttpStatusAndHeaders(stream);
                }

        private static void WriteWebSocketUpgradeRequest(NetworkStream stream, int port)
                {
                    var key = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
                    var request =
                        "GET / HTTP/1.1\r\n" +
                        "Host: 127.0.0.1:" + port + "\r\n" +
                        "Upgrade: websocket\r\n" +
                        "Connection: Upgrade\r\n" +
                        "Sec-WebSocket-Key: " + key + "\r\n" +
                        "Sec-WebSocket-Version: 13\r\n" +
                        "Sec-WebSocket-Protocol: " + Subprotocol.SdkV1 + "\r\n\r\n";
                    var bytes = Encoding.ASCII.GetBytes(request);
                    stream.Write(bytes, 0, bytes.Length);
                }

        private static string ReadHttpStatusAndHeaders(NetworkStream stream)
                {
                    var buffer = new byte[4096];
                    var offset = 0;
                    while (offset < buffer.Length)
                    {
                        var next = stream.ReadByte();
                        if (next < 0)
                            break;
                        buffer[offset++] = (byte)next;
                        if (offset >= 4
                            && buffer[offset - 4] == '\r'
                            && buffer[offset - 3] == '\n'
                            && buffer[offset - 2] == '\r'
                            && buffer[offset - 1] == '\n')
                            break;
                    }

                    return Encoding.ASCII.GetString(buffer, 0, offset);
                }

        private sealed class CapturingTransportLogger : IFoxgloveLogger
                {
                    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _warnings = new();

                    public void LogInfo(string message) { }
                    public void LogWarning(string message) => _warnings.Enqueue(message ?? string.Empty);
                    public void LogError(string message) { }

                    public string[] SnapshotWarnings() => _warnings.ToArray();
                }
    }
}
