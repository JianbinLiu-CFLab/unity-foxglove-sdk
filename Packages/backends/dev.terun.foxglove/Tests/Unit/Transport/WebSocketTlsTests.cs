// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: FoxgloveTlsOptions PFX loading and ManagedWssBackend handshake/restart tests.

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
    public sealed class WebSocketTlsTests
    {
        [Fact]
                public void TlsOptionsLoadValidPfxAndRejectWrongPasswordOrMissingPath()
                {
                    using var fixture = SelfSignedCertFixture.Create();
                    var valid = new FoxgloveTlsOptions
                    {
                        CertificatePfxPath = fixture.PfxPath,
                        CertificatePassword = fixture.Password
                    };
                    using var cert = valid.LoadCertificate();
                    Assert.True(cert.HasPrivateKey);

                    var wrongPassword = new FoxgloveTlsOptions
                    {
                        CertificatePfxPath = fixture.PfxPath,
                        CertificatePassword = "wrong-password"
                    };
                    Assert.Throws<InvalidOperationException>(() => wrongPassword.LoadCertificate());

                    var missing = new FoxgloveTlsOptions
                    {
                        CertificatePfxPath = Path.Combine(fixture.DirectoryPath, "missing.pfx"),
                        CertificatePassword = fixture.Password
                    };
                    Assert.Throws<InvalidOperationException>(() => missing.LoadCertificate());
                }

        [Fact]
                public void WssHandshakeUpgradesDeliversServerInfoRejectsDisallowedOriginAndRestarts()
                {
                    using var fixture = SelfSignedCertFixture.Create();
                    var port = GetFreeTcpPort();
                    var tls = new FoxgloveTlsOptions
                    {
                        CertificatePfxPath = fixture.PfxPath,
                        CertificatePassword = fixture.Password
                    };

                    using (var backend = new ManagedWssBackend(tls))
                    using (var runtime = new FoxgloveRuntime(backend, new SystemClock(), new DefaultSchemaRegistry()))
                    {
                        runtime.Start("wss-security-test", "127.0.0.1", port);

                        using (var client = new TcpClient())
                        {
                            client.Connect("127.0.0.1", port);
                            using var ssl = CreateClientSslStream(client);
                            ssl.AuthenticateAsClient("localhost");
                            ssl.ReadTimeout = TestTimeoutMs;
                            ssl.WriteTimeout = TestTimeoutMs;

                            WriteHandshake(ssl, "/", origin: null);
                            var upgrade = ReadHttpResponse(ssl);
                            Assert.StartsWith("HTTP/1.1 101", upgrade, StringComparison.Ordinal);

                            var firstTextFrame = ReadServerTextFrame(ssl);
                            Assert.Contains("\"op\":\"serverInfo\"", firstTextFrame, StringComparison.Ordinal);
                        }

                        var forbidden = SendRawHandshake(port, "/", origin: "https://evil.example", useTls: true, serverName: "localhost");
                        Assert.StartsWith("HTTP/1.1 403", forbidden, StringComparison.Ordinal);

                        runtime.Stop();
                    }

                    using (var restarted = new ManagedWssBackend(tls))
                    {
                        restarted.Start("127.0.0.1", port);
                        Assert.True(restarted.IsRunning);
                        restarted.Stop();
                    }
                }

        [Fact]
                public void WssPreHandshakeAbortIsQuietByDefaultAndWarnsWhenEnabled()
                {
                    using var fixture = SelfSignedCertFixture.Create();
                    var tls = new FoxgloveTlsOptions
                    {
                        CertificatePfxPath = fixture.PfxPath,
                        CertificatePassword = fixture.Password
                    };

                    var quietLogger = new CaptureLogger();
                    var quietPort = GetFreeTcpPort();
                    using (var quietBackend = new ManagedWssBackend(tls, logger: quietLogger))
                    {
                        quietBackend.Start("127.0.0.1", quietPort);
                        using (var client = new TcpClient())
                            client.Connect("127.0.0.1", quietPort);

                        SpinWait.SpinUntil(() => quietLogger.WarningCount + quietLogger.ErrorCount > 0, QuietLogWaitMs);
                        Assert.Equal(0, quietLogger.ErrorCount);
                        Assert.Equal(0, quietLogger.WarningCount);
                    }

                    var verboseLogger = new CaptureLogger();
                    var verbosePort = GetFreeTcpPort();
                    using (var verboseBackend = new ManagedWssBackend(
                        tls,
                        new ManagedWebSocketOptions { LogPreHandshakeClientDisconnects = true },
                        verboseLogger))
                    {
                        verboseBackend.Start("127.0.0.1", verbosePort);
                        using (var client = new TcpClient())
                            client.Connect("127.0.0.1", verbosePort);

                        Assert.True(SpinWait.SpinUntil(() => verboseLogger.WarningCount > 0, TestTimeoutMs));
                        Assert.Equal(0, verboseLogger.ErrorCount);
                        Assert.Contains("TLS/WebSocket handshake", verboseLogger.LastWarning, StringComparison.Ordinal);
                    }
                }

        private const int TestTimeoutMs = 5000;

        private const int QuietLogWaitMs = 250;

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

        private static string ReadServerTextFrame(Stream stream)
                {
                    var first = stream.ReadByte();
                    var second = stream.ReadByte();
                    if (first < 0 || second < 0)
                        return string.Empty;

                    var length = second & 0x7f;
                    if (length == 126)
                    {
                        var ext = ReadExact(stream, 2);
                        length = (ext[0] << 8) | ext[1];
                    }
                    else if (length == 127)
                    {
                        var ext = ReadExact(stream, 8);
                        var longLength = 0L;
                        foreach (var b in ext)
                            longLength = (longLength << 8) | b;
                        length = checked((int)longLength);
                    }
                    return Encoding.UTF8.GetString(ReadExact(stream, length));
                }

        private static byte[] ReadExact(Stream stream, int count)
                {
                    var buffer = new byte[count];
                    var offset = 0;
                    while (offset < count)
                    {
                        var read = stream.Read(buffer, offset, count - offset);
                        if (read <= 0)
                            throw new EndOfStreamException();
                        offset += read;
                    }
                    return buffer;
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

        private sealed class CaptureLogger : IFoxgloveLogger
                {
                    public int WarningCount { get; private set; }
                    public int ErrorCount { get; private set; }
                    public string LastWarning { get; private set; } = string.Empty;

                    public void LogWarning(string message)
                    {
                        WarningCount++;
                        LastWarning = message ?? string.Empty;
                    }

                    public void LogError(string message) => ErrorCount++;
                }

        private sealed class SelfSignedCertFixture : IDisposable
                {
                    private SelfSignedCertFixture(string directoryPath, string pfxPath, string rootCaPath, string password)
                    {
                        DirectoryPath = directoryPath;
                        PfxPath = pfxPath;
                        RootCaPath = rootCaPath;
                        Password = password;
                    }

                    public string DirectoryPath { get; }
                    public string PfxPath { get; }
                    public string RootCaPath { get; }
                    public string Password { get; }

                    public static SelfSignedCertFixture Create()
                    {
                        var dir = Path.Combine(Path.GetTempPath(), "terun-wss-test-" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(dir);
                        var pfx = Path.Combine(dir, "server.pfx");
                        var root = Path.Combine(dir, "root.crt");
                        const string password = "test-cert-password";

                        using var rsa = RSA.Create(2048);
                        var request = new CertificateRequest(
                            "CN=localhost",
                            rsa,
                            HashAlgorithmName.SHA256,
                            RSASignaturePadding.Pkcs1);
                        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
                        request.CertificateExtensions.Add(new X509KeyUsageExtension(
                            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                            false));
                        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

                        using var cert = request.CreateSelfSigned(
                            DateTimeOffset.UtcNow.AddDays(-1),
                            DateTimeOffset.UtcNow.AddDays(7));
                        File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, password));
                        File.WriteAllBytes(root, cert.Export(X509ContentType.Cert));

                        return new SelfSignedCertFixture(dir, pfx, root, password);
                    }

                    public void Dispose()
                    {
                        try { Directory.Delete(DirectoryPath, recursive: true); } catch { }
                    }
                }
    }
}
