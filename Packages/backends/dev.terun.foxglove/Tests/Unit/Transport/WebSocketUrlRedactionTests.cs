// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: ManagedWebSocketOptions URL token redaction test.

using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Unity.FoxgloveSDK.Transport;
using static Unity.FoxgloveSDK.UnitTests.Ros2ForUnity.NativeNodeDisposalTests;
using static Unity.FoxgloveSDK.UnitTests.Ros2ForUnity.TerunNativeNodeReleaseTests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class WebSocketUrlRedactionTests
    {
        [Fact]
                public void ManagedWebSocketRedactUrlUsesCachedRegex()
                {
                    Assert.Equal(
                        "wss://127.0.0.1:8765?token=REDACTED&foo=bar",
                        ManagedWebSocketOptions.RedactUrl("wss://127.0.0.1:8765?token=secret&foo=bar"));
                }
    }
}
