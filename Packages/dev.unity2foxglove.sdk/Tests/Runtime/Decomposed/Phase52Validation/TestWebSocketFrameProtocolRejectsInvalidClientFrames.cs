// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validate Phase 52 Unity-native WSS/TLS transport extension,
// shared stream-based WebSocket core, token gating, certificate
// distribution, and secure/plain transport regressions.

using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Reflection;
using System.Threading;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase52Validation.
    /// </summary>
    public static partial class Phase52Validation
    {
        private static void TestWebSocketFrameProtocolRejectsInvalidClientFrames()
        {
            Check(ReadFrameFromBytes(BuildClientFrame(WsOpcode.Text, Encoding.UTF8.GetBytes("hi"), masked: false, fin: true)) == null,
                "52B-5: client frames without masking are rejected");

            Check(ReadFrameFromBytes(BuildClientFrame(WsOpcode.Ping, Encoding.UTF8.GetBytes("x"), masked: true, fin: false)) == null,
                "52B-5b: fragmented control frames are rejected");

            Check(ReadFrameFromBytes(BuildClientFrame(WsOpcode.Ping, new byte[126], masked: true, fin: true)) == null,
                "52B-5c: oversized control frames are rejected before dispatch");

            using (var oversized = new MemoryStream(BuildOversizedMaskedFrameHeader()))
            {
                var rejected = !WsFrameCodec.TryReadFrame(oversized, out var frame) && frame == null;
                Check(rejected && oversized.Position == WsFrameCodec.MaxFrameHeaderBytes,
                    "52B-5c2: oversized masked data frames are rejected before reading mask bytes");
            }

            Check(ReadFrameFromBytes(BuildClientFrame(WsOpcode.Text, Encoding.UTF8.GetBytes("hi"), masked: true, fin: true, reservedBits: 0x40)) == null,
                "52B-5d: client frames with RSV bits are rejected when no extension is negotiated");

            var continuation = ReadFrameFromBytes(BuildClientFrame(0x0, Encoding.UTF8.GetBytes("tail"), masked: true, fin: true));
            Check(continuation != null && continuation.Opcode == WsOpcode.Continuation,
                "52B-5e: continuation frames decode for transport-level fragmentation handling");

            Check(ReadFrameFromBytes(BuildClientFrame(0x3, Encoding.UTF8.GetBytes("reserved"), masked: true, fin: true)) == null,
                "52B-5f: reserved data opcodes are rejected");
        }

        private static void TestWebSocketFrameProtocolDecodesMaskedClientFrame()
        {
            var payload = Encoding.UTF8.GetBytes("known masked client frame");
            var frame = ReadFrameFromBytes(BuildClientFrame(WsOpcode.Binary, payload, masked: true, fin: true));

            Check(frame != null, "52B-4c: masked client frame decodes");
            Check(frame != null && frame.Fin, "52B-4d: decoded client frame preserves FIN");
            Check(frame != null && frame.Opcode == WsOpcode.Binary,
                "52B-4e: decoded client frame preserves opcode");
            Check(frame != null && frame.Payload.SequenceEqual(payload),
                "52B-4f: decoded client frame payload is unmasked");
        }

        private static void TestSendQueueZeroByteLimitKeepsProtocolFramesUsable()
        {
            var queue = new WsSendQueue(maxFrames: 1, maxQueuedBytes: 0);
            var result = queue.Enqueue(new QueuedFrame(
                WsOpcode.Text,
                Encoding.UTF8.GetBytes(new string('s', 128)),
                FramePriority.Control));

            Check(result.Accepted && !result.ShouldDisconnect,
                "52B-5f1: zero configured send-queue byte limit falls back to a usable default");
            Check(queue.QueuedBytes == 128,
                "52B-5f2: normalized send-queue byte limit accounts for queued protocol bytes");
            Check(ManagedWebSocketOptions.NormalizeMaxQueuedBytes(0) == ManagedWebSocketOptions.DefaultMaxQueuedBytes,
                "52B-5f3: queue byte-limit normalization is shared with transport stats");
        }

        private static void TestClientConnectedExceptionDisconnectsRegisteredClient()
        {
            var port = GetFreeTcpPort();
            var logger = new Phase52CaptureLogger();
            using var backend = new ManagedWsBackend(logger);
            backend.OnClientConnected += _ => throw new InvalidOperationException("phase52 connected event failure");
            backend.Start("127.0.0.1", port);

            using var client = new TcpClient();
            client.ReceiveTimeout = TestTimeoutMs;
            client.SendTimeout = TestTimeoutMs;
            client.Connect("127.0.0.1", port);
            using var stream = client.GetStream();
            stream.ReadTimeout = TestTimeoutMs;
            stream.WriteTimeout = TestTimeoutMs;

            WriteHandshake(stream, "/", origin: null);
            var response = ReadHttpResponse(stream);
            Check(response.StartsWith("HTTP/1.1 101", StringComparison.Ordinal),
                "52B-5g: test client completes the WebSocket upgrade before connected event failure");

            WaitUntil(() => backend.GetStatsSnapshot().ActiveClientCount == 0, TestTimeoutMs);
            Check(backend.GetStatsSnapshot().ActiveClientCount == 0,
                "52B-5h: connected event failures disconnect the already registered client");
        }

        private static void TestManagedBackendStopDisposesCancellationSource()
        {
            var port = GetFreeTcpPort();
            using var backend = new ManagedWsBackend();
            backend.Start("127.0.0.1", port);

            var ctsField = typeof(ManagedWsBackend).GetField("_cts", BindingFlags.Instance | BindingFlags.NonPublic);
            var firstCts = (CancellationTokenSource)ctsField.GetValue(backend);
            backend.Stop();

            CheckThrows<ObjectDisposedException>(() =>
            {
                var _ = firstCts.Token;
            }, "52B-6: Stop disposes the previous cancellation token source before restart");

            backend.Start("127.0.0.1", port);
            backend.Stop();
        }

        private static void TestManagerDefaultsAllowFoxgloveWebOrigin()
        {
            // 52A-4c..4e retired under Plan 230-P2 (covered by RuntimeClockAndLifecycleTests).
        }

        private static void TestHostedFoxgloveWebUrlMatchesOfficialSdk()
        {
            var localPlain = FoxgloveAppUrl.BuildHostedWebSocketUrl("127.0.0.1", 8765, secure: false);
            Check(localPlain == "https://app.foxglove.dev?ds=foxglove-websocket&ds.url=ws%3A%2F%2F127.0.0.1%3A8765",
                "52A-5: hosted Foxglove Web URL uses official SDK plain ws loopback format");
            Check(!localPlain.Contains("wss%3A%2F%2F"),
                "52A-5b: local plain web URL does not force WSS");

            var secureWithLayout = FoxgloveAppUrl.BuildHostedWebSocketUrl(
                "my.robot.dev",
                9999,
                secure: true,
                layoutId: "lay_123",
                openInDesktop: true);
            Check(secureWithLayout == "https://app.foxglove.dev?ds=foxglove-websocket&ds.url=wss%3A%2F%2Fmy.robot.dev%3A9999&layoutId=lay_123&openIn=desktop",
                "52A-5c: hosted Foxglove Web URL can still represent WSS and layout/openIn options");

            var redacted = FoxgloveAppUrl.BuildHostedWebSocketUrl(
                "0.0.0.0",
                8765,
                secure: false,
                token: "secret token",
                redactToken: true);
            Check(redacted.Contains("ws%3A%2F%2F127.0.0.1%3A8765%3Ftoken%3DREDACTED"),
                "52A-5d: displayed web URL maps wildcard bind host to loopback and redacts token");

            var secureDocs = ReadRepoText("Packages/dev.unity2foxglove.sdk/Documentation~/en/15_Secure_WSS.md");
            Check(secureDocs.Contains("official Foxglove SDK")
                  && secureDocs.Contains("WSS is not required for hosted Foxglove Web on local loopback"),
                "52A-5e: WSS docs explain official SDK plain loopback Web behavior");
        }

        private static void TestRemoteFileDesktopUrlMatchesFoxgloveShareableLinks()
        {
            var remoteFile = FoxgloveAppUrl.BuildRemoteFileDesktopUrl("http://127.0.0.1:8891/v1/files/local-mcap.mcap");
            Check(remoteFile == "foxglove://open?ds=remote-file&ds.url=http%3A%2F%2F127.0.0.1%3A8891%2Fv1%2Ffiles%2Flocal-mcap.mcap",
                "52A-5f: remote file desktop URL uses Foxglove shareable link remote-file datasource");

            var withSpace = FoxgloveAppUrl.BuildRemoteFileDesktopUrl("http://127.0.0.1:8891/v1/files/my run.mcap");
            Check(withSpace.Contains("my%20run.mcap"),
                "52A-5g: remote file desktop URL escapes the MCAP URL for ds.url");
        }

        private static void TestCertificateDistributorServesRootAndFingerprint()
        {
            using var fixture = Phase52CertificateFixture.Create();
            var port = GetFreeTcpPort();
            using var distributor = new FoxgloveCertificateDistributor(fixture.RootCaPath);
            distributor.Start("127.0.0.1", port);

            var rootPage = SendHttpGet(port, "/");
            Check(rootPage.StartsWith("HTTP/1.1 200", StringComparison.Ordinal),
                "52D-1: distributor root page returns 200");
            Check(rootPage.Contains(distributor.RootCaSha256Fingerprint),
                "52D-1b: root page includes SHA-256 fingerprint");

            var crt = SendHttpGet(port, "/rootCA.crt");
            Check(crt.StartsWith("HTTP/1.1 200", StringComparison.Ordinal),
                "52D-1c: root CA endpoint returns 200");
            Check(crt.Contains("application/x-x509-ca-cert"),
                "52D-1d: root CA endpoint uses certificate content type");

            var missing = SendHttpGet(port, "/missing");
            Check(missing.StartsWith("HTTP/1.1 404", StringComparison.Ordinal),
                "52D-1e: unknown distributor path returns 404");

            distributor.Stop();
            using var listener = new TcpListener(System.Net.IPAddress.Parse("127.0.0.1"), port);
            listener.Start();
            listener.Stop();
            Check(true, "52D-1f: distributor stop releases listener port");

            using var localhostDistributor = new FoxgloveCertificateDistributor(fixture.RootCaPath);
            localhostDistributor.Start("localhost", port);
            var localhostPage = SendHttpGet(port, "/");
            Check(localhostPage.StartsWith("HTTP/1.1 200", StringComparison.Ordinal),
                "52D-1g: distributor accepts localhost bind alias");
            localhostDistributor.Stop();
        }

        private static void TestCertificateDistributorIgnoresIdleClientTimeout()
        {
            using var fixture = Phase52CertificateFixture.Create();
            var port = GetFreeTcpPort();
            var logger = new Phase52CaptureLogger();
            using var distributor = new FoxgloveCertificateDistributor(
                fixture.RootCaPath,
                logger: logger,
                clientIoTimeoutMs: CertificateDistributorIdleTimeoutTestMs);
            distributor.Start("127.0.0.1", port);

            using (var client = new TcpClient())
            {
                client.Connect("127.0.0.1", port);
                WaitUntil(() => logger.ErrorCount > 0, CertificateDistributorIdleTimeoutTestMs + 500);
            }

            distributor.Stop();
            Check(logger.ErrorCount == 0,
                "52D-1h: distributor ignores idle browser preconnect/read timeout as normal client IO");
        }

        private static void TestManagerSourceClosesBackendSelectionPath()
        {
            var certGeneratorSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");

            Check(!certGeneratorSource.Contains("certutil")
                  && !certGeneratorSource.Contains("security add-trusted-cert")
                  && !certGeneratorSource.Contains("update-ca-certificates"),
                "52C-1l: certificate generator does not silently import OS trust");
            Check(!certGeneratorSource.Contains("winget", StringComparison.OrdinalIgnoreCase)
                  && !certGeneratorSource.Contains("choco", StringComparison.OrdinalIgnoreCase)
                  && !certGeneratorSource.Contains("brew install", StringComparison.OrdinalIgnoreCase)
                  && !certGeneratorSource.Contains("apt install", StringComparison.OrdinalIgnoreCase),
                "52C-1l2: certificate generator does not silently install OpenSSL");
            Check(!certGeneratorSource.Contains("new CertificateRequest"),
                "52C-1m1: built-in certificate backend does not depend on CertificateRequest");
            Check(!certGeneratorSource.Contains("Array.Empty<string>(),\n                ToArray(context.IpAddresses)"),
                "52C-1m1b: built-in certificate backend writes 127.0.0.1 as an IP SAN, not a URI SAN");
        }
    }
}
