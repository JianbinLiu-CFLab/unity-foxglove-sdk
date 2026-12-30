// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Certificate distributor start rollback and client shutdown ownership.

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Transport;
using Xunit;
using System.Collections.Generic;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Phase", "187")]
    [Trait("Domain", "Transport")]
    public sealed class CertificateDistributorLifecycleTests
    {
        [Theory]
        [InlineData("\r\n", true)]
        [InlineData("\n", false)]
        [InlineData("\r", false)]
        public void CertificateRequestsRequireCompleteHttpLines(string terminator, bool served)
        {
            var path = CreateCertificateFixture("line-test");
            try
            {
                using var distributor = new FoxgloveCertificateDistributor(path);
                distributor.Start("127.0.0.1", 0);
                var body = ReadHttpBody(GetListenerEndpoint(distributor), "/rootCA.crt", terminator);
                Assert.Equal(served ? "line-test" : string.Empty, body);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void BindFailureDoesNotPublishRunningStateAndCanRetry()
        {
            var certificatePath = CreateCertificateFixture();
            var blocker = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                blocker.Server.ExclusiveAddressUse = true;
                blocker.Start();
                var port = ((IPEndPoint)blocker.LocalEndpoint).Port;

                using var distributor = new FoxgloveCertificateDistributor(certificatePath);
                Assert.ThrowsAny<SocketException>(() => distributor.Start("127.0.0.1", port));
                Assert.False(distributor.IsRunning);

                blocker.Stop();
                distributor.Start("127.0.0.1", port);
                Assert.True(distributor.IsRunning);

                distributor.Stop();
                Assert.False(distributor.IsRunning);
            }
            finally
            {
                blocker.Stop();
                File.Delete(certificatePath);
            }
        }

        [Fact]
        public void FingerprintAndDownloadRemainBoundToStartedCertificateSnapshot()
        {
            var certificatePath = CreateCertificateFixture("certificate-A");
            var distributor = new FoxgloveCertificateDistributor(
                certificatePath,
                clientIoTimeoutMs: 5000);
            try
            {
                distributor.Start("127.0.0.1", 0);
                var firstEndpoint = GetListenerEndpoint(distributor);
                var fingerprintA = FoxgloveCertificateDistributor.ComputeSha256Fingerprint(certificatePath);
                var pageA = ReadHttpBody(firstEndpoint, "/");
                var downloadA = ReadHttpBody(firstEndpoint, "/rootCA.crt");

                Assert.Contains(fingerprintA, pageA, StringComparison.Ordinal);
                Assert.Equal("certificate-A", downloadA);

                File.WriteAllText(certificatePath, "certificate-B", Encoding.ASCII);
                var pageAfterMutation = ReadHttpBody(GetListenerEndpoint(distributor), "/");
                var downloadAfterMutation = ReadHttpBody(GetListenerEndpoint(distributor), "/rootCA.crt");

                Assert.Contains(fingerprintA, pageAfterMutation, StringComparison.Ordinal);
                Assert.Equal("certificate-A", downloadAfterMutation);

                distributor.Stop();
                distributor.Start("127.0.0.1", 0);
                var secondEndpoint = GetListenerEndpoint(distributor);
                var fingerprintB = FoxgloveCertificateDistributor.ComputeSha256Fingerprint(certificatePath);
                Assert.NotEqual(fingerprintA, fingerprintB);
                Assert.Contains(fingerprintB, ReadHttpBody(secondEndpoint, "/"), StringComparison.Ordinal);
                Assert.Equal("certificate-B", ReadHttpBody(secondEndpoint, "/rootCA.crt"));
            }
            finally
            {
                distributor.Dispose();
                File.Delete(certificatePath);
            }
        }

        [Fact]
        public void OptionalPemDownloadRemainsBoundToStartedSnapshot()
        {
            var certificatePath = CreateCertificateFixture("certificate-A");
            var pemPath = CreateCertificateFixture("pem-A");
            var distributor = new FoxgloveCertificateDistributor(certificatePath, pemPath);
            try
            {
                distributor.Start("127.0.0.1", 0);
                var endpoint = GetListenerEndpoint(distributor);
                Assert.Equal("pem-A", ReadHttpBody(endpoint, "/rootCA.pem"));

                File.WriteAllText(pemPath, "pem-B", Encoding.ASCII);
                Assert.Equal("pem-A", ReadHttpBody(GetListenerEndpoint(distributor), "/rootCA.pem"));
            }
            finally
            {
                distributor.Dispose();
                File.Delete(certificatePath);
                File.Delete(pemPath);
            }
        }

        [Fact]
        public void DisposeAbortsPartialClientAndWaitsForHandlerExit()
        {
            var certificatePath = CreateCertificateFixture();
            var distributor = new FoxgloveCertificateDistributor(
                certificatePath,
                clientIoTimeoutMs: 5000);
            try
            {
                distributor.Start("127.0.0.1", 0);
                var endpoint = GetListenerEndpoint(distributor);
                using var client = new TcpClient();
                client.Connect(endpoint.Address, endpoint.Port);
                var partialRequest = Encoding.ASCII.GetBytes("GET /partial");
                client.GetStream().Write(partialRequest, 0, partialRequest.Length);

                Assert.True(
                    SpinWait.SpinUntil(() => GetActiveClientHandlerCount(distributor) == 1, 2000),
                    "The partial client must be owned by a handler before Dispose starts.");

                var elapsed = Stopwatch.StartNew();
                distributor.Dispose();
                elapsed.Stop();

                Assert.False(distributor.IsRunning);
                Assert.Equal(0, GetActiveClientHandlerCount(distributor));
                Assert.True(
                    elapsed.Elapsed < TimeSpan.FromSeconds(3),
                    $"Closing an owned client should interrupt I/O promptly; elapsed={elapsed.Elapsed}.");
            }
            finally
            {
                distributor.Dispose();
                File.Delete(certificatePath);
            }
        }

        [Fact]
        public async Task DisposeReturnsBoundedlyWithoutDisposingActiveHandlerSignal()
        {
            var certificatePath = CreateCertificateFixture();
            var distributor = new FoxgloveCertificateDistributor(certificatePath);
            var handlersIdle = Assert.IsType<ManualResetEventSlim>(
                RequiredField("_clientHandlersIdle").GetValue(distributor));
            var simulatedClient = new TcpClient();
            Task disposeTask = null;
            try
            {
                RequiredField("_activeClientHandlers").SetValue(distributor, 1);
                handlersIdle.Reset();

                disposeTask = Task.Run(distributor.Dispose);
                var completed = await Task.WhenAny(
                    disposeTask,
                    Task.Delay(TimeSpan.FromSeconds(2)));
                Assert.True(
                    ReferenceEquals(completed, disposeTask),
                    "Dispose waited without a bound for an active client handler.");
                await disposeTask;

                var complete = typeof(FoxgloveCertificateDistributor).GetMethod(
                    "CompleteClientHandler",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException(
                        "The certificate distributor handler completion boundary is missing.");
                complete.Invoke(distributor, new object[] { simulatedClient });
                Assert.Equal(0, GetActiveClientHandlerCount(distributor));
            }
            finally
            {
                if (disposeTask != null && !disposeTask.IsCompleted)
                {
                    RequiredField("_activeClientHandlers").SetValue(distributor, 0);
                    handlersIdle.Set();
                    var completed = await Task.WhenAny(
                        disposeTask,
                        Task.Delay(TimeSpan.FromSeconds(2)));
                    Assert.True(ReferenceEquals(completed, disposeTask));
                    await disposeTask;
                }
                simulatedClient.Dispose();
                distributor.Dispose();
                File.Delete(certificatePath);
            }
        }

        private static string CreateCertificateFixture(string contents = "phase187-certificate-fixture")
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path, contents, Encoding.ASCII);
            return path;
        }

        private static string ReadHttpBody(IPEndPoint endpoint, string path, string terminator = "\r\n")
        {
            using var client = new TcpClient();
            client.Connect(endpoint.Address, endpoint.Port);
            using var stream = client.GetStream();
            stream.ReadTimeout = 5000;
            stream.WriteTimeout = 5000;
            var request = Encoding.ASCII.GetBytes(
                $"GET {path} HTTP/1.1{terminator}Host: localhost\r\nConnection: close\r\n\r\n");
            stream.Write(request, 0, request.Length);
            using var response = new MemoryStream();
            var buffer = new byte[1024];
            int read;
            try
            {
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    response.Write(buffer, 0, read);
            }
            catch (IOException exception) when (terminator != "\r\n" && response.Length == 0
                && exception.InnerException is SocketException socket && socket.SocketErrorCode == SocketError.ConnectionReset)
            {
                return string.Empty;
            }

            var text = Encoding.UTF8.GetString(response.ToArray());
            var separator = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return separator >= 0 ? text.Substring(separator + 4) : text;
        }

        private static IPEndPoint GetListenerEndpoint(FoxgloveCertificateDistributor distributor)
        {
            var field = typeof(FoxgloveCertificateDistributor).GetField(
                "_listener",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var listener = Assert.IsType<TcpListener>(field?.GetValue(distributor));
            return Assert.IsType<IPEndPoint>(listener.LocalEndpoint);
        }

        private static int GetActiveClientHandlerCount(FoxgloveCertificateDistributor distributor)
        {
            return Assert.IsType<int>(
                RequiredField("_activeClientHandlers").GetValue(distributor));
        }

        private static FieldInfo RequiredField(string name)
            => typeof(FoxgloveCertificateDistributor).GetField(
                   name,
                   BindingFlags.Instance | BindingFlags.NonPublic)
               ?? throw new InvalidOperationException(
                   "Required certificate distributor field is missing: " + name);

        [Fact]
                public void CertificateDistributorServesExpectedHttpResponsesAndIgnoresIdleTimeout()
                {
                    using var fixture = SelfSignedCertFixture.Create();
                    var port = GetFreeTcpPort();
                    var logger = new CaptureLogger();
                    using (var distributor = new FoxgloveCertificateDistributor(
                        fixture.RootCaPath,
                        logger: logger,
                        clientIoTimeoutMs: 100))
                    {
                        distributor.Start("127.0.0.1", port);

                        var rootPage = SendHttpGet(port, "/");
                        Assert.StartsWith("HTTP/1.1 200", rootPage, StringComparison.Ordinal);
                        Assert.Contains(distributor.RootCaSha256Fingerprint, rootPage, StringComparison.Ordinal);

                        var crt = SendHttpGet(port, "/rootCA.crt");
                        Assert.StartsWith("HTTP/1.1 200", crt, StringComparison.Ordinal);
                        Assert.Contains("application/x-x509-ca-cert", crt, StringComparison.Ordinal);

                        var missing = SendHttpGet(port, "/missing");
                        Assert.StartsWith("HTTP/1.1 404", missing, StringComparison.Ordinal);

                        using (var idleClient = new TcpClient())
                        {
                            idleClient.Connect("127.0.0.1", port);
                            SpinWait.SpinUntil(() => logger.ErrorCount > 0, 600);
                        }

                        distributor.Stop();
                        Assert.Equal(0, logger.ErrorCount);
                    }

                    using var listener = new TcpListener(IPAddress.Loopback, port);
                    listener.Start();
                    listener.Stop();
                }

        private const int TestTimeoutMs = 5000;

        private static string SendHttpGet(int port, string target)
                {
                    using var client = new TcpClient();
                    client.Connect("127.0.0.1", port);
                    using var stream = client.GetStream();
                    stream.ReadTimeout = TestTimeoutMs;
                    stream.WriteTimeout = TestTimeoutMs;
                    var request = Encoding.ASCII.GetBytes(
                        $"GET {target} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n");
                    stream.Write(request, 0, request.Length);
                    stream.Flush();
                    using var output = new MemoryStream();
                    var buffer = new byte[1024];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                        output.Write(buffer, 0, read);
                    return Encoding.UTF8.GetString(output.ToArray());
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
