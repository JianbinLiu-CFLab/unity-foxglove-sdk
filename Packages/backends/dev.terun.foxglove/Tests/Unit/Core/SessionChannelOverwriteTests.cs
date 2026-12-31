// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: FoxgloveSession channel descriptor overwrite rejection test.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class SessionChannelOverwriteTests
    {
        [Fact]
                public void SessionRejectsChannelDescriptorOverwrite()
                {
                    var logger = new RecordingLogger();
                    using var session = new FoxgloveSession(
                        "review-session",
                        new NoopTransport(),
                        schemaRegistry: new DefaultSchemaRegistry(),
                        logger: logger);

                    session.RegisterChannel(Channel(7, "/old", "Old.Schema"));
                    Assert.Throws<InvalidOperationException>(() => session.RegisterChannel(Channel(7, "/new", "New.Schema")));
                    Assert.Empty(logger.Warnings);
                }

        private static AdvertiseChannel Channel(uint id, string topic, string schemaName)
                    => new AdvertiseChannel
                    {
                        Id = id,
                        Topic = topic,
                        Encoding = "json",
                        SchemaName = schemaName,
                        SchemaEncoding = "jsonschema",
                        Schema = "{}"
                    };

        private sealed class RecordingLogger : IFoxgloveLogger
                {
                    public readonly List<string> Warnings = new List<string>();
                    public void LogWarning(string message) => Warnings.Add(message);
                    public void LogError(string message) => throw new InvalidOperationException(message);
                }

        private sealed class NoopTransport : IFoxgloveTransport
                {
                    public bool IsRunning { get; private set; }
                    public event Action<uint> OnClientConnected { add { } remove { } }
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived { add { } remove { } }
                    public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
                    public void Start(string host, int port) => IsRunning = true;
                    public void Stop() => IsRunning = false;
                    public void Dispose() => Stop();
                    public void BroadcastText(string json) { }
                    public void BroadcastBinary(byte[] data) { }
                    public void SendText(uint clientId, string json) { }
                    public void SendBinary(uint clientId, byte[] data) { }
                }
    }
}
