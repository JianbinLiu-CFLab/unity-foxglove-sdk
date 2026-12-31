// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: WebSocket origin forwarding, shared token gating, and version negotiation security tests.

using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class WebSocketAdmissionSecurityTests
    {
        [Fact]
                public void RuntimeForwardsAllowedOriginOperationsToGuardedTransport()
                {
                    var transport = new RecordingOriginGuardedTransport();
                    using var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());

                    runtime.AddAllowedOrigin("https://allowed.example");
                    runtime.ClearAllowedOrigins();

                    Assert.Equal("https://allowed.example", transport.AddedOrigin);
                    Assert.True(transport.ClearCalled);
                }

        [Fact]
                public void SharedTokenGateComparesExactTokenAndRedactsUrls()
                {
                    var options = new ManagedWebSocketOptions { SharedToken = ValidToken };

                    Assert.True(options.RequireToken);
                    Assert.True(options.IsTokenAccepted(ValidToken));
                    Assert.False(options.IsTokenAccepted(WrongToken));
                    Assert.False(options.IsTokenAccepted(null));

                    var redacted = ManagedWebSocketOptions.RedactUrl($"wss://127.0.0.1:8765?token={ValidToken}&foo=bar");
                    Assert.DoesNotContain(ValidToken, redacted, StringComparison.Ordinal);
                    Assert.Contains("token=REDACTED", redacted, StringComparison.Ordinal);
                }

        [Fact]
                public void WrongSharedTokenIsRejectedBeforeUpgradeWithoutEchoingToken()
                {
                    var port = GetFreeTcpPort();
                    using var backend = new ManagedWsBackend(new ManagedWebSocketOptions { SharedToken = ValidToken });
                    backend.Start("127.0.0.1", port);

                    var response = SendRawHandshake(port, $"/?token={WrongToken}", origin: null, useTls: false, serverName: null);

                    Assert.StartsWith("HTTP/1.1 401", response, StringComparison.Ordinal);
                    Assert.DoesNotContain(WrongToken, response, StringComparison.Ordinal);
                }

        [Fact]
                public void UnsupportedWebSocketVersionIsRejectedWithUpgradeRequired()
                {
                    var port = GetFreeTcpPort();
                    using var backend = new ManagedWsBackend();
                    backend.Start("127.0.0.1", port);

                    var response = SendRawHandshake(
                        port,
                        "/",
                        origin: null,
                        useTls: false,
                        serverName: null,
                        websocketVersion: "12");

                    Assert.StartsWith("HTTP/1.1 426", response, StringComparison.Ordinal);
                    Assert.Contains("Sec-WebSocket-Version: 13", response, StringComparison.Ordinal);
                }

        private const int TestTimeoutMs = 5000;

        private const string ValidToken = "ws-security-secret";

        private const string WrongToken = "ws-security-wrong";

        private static string SendRawHandshake(
                    int port,
                    string target,
                    string origin,
                    bool useTls,
                    string serverName,
                    string websocketVersion = "13")
                {
                    using var client = new TcpClient();
                    client.Connect("127.0.0.1", port);
                    client.ReceiveTimeout = TestTimeoutMs;
                    client.SendTimeout = TestTimeoutMs;

                    if (useTls)
                    {
                        using var ssl = CreateClientSslStream(client);
                        ssl.AuthenticateAsClient(serverName ?? "localhost");
                        ssl.ReadTimeout = TestTimeoutMs;
                        ssl.WriteTimeout = TestTimeoutMs;
                        WriteHandshake(ssl, target, origin, websocketVersion);
                        return ReadHttpResponse(ssl);
                    }

                    using var stream = client.GetStream();
                    stream.ReadTimeout = TestTimeoutMs;
                    stream.WriteTimeout = TestTimeoutMs;
                    WriteHandshake(stream, target, origin, websocketVersion);
                    return ReadHttpResponse(stream);
                }

        private static SslStream CreateClientSslStream(TcpClient client)
                    => new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, _, _, _) => true);

        private static void WriteHandshake(Stream stream, string target, string origin, string websocketVersion = "13")
                {
                    var sb = new StringBuilder();
                    sb.Append($"GET {target} HTTP/1.1\r\n");
                    sb.Append("Host: 127.0.0.1\r\n");
                    sb.Append("Upgrade: websocket\r\n");
                    sb.Append("Connection: Upgrade\r\n");
                    sb.Append("Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n");
                    if (websocketVersion != null)
                        sb.Append($"Sec-WebSocket-Version: {websocketVersion}\r\n");
                    sb.Append("Sec-WebSocket-Protocol: foxglove.sdk.v1\r\n");
                    if (!string.IsNullOrEmpty(origin))
                        sb.Append($"Origin: {origin}\r\n");
                    sb.Append("\r\n");
                    var bytes = Encoding.ASCII.GetBytes(sb.ToString());
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }

        private static string ReadHttpResponse(Stream stream)
                {
                    var bytes = new MemoryStream();
                    var tail = new byte[4];
                    while (true)
                    {
                        var value = stream.ReadByte();
                        if (value < 0)
                            break;
                        bytes.WriteByte((byte)value);
                        tail[0] = tail[1];
                        tail[1] = tail[2];
                        tail[2] = tail[3];
                        tail[3] = (byte)value;
                        if (tail[0] == '\r' && tail[1] == '\n' && tail[2] == '\r' && tail[3] == '\n')
                            break;
                    }
                    return Encoding.ASCII.GetString(bytes.ToArray());
                }

        private static int GetFreeTcpPort()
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

        private sealed class RecordingOriginGuardedTransport : IFoxgloveTransport, IOriginGuardedFoxgloveTransport
                {
                    public string AddedOrigin { get; private set; }
                    public bool ClearCalled { get; private set; }
                    public bool IsRunning => false;
                    public IReadOnlyCollection<string> AllowedOrigins => Array.Empty<string>();
                    public event Action<uint> OnClientConnected { add { } remove { } }
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived { add { } remove { } }
                    public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }

                    public void Start(string host, int port) { }
                    public void Stop() { }
                    public void BroadcastText(string json) { }
                    public void BroadcastBinary(byte[] data) { }
                    public void SendText(uint clientId, string json) { }
                    public void SendBinary(uint clientId, byte[] data) { }
                    public void AddAllowedOrigin(string origin) => AddedOrigin = origin;
                    public void ClearAllowedOrigins() => ClearCalled = true;
                    public void Dispose() { }
                }
    }
}
