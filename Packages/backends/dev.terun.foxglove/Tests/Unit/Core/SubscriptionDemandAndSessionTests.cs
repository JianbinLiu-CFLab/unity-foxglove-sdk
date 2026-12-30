// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class SubscriptionDemandAndSessionTests
    {
        [Fact]
        public void CopySubscribersForChannelIsolatesCallerAndTracksDemand()
        {
            var registry = new SubscriptionRegistry();
            Assert.False(registry.HasSubscribersForChannel(7));

            var sub = new[] { ((uint)11, (uint)7) };
            Assert.True(registry.TryAddSubscriptions(1, sub, out _, out var error));
            Assert.Null(error);
            Assert.True(registry.HasSubscribersForChannel(7));

            var target = new List<(uint clientId, uint subscriptionId)> { (99u, 99u) };
            registry.CopySubscribersForChannel(7, target);
            var copied = Assert.Single(target);
            Assert.Equal((1u, 11u), copied);

            registry.RemoveClient(1);
            Assert.False(registry.HasSubscribersForChannel(7));
            Assert.Single(target);
        }

        [Fact]
        public void SubscriptionRegistryRejectsExceedingPerClientLimit()
        {
            var registry = new SubscriptionRegistry();
            var subs = Enumerable.Range(1, SubscriptionRegistry.MaxSubscriptionsPerClient + 1)
                .Select(i => ((uint)i, (uint)i))
                .ToArray();

            Assert.False(registry.TryAddSubscriptions(1, subs, out _, out var error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.False(registry.HasSubscribersForChannel(1));
        }

        [Fact]
        public void BroadcastParameterValuesIsolatesSubscribersAcrossDisjointUpdates()
        {
            var transport = new RecordingTransport();
            var store = new FoxgloveParameterStore();
            store.Register("a", new JValue(1.0), "number", writable: true);
            store.Register("b", new JValue(2.0), "number", writable: true);
            using var session = new FoxgloveSession("test", transport, logger: new NullLogger(), paramStore: store);
            transport.RaiseText(1, "{\"op\":\"subscribeParameterUpdates\",\"parameterNames\":[\"a\"]}");
            transport.RaiseText(2, "{\"op\":\"subscribeParameterUpdates\",\"parameterNames\":[\"b\"]}");
            transport.Sent.Clear();

            session.BroadcastParameterValues(new[] { "a" });
            var firstRecipients = transport.Sent.Select(m => m.ClientId).ToArray();
            Assert.Equal(new uint[] { 1 }, firstRecipients);

            transport.Sent.Clear();
            session.BroadcastParameterValues(new[] { "b" });
            var secondRecipients = transport.Sent.Select(m => m.ClientId).ToArray();
            Assert.Equal(new uint[] { 2 }, secondRecipients);
        }

        private sealed class NullLogger : IFoxgloveLogger
        {
            public void LogInfo(string message) { }
            public void LogWarning(string message) { }
            public void LogError(string message) { }
        }

        private sealed class RecordingTransport : IFoxgloveTransport
        {
            public readonly List<(uint ClientId, string Text)> Sent = new();
            public bool IsRunning => true;
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
            public void RaiseText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() { }
            public void SendText(uint clientId, string json) => Sent.Add((clientId, json));
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
        }
    }
}
