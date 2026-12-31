// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class SessionSubscriptionBudgetTests
    {
        [Fact]
        public void SubscribeOverflowLogsWarningOncePerClient()
        {
            var transport = new RecordingTransport();
            var logger = new RecordingLogger();
            using var session = new FoxgloveSession("budget", transport, logger: logger);
            session.RegisterChannel(new AdvertiseChannel
            {
                Id = 7,
                Topic = "/budget/topic",
                Encoding = "json",
                SchemaName = "",
                Schema = ""
            });

            var overflow = JsonConvert.SerializeObject(new SubscribeMessage
            {
                Subscriptions = Enumerable.Range(1, SubscriptionRegistry.MaxSubscriptionsPerClient + 1)
                    .Select(i => new Subscription { Id = (uint)i, ChannelId = 7 })
                    .ToList()
            });

            transport.RaiseText(1, overflow);
            Assert.Single(logger.Warnings);
            Assert.Contains("client 1", logger.Warnings[0], StringComparison.Ordinal);

            transport.RaiseText(1, overflow);
            Assert.Single(logger.Warnings);

            transport.RaiseText(2, overflow);
            Assert.Equal(2, logger.Warnings.Count);
            Assert.Contains("client 2", logger.Warnings[1], StringComparison.Ordinal);
        }

        private sealed class RecordingLogger : IFoxgloveLogger
        {
            public readonly List<string> Warnings = new();
            public void LogInfo(string message) { }
            public void LogWarning(string message) => Warnings.Add(message);
            public void LogError(string message) { }
        }

        private sealed class RecordingTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void RaiseText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
        }
    }
}
