// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: FoxgloveAppUrl plain, secure, redacted, and remote-file link formatting tests.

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
    public sealed class FoxgloveAppUrlsTests
    {
        [Fact]
                public void FoxgloveAppUrlsFormatPlainSecureRedactedAndRemoteFileLinks()
                {
                    var localPlain = FoxgloveAppUrl.BuildHostedWebSocketUrl("127.0.0.1", 8765, secure: false);
                    Assert.Equal("https://app.foxglove.dev?ds=foxglove-websocket&ds.url=ws%3A%2F%2F127.0.0.1%3A8765", localPlain);
                    Assert.DoesNotContain("wss%3A%2F%2F", localPlain, StringComparison.Ordinal);

                    var secureWithLayout = FoxgloveAppUrl.BuildHostedWebSocketUrl(
                        "my.robot.dev",
                        9999,
                        secure: true,
                        layoutId: "lay_123",
                        openInDesktop: true);
                    Assert.Equal(
                        "https://app.foxglove.dev?ds=foxglove-websocket&ds.url=wss%3A%2F%2Fmy.robot.dev%3A9999&layoutId=lay_123&openIn=desktop",
                        secureWithLayout);

                    var redacted = FoxgloveAppUrl.BuildHostedWebSocketUrl(
                        "0.0.0.0",
                        8765,
                        secure: false,
                        token: "secret token",
                        redactToken: true);
                    Assert.Contains("ws%3A%2F%2F127.0.0.1%3A8765%3Ftoken%3DREDACTED", redacted, StringComparison.Ordinal);
                    Assert.DoesNotContain("secret", redacted, StringComparison.Ordinal);

                    var remoteFile = FoxgloveAppUrl.BuildRemoteFileDesktopUrl("http://127.0.0.1:8891/v1/files/local-mcap.mcap");
                    Assert.Equal(
                        "foxglove://open?ds=remote-file&ds.url=http%3A%2F%2F127.0.0.1%3A8891%2Fv1%2Ffiles%2Flocal-mcap.mcap",
                        remoteFile);

                    var withSpace = FoxgloveAppUrl.BuildRemoteFileDesktopUrl("http://127.0.0.1:8891/v1/files/my run.mcap");
                    Assert.Contains("my%20run.mcap", withSpace, StringComparison.Ordinal);

                    Assert.Equal("ws://127.0.0.1:8765", FoxgloveAppUrl.BuildWebSocketEndpoint("0.0.0.0", 8765, secure: false));
                    Assert.Equal("wss://[::1]:8765", FoxgloveAppUrl.BuildWebSocketEndpoint("::1", 8765, secure: true));
                }
    }
}
