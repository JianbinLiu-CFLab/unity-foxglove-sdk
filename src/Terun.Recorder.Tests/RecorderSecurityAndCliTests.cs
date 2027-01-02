// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Security policy, CLI parsing, option validation, path-traversal, TOCTOU, and translator tests.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Terun.Recorder.Tests
{
    public sealed class RecorderSecurityAndCliTests
    {
        [Fact]
        public void ValidateRequiresAtLeastOneOutputSwitch()
        {
            var options = new RecorderOptions();
            Assert.Throws<InvalidOperationException>(() => options.Validate());
        }

        [Fact]
        public void NonLoopbackFoxgloveRejectsMissingTlsOrTokenAndValidatesBindHostAndPort()
        {
            var missingTls = new RecorderOptions
            {
                EnableFoxgloveWs = true,
                FoxgloveHost = "0.0.0.0",
                FoxgloveSharedToken = "secret-token",
            };
            var exTls = Assert.Throws<InvalidOperationException>(() => missingTls.Validate());
            Assert.Contains("WSS TLS", exTls.Message, StringComparison.OrdinalIgnoreCase);

            var missingToken = new RecorderOptions
            {
                EnableFoxgloveWs = true,
                FoxgloveHost = "192.168.10.20",
                FoxgloveTls = new FoxgloveTlsOptions { CertificatePfxPath = "server.pfx" },
            };
            var exToken = Assert.Throws<InvalidOperationException>(() => missingToken.Validate());
            Assert.Contains("FOXGLOVE_SHARED_TOKEN", exToken.Message, StringComparison.Ordinal);

            new RecorderOptions
            {
                EnableFoxgloveWs = true,
                FoxgloveHost = "0.0.0.0",
                FoxgloveTls = new FoxgloveTlsOptions { CertificatePfxPath = "server.pfx" },
                FoxgloveSharedToken = "secret-token",
            }.Validate();

            foreach (var loopback in new[] { "127.0.0.1", "localhost", "::1", "[::1]" })
            {
                new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    FoxgloveHost = loopback,
                }.Validate();
            }

            foreach (var invalidHost in new[] { "[127.0.0.1]", "[localhost]", "[::1]:9999", "127.0.0.1:8765", "bad host" })
            {
                Assert.Throws<ArgumentException>(() => new RecorderOptions
                {
                    EnableFoxgloveWs = true,
                    FoxgloveHost = invalidHost,
                }.Validate());
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => new RecorderOptions
            {
                EnableFoxgloveWs = true,
                FoxglovePort = -1,
            }.Validate());
            Assert.Throws<ArgumentOutOfRangeException>(() => new RecorderOptions
            {
                EnableFoxgloveWs = true,
                FoxglovePort = 70_000,
            }.Validate());
        }

        [Fact]
        public void RemoteRerunEndpointRejectsInsecureMalformedAndUserinfoWithoutCredentialLeak()
        {
            var insecureRemote = new RecorderOptions
            {
                EnableRerunLive = true,
                RerunGrpcEndpoint = "rerun+http://remote.example.invalid:9876/proxy",
                AllowInsecureRemoteRerunEndpoint = false,
            };
            Assert.Throws<InvalidOperationException>(() => insecureRemote.Validate());

            // Secure remote TLS endpoint and explicit insecure opt-in are both accepted.
            new RecorderOptions
            {
                EnableRerunLive = true,
                RerunGrpcEndpoint = "rerun+https://remote.example.invalid:9876/proxy",
                AllowInsecureRemoteRerunEndpoint = false,
            }.Validate();

            new RecorderOptions
            {
                EnableRerunLive = true,
                RerunGrpcEndpoint = "rerun+http://remote.example.invalid:9876/proxy",
                AllowInsecureRemoteRerunEndpoint = true,
            }.Validate();

            new RecorderOptions
            {
                EnableRerunLive = true,
                RerunGrpcEndpoint = "rerun+http://[::1]:9876/proxy",
            }.Validate();

            // Userinfo credentials must be rejected and never echoed in the exception message.
            var credEx = Assert.Throws<ArgumentException>(() => new RecorderOptions
            {
                EnableRerunLive = true,
                RerunGrpcEndpoint = "rerun+https://alice:s3cr3t-pass@remote.example.invalid:9876/proxy",
            }.Validate());
            Assert.DoesNotContain("s3cr3t-pass", credEx.Message, StringComparison.Ordinal);

            // Differential URI / bracket / port bypass attempts must all be rejected.
            foreach (var badUrl in new[]
            {
                "RERUN+HTTP://127.0.0.1:9876/proxy",
                "rerun+http://127.0.0.1:+9876/proxy",
                "rerun+http://127.0.0.1: 9876/proxy",
                "rerun+http:// 127.0.0.1:9876/proxy",
                "rerun+http://::1:9876/proxy",
                "rerun+http://[127.0.0.1]:9876/proxy",
                "rerun+http://[localhost]:9876/proxy",
                "rerun+http://[::1]:9999:9876/proxy",
                "rerun+https://remote.example.invalid:9876/proxy?token=abc",
            })
            {
                Assert.ThrowsAny<ArgumentException>(() => new RecorderOptions
                {
                    EnableRerunLive = true,
                    RerunGrpcEndpoint = badUrl,
                    AllowInsecureRemoteRerunEndpoint = true,
                }.Validate());
            }
        }

        [Fact]
        public void FilePrefixRejectsPathTraversalAndAbsolutePaths()
        {
            foreach (var badPrefix in new[] { ".", "..", "../escape", "../../escape", "sub/name", @"sub\name", "/tmp/escape", @"C:\escape", "a:b" })
            {
                var options = new RecorderOptions
                {
                    EnableMcap = true,
                    Rotation = new FileRotationPolicy { FilePrefix = badPrefix },
                };
                Assert.Throws<ArgumentException>(() => options.Validate());
            }
        }

        [Fact]
        public void RecorderHostSnapshotsMutableOptionsPreventingPostValidationBypass()
        {
            var options = new RecorderOptions
            {
                EnableFoxgloveWs = true,
                EnableHostMetrics = false,
                FoxgloveHost = "127.0.0.1",
                FoxglovePort = 0,
            };

            using var host = new RecorderHost(options);
            // Mutate caller object after validation; host must ignore mutations.
            options.FoxgloveHost = "0.0.0.0";
            options.FoxglovePort = -1;
            options.Rotation.FilePrefix = "../../escape";

            host.Start();
            Assert.NotNull(host.FoxgloveBoundPort);
            host.Stop();
        }

        [Fact]
        public void RerunOnlyWithInboundSubscriptionsAndBlankTopicFailAtStartup()
        {
            var options = new RecorderOptions
            {
                EnableRerunRrd = true,
                EnableFoxgloveWs = false,
                InboundSubscriptions = new List<string> { "/client/cmd" },
            };
            var ex = Assert.Throws<InvalidOperationException>(() => options.Validate());
            Assert.Contains("Rerun does not support inbound data", ex.Message, StringComparison.OrdinalIgnoreCase);

            Assert.Throws<ArgumentException>(() => new RecorderOptions
            {
                EnableFoxgloveWs = true,
                InboundSubscriptions = new List<string> { "   " },
            }.Validate());

            new RecorderOptions
            {
                EnableFoxgloveWs = true,
                EnableRerunRrd = true,
                InboundSubscriptions = new List<string> { "/client/cmd" },
            }.Validate();
        }

        [Fact]
        public void CliParsesSwitchesRotationAndExistingSdkEnvironmentVariables()
        {
            Assert.Equal("FOXGLOVE_SHARED_TOKEN", RecorderEnvironment.SharedTokenVariable);
            Assert.Equal("FOXGLOVE_CERTIFICATE_PASSWORD", RecorderEnvironment.TlsPasswordVariable);
            Assert.Equal("UNITY2RERUN_LIVE_AUTH_TOKEN", RecorderEnvironment.RerunAuthTokenVariable);

            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [RecorderEnvironment.SharedTokenVariable] = "env-token",
                [RecorderEnvironment.TlsPfxPathVariable] = "/certs/env.pfx",
                [RecorderEnvironment.TlsPasswordVariable] = "pfx-pass",
                [RecorderEnvironment.RerunAuthTokenVariable] = "rr-token",
            };

            var ok = RecorderCli.TryParse(
                new[]
                {
                    "--foxglove-ws",
                    "--mcap",
                    "--rerun-live",
                    "--rerun-rrd",
                    "--tls-pfx", "/certs/cli-override.pfx",
                    "--mcap-compression", "none",
                    "--output-dir", Path.Combine("build", "tmp", "rec-out"),
                    "--file-prefix", "unit",
                    "--max-file-bytes", "4096",
                    "--max-file-seconds", "1.5",
                    "--rerun-compression", "none",
                    "--duration-seconds", "2",
                    "--subscribe", "/robot/cmd",
                },
                out var options,
                out var showHelp,
                out var error,
                name => env.TryGetValue(name, out var val) ? val : null);

            Assert.True(ok, error);
            Assert.False(showHelp);
            Assert.True(options.EnableFoxgloveWs);
            Assert.True(options.EnableMcap);
            Assert.True(options.EnableRerunLive);
            Assert.True(options.EnableRerunRrd);
            Assert.Equal(string.Empty, options.McapCompression);
            Assert.Equal("unit", options.Rotation.FilePrefix);
            Assert.Equal(4096, options.Rotation.MaxFileBytes);
            Assert.Equal(TimeSpan.FromSeconds(1.5), options.Rotation.MaxFileDuration);
            Assert.Equal("env-token", options.FoxgloveSharedToken);
            Assert.Equal("/certs/cli-override.pfx", options.FoxgloveTls.CertificatePfxPath);
            Assert.Equal("pfx-pass", options.FoxgloveTls.CertificatePassword);
            Assert.Equal("rr-token", options.RerunAuthToken);
            Assert.Contains("/robot/cmd", options.InboundSubscriptions);

            Assert.True(RecorderCli.TryParse(new[] { "--help" }, out _, out showHelp, out _));
            Assert.True(showHelp);

            Assert.False(RecorderCli.TryParse(new[] { "--bogus" }, out _, out _, out error));
            Assert.Contains("Unknown option", error, StringComparison.Ordinal);
            Assert.False(RecorderCli.TryParse(new[] { "--max-file-bytes" }, out _, out _, out _));
            Assert.False(RecorderCli.TryParse(new[] { "--max-file-bytes", "abc" }, out _, out _, out _));
            Assert.False(RecorderCli.TryParse(new[] { "--rerun-compression", "gzip" }, out _, out _, out _));
            Assert.False(RecorderCli.TryParse(new[] { "--mcap-compression", "gzip" }, out _, out _, out _));
            Assert.False(RecorderCli.TryParse(new[] { "--max-file-seconds", "1e20" }, out _, out _, out _));
            Assert.False(RecorderCli.TryParse(new[] { "--duration-seconds", "1e20" }, out _, out _, out _));
            Assert.False(RecorderCli.TryParse(new[] { "--duration-seconds", "-1" }, out _, out _, out _));
        }

        [Fact]
        public void ClientTranslatorMapsSupportedKindsWithNonZeroQuaternionAndWarnsOnceNormalized()
        {
            var warnings = new List<string>();
            var translator = new ClientMessageTranslator(warnings.Add);
            const long ts = 1_700_000_000_000_000_000L;

            Assert.True(translator.TryTranslateForRerun("/s/raw_num", "json", Encoding.UTF8.GetBytes("42.5"), ts, out var s1));
            Assert.Equal(RecorderSampleKind.Scalar, s1.Kind);
            Assert.Equal(42.5, s1.ScalarValue);

            Assert.True(translator.TryTranslateForRerun("/s/obj_num", "json", Encoding.UTF8.GetBytes("{\"value\":-3.25}"), ts, out var s2));
            Assert.Equal(RecorderSampleKind.Scalar, s2.Kind);
            Assert.Equal(-3.25, s2.ScalarValue);

            Assert.True(translator.TryTranslateForRerun("/b/raw", "json", Encoding.UTF8.GetBytes("true"), ts, out var b1));
            Assert.Equal(RecorderSampleKind.Boolean, b1.Kind);
            Assert.Equal(1.0, b1.ScalarValue);

            Assert.True(translator.TryTranslateForRerun("/b/obj", "json", Encoding.UTF8.GetBytes("{\"value\":false}"), ts, out var b2));
            Assert.Equal(RecorderSampleKind.Boolean, b2.Kind);
            Assert.Equal(0.0, b2.ScalarValue);

            Assert.True(translator.TryTranslateForRerun("/t/raw", "json", Encoding.UTF8.GetBytes("\"hello\""), ts, out var t1));
            Assert.Equal(RecorderSampleKind.Text, t1.Kind);
            Assert.Equal("hello", t1.TextValue);

            Assert.True(translator.TryTranslateForRerun("/t/obj", "json", Encoding.UTF8.GetBytes("{\"message\":\"warn text\",\"level\":\"WARN\"}"), ts, out var t2));
            Assert.Equal(RecorderSampleKind.Text, t2.Kind);
            Assert.Equal("warn text", t2.TextValue);
            Assert.Equal("WARN", t2.LogLevel);

            Assert.True(translator.TryTranslateForRerun(
                "/p/pose",
                "json",
                Encoding.UTF8.GetBytes("{\"position\":{\"x\":1,\"y\":2,\"z\":-3},\"orientation\":{\"x\":0.1,\"y\":-0.2,\"z\":0.3,\"w\":0.927}}"),
                ts,
                out var p1));
            Assert.Equal(RecorderSampleKind.Pose, p1.Kind);
            Assert.Equal(1f, p1.Tx);
            Assert.Equal(2f, p1.Ty);
            Assert.Equal(-3f, p1.Tz);
            Assert.Equal(0.1f, p1.Qx, precision: 5);
            Assert.Equal(-0.2f, p1.Qy, precision: 5);
            Assert.Equal(0.3f, p1.Qz, precision: 5);
            Assert.Equal(0.927f, p1.Qw, precision: 5);

            // Invalid/malformed payloads fail cleanly and warn once per normalized topic.
            Assert.False(translator.TryTranslateForRerun("custom/blob", "protobuf", new byte[] { 1, 2, 3 }, ts, out _));
            Assert.False(translator.TryTranslateForRerun("/custom/blob", "protobuf", new byte[] { 4, 5, 6 }, ts, out _));
            Assert.False(translator.TryTranslateForRerun("/custom/nested", "json", Encoding.UTF8.GetBytes("{\"nested\":{\"a\":1}}"), ts, out _));
            Assert.False(translator.TryTranslateForRerun("/custom/nested", "json", Encoding.UTF8.GetBytes("{not-json"), ts, out _));
            Assert.False(translator.TryTranslateForRerun("/custom/partial_pose", "json", Encoding.UTF8.GetBytes("{\"position\":{\"x\":1,\"y\":2,\"z\":3}}"), ts, out _));
            Assert.False(translator.TryTranslateForRerun("/custom/empty", "json", Array.Empty<byte>(), ts, out _));

            Assert.Equal(4, warnings.Count);
            Assert.Single(warnings, w => w.Contains("/custom/blob", StringComparison.Ordinal));
            Assert.Single(warnings, w => w.Contains("/custom/nested", StringComparison.Ordinal));
        }
    }
}
