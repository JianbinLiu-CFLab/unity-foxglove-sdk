// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class CertificateDistributorLimitsTests
    {
        [Fact]
        public void HttpLineAndCertificateSizeLimitsEnforced()
        {
            var exactMaxLine = new string('A', 4094);
            using (var exactStream = new MemoryStream(Encoding.ASCII.GetBytes(exactMaxLine + "\r\n")))
                Assert.Equal(exactMaxLine, HttpRequestSyntax.ReadLine(exactStream, 4096));

            using (var crAtCapStream = new MemoryStream(Encoding.ASCII.GetBytes(new string('A', 4095) + "\r\n")))
                Assert.Throws<InvalidDataException>(() => HttpRequestSyntax.ReadLine(crAtCapStream, 4096));

            using (var overlongStream = new MemoryStream(Encoding.ASCII.GetBytes(new string('A', 4097) + "\r\n")))
                Assert.Throws<InvalidDataException>(() => HttpRequestSyntax.ReadLine(overlongStream, 4096));

            var certPath = Path.GetTempFileName();
            var oversizedCertPath = Path.GetTempFileName();
            try
            {
                File.WriteAllText(certPath, "p48-cert-ok", Encoding.ASCII);
                File.WriteAllBytes(oversizedCertPath, new byte[(1024 * 1024) + 1]);

                using (var oversizedDist = new FoxgloveCertificateDistributor(oversizedCertPath))
                {
                    Assert.Throws<InvalidOperationException>(() => oversizedDist.Start("127.0.0.1", 0));
                    Assert.False(oversizedDist.IsRunning);
                }

                using var distributor = new FoxgloveCertificateDistributor(certPath, oversizedCertPath, clientIoTimeoutMs: 5000);
                distributor.Start("127.0.0.1", 0);
                var listenerField = typeof(FoxgloveCertificateDistributor).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic);
                var listener = Assert.IsType<TcpListener>(listenerField?.GetValue(distributor));
                var endpoint = Assert.IsType<IPEndPoint>(listener.LocalEndpoint);

                var validResp = SendRawHttp(endpoint, "GET /rootCA.crt HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
                Assert.EndsWith("\r\n\r\np48-cert-ok", validResp, StringComparison.Ordinal);

                var exactBoundaryHeader = "X-Pad: " + new string('b', 4094 - 7);
                var boundaryResp = SendRawHttp(endpoint, "GET /rootCA.crt HTTP/1.1\r\nHost: localhost\r\n" + exactBoundaryHeader + "\r\nConnection: close\r\n\r\n");
                Assert.EndsWith("\r\n\r\np48-cert-ok", boundaryResp, StringComparison.Ordinal);

                var overlongRequestLine = "GET /rootCA.crt HTTP/1.1" + new string(' ', 4096) + "\r\nHost: localhost\r\n\r\n";
                var overlongReqResp = SendRawHttp(endpoint, overlongRequestLine);
                Assert.DoesNotContain("p48-cert-ok", overlongReqResp, StringComparison.Ordinal);
                Assert.DoesNotContain("HTTP/1.1 200", overlongReqResp, StringComparison.Ordinal);

                var overlongHeader = "X-Pad: " + new string('c', 4090);
                var overlongHdrResp = SendRawHttp(endpoint, "GET /rootCA.crt HTTP/1.1\r\nHost: localhost\r\n" + overlongHeader + "\r\n\r\n");
                Assert.DoesNotContain("p48-cert-ok", overlongHdrResp, StringComparison.Ordinal);
                Assert.DoesNotContain("HTTP/1.1 200", overlongHdrResp, StringComparison.Ordinal);

                var oversizedPemResp = SendRawHttp(endpoint, "GET /rootCA.pem HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
                Assert.DoesNotContain("HTTP/1.1 200", oversizedPemResp, StringComparison.Ordinal);
            }
            finally
            {
                if (File.Exists(certPath)) File.Delete(certPath);
                if (File.Exists(oversizedCertPath)) File.Delete(oversizedCertPath);
            }
        }

        private static string SendRawHttp(IPEndPoint endpoint, string rawRequest)
        {
            using var client = new TcpClient();
            client.Connect(endpoint.Address, endpoint.Port);
            using var stream = client.GetStream();
            stream.ReadTimeout = 5000;
            stream.WriteTimeout = 5000;
            var payload = Encoding.ASCII.GetBytes(rawRequest);
            try
            {
                stream.Write(payload, 0, payload.Length);
            }
            catch (IOException ex) when (ex.InnerException is SocketException sockEx
                                         && (sockEx.SocketErrorCode == SocketError.ConnectionReset
                                             || sockEx.SocketErrorCode == SocketError.ConnectionAborted
                                             || sockEx.SocketErrorCode == SocketError.Shutdown))
            {
                return string.Empty;
            }
            using var response = new MemoryStream();
            var buffer = new byte[1024];
            try
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    response.Write(buffer, 0, read);
            }
            catch (IOException ex) when (ex.InnerException is SocketException sockEx
                                         && sockEx.SocketErrorCode == SocketError.TimedOut)
            {
                throw new TimeoutException("Timed out reading HTTP response from FoxgloveCertificateDistributor.", ex);
            }
            catch (IOException ex) when (ex.InnerException is SocketException sockEx
                                         && (sockEx.SocketErrorCode == SocketError.ConnectionReset
                                             || sockEx.SocketErrorCode == SocketError.ConnectionAborted
                                             || sockEx.SocketErrorCode == SocketError.Shutdown))
            {
                // Server closed/reset the connection while rejecting an invalid or overlong request.
            }
            return Encoding.UTF8.GetString(response.ToArray());
        }
    }
}
